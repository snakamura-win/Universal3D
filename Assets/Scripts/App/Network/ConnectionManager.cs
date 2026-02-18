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
    public readonly ReactiveProperty<ConnectionStatus> Status = new(ConnectionStatus.Offline);

    // 接続・接続切れのイベント購読
    private Subject<(bool isConnected, ulong clientId)> _conntected = new Subject<(bool isConnected, ulong clientId)>();
    public Observable<(bool isConnected, ulong clientId)> ConnectedEvent => _conntected;

    private CompositeDisposable _connectedDisposable = new ();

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

        // 3. NGOのイベント購読
        SubscribeToNetworkEvents();
        
        // Task.CompletedTask の代わりに UniTask.CompletedTask または return だけでOK
        await UniTask.CompletedTask; 
    }

    public void Shutdown()
    {
        Debug.Log("ConnectionManager: Shutting down...");
        
        UnsubscribeFromNetworkEvents();

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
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

        // Clientとして入れる接続があればはいる.
        if (!TryStartClient())
        {
            // 接続できる部屋がないのでホストとして起動.
            if (NetworkManager.Singleton.StartHost())
            {
                // ゲームへは接続人数が揃うまで待機.
                await UniTask.Yield();
            }
            else
            {
                Debug.LogError("ConnectionManager: Failed to start host.");
                return false;
            }
        }

        return true;
    }

    // クライアントとして接続しにいく.
    bool TryStartClient() {
        return NetworkManager.Singleton.StartClient(); 
    }

    public override void OnDestroy()
    {
        base.OnDestroy();

        _connectedDisposable?.Dispose();
        _connectedDisposable = null;
    }

    #region Network Events
    private void SubscribeToNetworkEvents()
    {
        var networkManager = NetworkManager.Singleton;
        if (networkManager == null) return;

        _connectedDisposable?.Clear();

        // 接続イベントを購読.
        Observable.FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientConnectedCallback += h,
             h => NetworkManager.Singleton.OnClientConnectedCallback -= h
            )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Connected: {clientId}");
                _conntected.OnNext((true, clientId));
            })
            .AddTo(_connectedDisposable);

        // 切断イベントを購読.
        Observable.FromEvent<ulong>(
             h => NetworkManager.Singleton.OnClientDisconnectCallback += h,
             h => NetworkManager.Singleton.OnClientDisconnectCallback -= h
            )
            .Subscribe( clientId =>
            {
                Debug.Log($"Client Disconnected: {clientId}");
                _conntected.OnNext((false, clientId));
            })
            .AddTo(_connectedDisposable);
    }

    private void UnsubscribeFromNetworkEvents()
    {
        _connectedDisposable?.Clear();
    }

    #endregion
}