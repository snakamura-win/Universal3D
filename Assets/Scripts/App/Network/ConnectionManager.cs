using System;
using System.Threading;
using Cysharp.Threading.Tasks; // 1. UniTaskの追加
using Unity.Netcode;
using Unity.Services.Authentication;
using UnityEngine;
using UnityEngine.SceneManagement;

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

    #region Network Events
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
    #endregion
}