using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using UnityEngine;

public class ConnectionManager : MonoBehaviour, IManager
{
    public static ConnectionManager Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        DontDestroyOnLoad(gameObject);
    }

    /// <summary>
    /// Boot時に AppController から呼ばれる初期化処理
    /// </summary>
    public async Task InitializeAsync()
    {
        Debug.Log("ConnectionManager: Initializing...");

        // 1. 匿名サインイン (Lobby/Relay利用に必須)
        try
        {
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                Debug.Log($"ConnectionManager: Signed in as {AuthenticationService.Instance.PlayerId}");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"ConnectionManager: Login Failed: {e.Message}");
            throw; // 初期化失敗を AppController に伝える
        }

        // 2. NGOのイベント購読などの初期設定
        SubscribeToNetworkEvents();
        
        await Task.CompletedTask; 
    }

    /// <summary>
    /// アプリ終了時または破棄時に AppController から逆順で呼ばれる
    /// </summary>
    public void Shutdown()
    {
        Debug.Log("ConnectionManager: Shutting down...");
        
        UnsubscribeFromNetworkEvents();

        // ネットワークが動いていれば停止する
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            NetworkManager.Singleton.Shutdown();
        }
    }

/// <summary>
    /// 将来的に Lobby/Relay を使って「ホストかクライアントか」を自動判別して接続する
    /// </summary>
    public async Task StartQuickMatch()
    {
        // ここに「ロビーを探す -> なければ作る」のロジックを実装していく
        // 現時点では、一旦シンプルに Host として起動する例を書いておきます
        Debug.Log("ConnectionManager: Starting Quick Match...");
        
        // 仮の実装: 常にホストとして起動
        NetworkManager.Singleton.StartHost();
        
        // ホストならロビーシーンへ遷移させる
        NetworkManager.Singleton.SceneManager.LoadScene("LobbyScene", UnityEngine.SceneManagement.LoadSceneMode.Single);

        await Task.CompletedTask;
    }

    private void SubscribeToNetworkEvents()
    {
        if (NetworkManager.Singleton == null) return;
        NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
        NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnect;
    }

    private void UnsubscribeFromNetworkEvents()
    {
        if (NetworkManager.Singleton == null) return;
        NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        NetworkManager.Singleton.OnClientDisconnectCallback -= OnClientDisconnect;
    }

    private void OnClientConnected(ulong clientId)
    {
        Debug.Log($"Client Connected: {clientId}");
    }

    private void OnClientDisconnect(ulong clientId)
    {
        Debug.Log($"Client Disconnected: {clientId}");
    }
}
