using System;
using System.Threading;
using Cysharp.Threading.Tasks; // 1. UniTaskの追加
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
        Online      // 接続完了・同期中
    }

    public static ConnectionManager Instance { get; private set; }

    // 現在の状態を公開（初期値はOffline）
    private readonly ReactiveProperty<ConnectionStatus> StatusRP = new(ConnectionStatus.Offline);
    public Observable<ConnectionStatus> Status => StatusRP;

    // 接続・接続切れのイベント購読
    private Subject<(bool connected,ulong cliendId)> _conntected = new ();
    public Observable<(bool connected ,ulong clientId)> ConnectedEvent => _conntected;

    private CompositeDisposable _connectedDisposable = new ();

    // 接続中のクライアント人数.
    private NetworkVariable<int> _clientPlayerNum = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );
    private readonly ReactiveProperty<int> _clientPlayerNumRP = new (0);
    public ReadOnlyReactiveProperty<int> ClientPlayerNum => _clientPlayerNumRP;

    // 同期オブジェクトのためのヒエラルキーRoot.
    [SerializeField]
    private Transform _networkRoot;
    public Transform NetworkTransform { get; private set;}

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

    public void Shutdown()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            Debug.Log("ConnectionManager: Shutting down...");
            NetworkManager.Singleton.Shutdown();
        }
    }

    /// <summary>
    /// クイックマッチ開始（将来的なLobby/Relay対応用）
    /// Host/Clientで接続.
    /// </summary>
    public async UniTask<bool> StartQuickMatch(System.Threading.CancellationToken externalCt)
    {
        Debug.Log("ConnectionManager: Starting Quick Match...");
        
        var ct = this.GetCancellationTokenOnDestroy();

        await WaitShutdown(ct);

        var tryClient = await TryStartClientAsync(ct);
        // Clientとして入れる接続があればはいる.
        if (tryClient)
        {
            // Clientとして接続.
            Debug.Log("Clientとして立ち上げます");
        }
        else{
            await WaitShutdown(ct);

            var tryHost = await TryStartHostAsync(ct);
            // 接続できる部屋がないのでホストとして起動.
            if (tryHost)
            {
                // HostとしてRoom立ち上げて接続.
                Debug.Log("Hostとして立ち上げます");
            }
            else
            {
                Debug.LogError("ConnectionManager: Failed to start host.");
                return false;
            }
        }

        return true;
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
                Shutdown();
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
    private async UniTask WaitShutdown(CancellationToken ct)
    {
        var nm = NetworkManager.Singleton;
        var time = 0f;
        while (nm.IsListening || nm.ShutdownInProgress)
        {
            // TimeOutをすぎても状態変わらない場合は処理を戻す.
            if (time > NetworkConfig.ConnectionTimeout)
            {
                Debug.LogError("NetworkManager.IsListening が false になりません。強制的に処理を進めます。");
                break; 
            }

            time += Time.unscaledDeltaTime;
            await UniTask.Yield(PlayerLoopTiming.Update, ct);
        }

        // 解除後も念の為0.5秒まつ.
        await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: ct);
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
                time += Time.realtimeSinceStartup;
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
        var nm = NetworkManager.Singleton;

        if (nm == null) return;

        _connectedDisposable?.Clear();
        // 接続イベントを購読.
        Observable.FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientConnectedCallback += h,
             h => {
                var nm = NetworkManager.Singleton;
                if (nm!=null) nm.OnClientConnectedCallback -= h;
             }
            )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Connected: {clientId}");
                if ( IsServer )
                {
                    _clientPlayerNum.Value = nm.ConnectedClients.Count; 
                }
                _conntected.OnNext((true, clientId));
            })
            .AddTo(_connectedDisposable);

        // 切断イベントを購読.
        Observable.FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientDisconnectCallback += h,
             h => {
                var nm = NetworkManager.Singleton;
                if (nm!=null) nm.OnClientConnectedCallback -= h;
             }
            )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Disconnected: {clientId}");
                if ( IsServer )
                {
                    _clientPlayerNum.Value = nm.ConnectedClients.Count; 
                }
                else if (NetworkManager.Singleton!=null && clientId == NetworkManager.Singleton.LocalClientId)
                {
                    // 自身が回線から切断されたので状態を通知しておく.
                    _clientPlayerNumRP.Value = 0;
                }
                _conntected.OnNext((false, clientId));
            })
            .AddTo(_connectedDisposable);

        // NetworkVariableを購読.
        _clientPlayerNum.OnValueChanged += OnPlayerNumValueChanged;
    }

    private void UnsubscribeFromNetworkEvents()
    {
        _connectedDisposable.Clear();

        // NetworkVariableの購読停止.
        _clientPlayerNum.OnValueChanged -= OnPlayerNumValueChanged;
    }

    #endregion
}