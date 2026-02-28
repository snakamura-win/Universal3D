using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Netcode;
using Unity.Services.Authentication;
using UnityEngine;

public class ConnectionManager : NetworkBehaviour, IManager
{
    public enum ConnectionStatus
    {
        Offline,    // ネットワーク開始前
        Connecting, // 接続試行中
        SceneTransition, // ネットワークシーン遷移中.
        Online      // 接続完了・同期中
    }

    public static ConnectionManager Instance { get; private set; }

    // 現在の状態を公開（初期値はOffline）
    private readonly ReactiveProperty<ConnectionStatus> StatusRP = new(ConnectionStatus.Offline);
    public Observable<ConnectionStatus> Status => StatusRP;

    private CompositeDisposable _connectedDisposable = new ();
    // 接続・切断の購読
    private Subject<(bool connected,ulong cliendId)> _connected = new ();
    public Observable<(bool connected ,ulong clientId)> ConnectedEvent => _connected;

    // SceneEventの購読.
    private Subject<SceneEvent> _sceneEvent = new ();
    public Observable<SceneEvent> SceneEvent => _sceneEvent;

    // 接続中のクライアント人数.
    private NetworkVariable<int> _clientPlayerNum = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );
    private readonly ReactiveProperty<int> _clientPlayerNumRP = new (0);
    public ReadOnlyReactiveProperty<int> ClientPlayerNum => _clientPlayerNumRP;

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }

        Instance = this;
        if ( transform.parent == null )
        {
            DontDestroyOnLoad(gameObject);
        }
    }

    /// <summary>
    /// Boot時に AppController から呼ばれる初期化処理
    /// </summary>
    public async UniTask InitializeAsync(System.Threading.CancellationToken externalCt)
    {
        Debug.Log("ConnectionManager: Initializing...");
        
        // externalCt (親の都合) と GetCancellationTokenOnDestroy (自分の都合) をリンク
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            externalCt, 
            this.GetCancellationTokenOnDestroy() // // GameObjectの破棄に連動するキャンセル用トークンを取得
        );

        try
        {
            // 2. 匿名サインイン
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                // .AsUniTask() を使い、キャンセル対応させる
                await AuthenticationService.Instance.SignInAnonymouslyAsync()
                    .AsUniTask()
                    .AttachExternalCancellation(linkedCts.Token);
                
                Debug.Log($"ConnectionManager: Signed in as {AuthenticationService.Instance.PlayerId}");
            }
        }
        catch (OperationCanceledException)
        {
            Debug.LogWarning("ConnectionManager: Initialization was cancelled.");
            return;
        }
        catch (Exception e)
        {
            Debug.LogError($"ConnectionManager: Login Failed: {e.Message}");
            throw; 
        }
        
        // Task.CompletedTask の代わりに UniTask.CompletedTask または return だけでOK
        await UniTask.CompletedTask; 
    }

    public async UniTask<bool> LoadScene(string sceneName, UnityEngine.SceneManagement.LoadSceneMode loadSceneMode = UnityEngine.SceneManagement.LoadSceneMode.Single)
    {
        var nm = NetworkManager.Singleton;
        if (nm!=null && nm.IsServer)
        {
            try
            {
                Debug.Log($"ConnectionManager.LoadScene:{sceneName}");
                // サーバー側でロードシーンを行い,Network経由で各クライアントもシーン遷移へ.
                // 今いるシーンは自動で破棄されるので注意.
                var status = nm.SceneManager.LoadScene(sceneName, loadSceneMode);
                Debug.Log($"ConnectionManager.LoadScene:{sceneName} status:{status}");
                if ( status != SceneEventProgressStatus.Started)
                {
                    Debug.LogError($"LoadScene Error status:{status} sceneName:{sceneName}");

                    // statusをみてリトライ処理もかくこと.
                    await UniTask.Yield();
                    return false;
                }
            }
            catch(Exception e)
            {
                Debug.LogError($"LoadScene ExceptionError e:{e.Message} sceneName:{sceneName}");
                return false;
            }
        }

        return true;
    }

    public void Shutdown()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            Debug.Log("ConnectionManager: Shutting down...");
    
            // Ngoによるシーン遷移時はShutdownは呼ばないで接続維持.
            if (StatusRP.Value != ConnectionStatus.SceneTransition)
            {
                NetworkManager.Singleton.Shutdown();
            }
        }
    }

    /// <summary>
    /// クイックマッチ開始（将来的なLobby/Relay対応用）
    /// Host/Clientで接続.
    /// </summary>
    public async UniTask<bool> StartQuickMatch(System.Threading.CancellationToken externalCt)
    {
        Debug.Log("ConnectionManager: Starting Quick Match...");

        // 自身のGameObject破棄と外部からのキャンセルをまとめる
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt, this.GetCancellationTokenOnDestroy());
        var ct = linkedCts.Token;

        // 既存の接続がもしあればシャットダウンし、完了を待つ
        await ShutdownAndWait(ct);

        // まずクライアントとしての接続を試みる
        Debug.Log("クライアントとしての接続を試みます...");
        var tryClient = await TryStartClientAsync(ct);
        if (tryClient)
        {
            Debug.Log("Clientとして接続に成功しました。");
            return true;
        }

        // クライアント接続に失敗した場合、ホストとして起動する
        // TryStartClientAsync内でShutdownが呼ばれている可能性があるので、完了を待つ
        Debug.Log("クライアント接続に失敗。ホストとして起動します。");
        await ShutdownAndWait(ct);

        var tryHost = await TryStartHostAsync(ct);
        if (tryHost)
        {
            Debug.Log("Hostとして起動に成功しました。");
            return true;
        }

        Debug.LogError("ConnectionManager: ホストの起動にも失敗しました。");
        // 念のため再度シャットダウン
        await ShutdownAndWait(ct);
        return false;
    }

    private async UniTask ShutdownAndWait(CancellationToken ct)
    {
        if (NetworkManager.Singleton.IsListening || NetworkManager.Singleton.ShutdownInProgress)
        {
            Shutdown(); // 既存のShutdownメソッドを呼ぶ
            await WaitShutdown(ct);
        }
    }

    private async UniTask<bool> TryStartClientAsync(CancellationToken ct)
    {
        Debug.Log("StartClient: Attempting to connect...");

        var nm = NetworkManager.Singleton;

        try
        {
            // 1. クライアント開始
            if (!nm.StartClient())
            {
                Debug.LogError("StartClient: Failed to initiate StartClient");
                // StartClient()がfalseを返した場合、Shutdownは不要
                return false;
            }

            // 2. タイムアウト監視.
            float time = 0f;
            while (time < NetworkConfig.ConnectionTimeout)
            {
                // 接続成功チェック
                if (nm.IsConnectedClient)
                {
                    Debug.Log("<color=cyan>StartClient: Connected successfully!</color>");
                    return true;
                }

                // 次のフレームまで待機
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                time += Time.unscaledDeltaTime;
            }

            // 3. タイムアウト発生時
            Debug.LogWarning("StartClient: Connection Timeout");
        }
        catch (OperationCanceledException)
        {
            Debug.Log("StartClient: Connection task was canceled");
            // キャンセル時も中途半端な状態を避けるために Shutdown するのが安全
        }
        catch (Exception e)
        {
            Debug.LogError($"StartClient: Exception occurred: {e.Message}");
        }
        
        // 失敗・タイムアウト・キャンセル時の共通処理
        Shutdown();
        
        return false;
    }
    
    // 接続処理のShutdownは即座におわらないのでまってあげる.
    // この処理の中ではShutdownは呼ばないので注意.
    private async UniTask<bool> WaitShutdown(CancellationToken ct)
    {
        var nm = NetworkManager.Singleton;

        // すでにShutdown済み、または開始されていなければ待つ必要はない
        if (!nm.IsListening && !nm.ShutdownInProgress)
        {
            return true;
        }

        // タイムアウト付きでShutdownの完了を待つ
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(NetworkConfig.ShutdownTimeout));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            await UniTask.WaitUntil(() => !nm.IsListening && !nm.ShutdownInProgress, cancellationToken: linkedCts.Token);
            
            // 念のため1フレーム待機して、NGO内部の状態が完全に更新されるのを待つ
            await UniTask.Yield(cancellationToken: ct);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            Debug.LogError("Shutdownがタイムアウトしました。");
            return false;
        }
        catch (OperationCanceledException)
        {
            Debug.Log("Shutdown待機がキャンセルされました。");
            return false; // キャンセルされた場合も失敗として扱う
        }

        return true;
    }

    private async UniTask<bool> TryStartHostAsync(CancellationToken ct)
    {
        var nm = NetworkManager.Singleton;
        try
        {
            var ret = nm.StartHost();
            if (!ret)
            {
                Debug.LogError("StartHost: Failed to initiate StartClient");
                // ホスト起動プロセスに失敗.
                Shutdown();
                return false;
            }

            var time = 0f;
            while( time < NetworkConfig.ConnectionHostTimeout )
            {
                if ( nm.IsListening )
                {
                    return true;
                }
                time += Time.unscaledDeltaTime;
                await UniTask.Yield(ct);
            }

            // タイムアウト発生時
            Debug.LogWarning("StartHost: Connection Timeout");
        }
        catch (OperationCanceledException)
        {
            Debug.Log("StartHost: Connection task was canceled");
            // キャンセル時も中途半端な状態を避けるために Shutdown するのが安全
        }
        catch (Exception e)
        {
            Debug.LogError($"StartHost: Exception occurred: {e.Message}");
        }

        // 失敗・タイムアウト・キャンセル時の共通処理
        Shutdown();

        return false;
    }

    public override void OnDestroy()
    {
        base.OnDestroy();

        _clientPlayerNumRP?.Dispose();

        _connectedDisposable?.Dispose();
        _connectedDisposable = null;

        _connected.Dispose();
        _connected = null;

        _sceneEvent.Dispose();
        _sceneEvent = null;

    }

    #region Network Events

    public override void OnNetworkSpawn()
    {
        StatusRP.Value = ConnectionStatus.Online;

        // Network系のイベント購読.
        SubscribeToNetworkEvents();
    }

    public override void OnNetworkDespawn()
    {
        StatusRP.Value = ConnectionStatus.Offline;

        // Network系のイベント購読終了.
        UnsubscribeFromNetworkEvents();
    }

    private void OnPlayerNumValueChanged(int prev, int next)
    {
        _clientPlayerNumRP.Value = next;
    }

    private void SubscribeToNetworkEvents()
    {
        if (NetworkManager.Singleton == null) return;
        _connectedDisposable?.Clear();

        // 接続イベントを購読.
        Observable.FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientConnectedCallback += h,
             h => {
                var nm = NetworkManager.Singleton;
                if (nm!=null) nm.OnClientConnectedCallback -= h;
             }
            )
            .Where( (_) => NetworkManager.Singleton != null )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Connected: {clientId}");
                if ( IsServer )
                {
                    _clientPlayerNum.Value = NetworkManager.ConnectedClients.Count; 
                }
                _connected.OnNext((true, clientId));
            })
            .AddTo(_connectedDisposable);

        // 切断イベントを購読.
        Observable
            .FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientDisconnectCallback += h,
             h => {
                var nm = NetworkManager.Singleton;
                if (nm!=null) nm.OnClientConnectedCallback -= h;
             }
            )
            .Where( (_) => NetworkManager.Singleton != null )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Disconnected: {clientId}");
                if ( IsServer )
                {
                    _clientPlayerNum.Value = NetworkManager.Singleton.ConnectedClients.Count; 
                }
                else if (clientId == NetworkManager.Singleton.LocalClientId)
                {
                    // 自身が回線から切断されたので状態を通知しておく.
                    _clientPlayerNumRP.Value = 0;
                    StatusRP.Value = ConnectionStatus.Offline;
                    Debug.Log($"切断理由: {NetworkManager.Singleton.DisconnectReason}");
                }
                _connected.OnNext((false, clientId));
            })
            .AddTo(_connectedDisposable);

        // SceneEventの購読.
        NetworkManager.Singleton.SceneManager.OnSceneEvent += OnSceneEvent;
        // NetworkVariableを購読.
        _clientPlayerNum.OnValueChanged += OnPlayerNumValueChanged;
    }

    private void OnSceneEvent(SceneEvent sceneEvent)
    {
        switch (sceneEvent.SceneEventType)
        {
            case SceneEventType.Load:
            case SceneEventType.Unload:
                // 1. 遷移が始まったので「守護者チケット」を確保
                Debug.Log($"[Guard] 遷移開始: {sceneEvent.SceneName}");
                StatusRP.Value = ConnectionStatus.SceneTransition;
                break;

            case SceneEventType.LoadEventCompleted:
                // 2. 全員の同期が終わったので「守護者チケット」を解放
                // ここでカウンタが1→0になれば、新シーンで誰もチケットを拾わなかった＝切断
                Debug.Log($"[Guard] 遷移完了: {sceneEvent.SceneName}");
                StatusRP.Value = ConnectionStatus.Online;
                break;
        }

        // 購読者に通知.
        _sceneEvent.OnNext(sceneEvent);
    }

    private void UnsubscribeFromNetworkEvents()
    {
        _connectedDisposable.Clear();

        // SceneEventの購読停止.
        NetworkManager.Singleton.SceneManager.OnSceneEvent -= OnSceneEvent;

        // NetworkVariableの購読停止.
        _clientPlayerNum.OnValueChanged -= OnPlayerNumValueChanged;
    }

    #endregion
}