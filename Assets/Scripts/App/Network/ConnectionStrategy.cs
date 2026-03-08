using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using UnityEngine;
using UnityLobby = Unity.Services.Lobbies.Models.Lobby;

/// <summary>
/// 接続手法を抽象化するインターフェース
/// </summary>
public interface IConnectionStrategy
{
    /// <summary>
    /// 接続を実行する
    /// </summary>
    /// <param name="manager">ConnectionManagerのインスタンス</param>
    /// <param name="ct">キャンセルトークン</param>
    /// <returns>接続成功ならtrue</returns>
    UniTask<bool> ConnectAsync(ConnectionManager manager, CancellationToken ct);
}

/// <summary>
/// 既存のローカル接続（LAN/Localhost）を行う戦略
/// クライアントとして接続を試み、失敗したらホストとして起動する
/// </summary>
public class LocalConnectionStrategy : IConnectionStrategy
{
    public async UniTask<bool> ConnectAsync(ConnectionManager manager, CancellationToken ct)
    {
        // 既存の接続がもしあればシャットダウンし、完了を待つ
        await manager.ShutdownAndWait(ct);

        // まずクライアントとしての接続を試みる
        Debug.Log("[LocalStrategy] クライアントとしての接続を試みます...");
        var tryClient = await manager.TryStartClientAsync(ct);
        if (tryClient)
        {
            Debug.Log("[LocalStrategy] Clientとして接続に成功しました。");
            return true;
        }

        // クライアント接続に失敗した場合、ホストとして起動する
        Debug.Log("[LocalStrategy] クライアント接続に失敗。ホストとして起動します。");
        await manager.ShutdownAndWait(ct);

        var tryHost = await manager.TryStartHostAsync(ct);
        if (tryHost)
        {
            Debug.Log("[LocalStrategy] Hostとして起動に成功しました。");
            return true;
        }

        Debug.LogError("[LocalStrategy] ホストの起動にも失敗しました。");
        // 念のため再度シャットダウン
        await manager.ShutdownAndWait(ct);
        return false;
    }
}

/// <summary>
/// UGSのLobbyとRelayを使用した接続戦略
/// </summary>
public class LobbyConnectionStrategy : IConnectionStrategy
{
    private const string JoinCodeKey = "j";

    public async UniTask<bool> ConnectAsync(ConnectionManager manager, CancellationToken ct)
    {
        // 1. 既存の接続をクリーンアップ
        await manager.ShutdownAndWait(ct);

        try
        {
            // 2. ロビーを検索 (QuickJoin)
            var lobby = await QuickJoinLobby(ct);

            // QuickJoinで見つからない場合、Queryで明示的に検索して参加を試みる
            if (lobby == null)
            {
                lobby = await FindLobbyViaQueryAndJoin(ct);
            }

            if (lobby != null)
            {
                // 3a. クライアントとして接続
                return await JoinAsClient(manager, lobby, ct);
            }
            else
            {
                // 3b. ホストとして作成
                return await CreateAsHost(manager, ct);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[LobbyStrategy] Error: {e}");
            // エラー時は安全のためシャットダウン
            await manager.ShutdownAndWait(ct);
            return false;
        }
    }

    private async UniTask<UnityLobby> QuickJoinLobby(CancellationToken ct)
    {
        try
        {
            // クイックジョインオプション
            var options = new QuickJoinLobbyOptions();
            
            // 検索実行
            var lobby = await LobbyService.Instance.QuickJoinLobbyAsync(options).AsUniTask().AttachExternalCancellation(ct);
            return lobby;
        }
        catch (LobbyServiceException e)
        {
            // ロビーが見つからない場合はここに来る（正常系）
            Debug.LogWarning($"[LobbyStrategy] QuickJoin failed: {e.Reason}");
            return null;
        }
    }

    private async UniTask<UnityLobby> FindLobbyViaQueryAndJoin(CancellationToken ct)
    {
        try
        {
            // 検索条件: 空き枠があり、ロックされていないロビー
            var queryOptions = new QueryLobbiesOptions
            {
                // 幽霊を含めて複数件（例えば10件）取得し、その中から最新を探す
                Count = 10, 
                Filters = new List<QueryFilter>
                {
                    new QueryFilter(QueryFilter.FieldOptions.AvailableSlots, "0", QueryFilter.OpOptions.GT),
                    new QueryFilter(QueryFilter.FieldOptions.IsLocked, "0", QueryFilter.OpOptions.EQ)
                }
            };

            var queryResponse = await LobbyService.Instance.QueryLobbiesAsync(queryOptions).AsUniTask().AttachExternalCancellation(ct);

            int i = 0;
            foreach (var lobby in queryResponse.Results)
            {
                Debug.Log($"lobby[{i++}]:{lobby}");
            }

            // 3. 取得したリストから「CreatedAt」が一番新しいものを探す
            var foundLobby = queryResponse.Results
                .Where(l => l.Data != null && l.Data.ContainsKey("CreatedAt"))
                .OrderByDescending(l => {
                    // 安全にlongへ変換（変換失敗時は0にする）
                    return long.TryParse(l.Data["CreatedAt"].Value, out long time) ? time : 0;
                })
                .FirstOrDefault();

            if (foundLobby != null)
            {
                Debug.Log($"[LobbyStrategy] Lobby found via Query: {foundLobby.Id}. Joining...");
                // 見つけたロビーにID指定で参加
                // 2. UniTaskのトラップを仕掛けて実行
                var lobbyTask = LobbyService.Instance.JoinLobbyByIdAsync(foundLobby.Id).AsUniTask();
                
                // タイムアウト（10秒）も同時に監視して、フリーズを防ぐ
                var lobby = await lobbyTask.AttachExternalCancellation(ct).Timeout(TimeSpan.FromSeconds(10));

                Debug.Log($"[Lobby] Join成功: LobbyName = {lobby.Name}, PlayerCount = {lobby.Players.Count}");
                return lobby;
            }
            else if (queryResponse.Results.Count > 0)
            {
                Debug.LogWarning("[Lobby] ロビーは見つかりましたが、CreatedAtデータがありません。");
                // フォールバックとして最初に見つかったものに入る、などの処理
            }
        }
        catch (OperationCanceledException)
        {
            Debug.LogWarning("[Lobby] Join処理がキャンセルトークンによって中断されました。");
            throw;
        }
        catch (Unity.Services.Lobbies.LobbyServiceException e)
        {
            // ここで詳細なエラーコードを確認
            Debug.LogError($"[Lobby] LobbyServiceエラー: {e.Reason} (Code: {e.ErrorCode})");
            // 409 (Conflict) なら「既に入っている」などの理由が判明します
            return null;
        }
        catch (TimeoutException)
        {
            Debug.LogError("[Lobby] 10秒経っても応答がありませんでした（タイムアウト）");
            return null;
        }
        catch (Exception e)
        {
            Debug.LogError($"[Lobby] 予期せぬ例外: {e.GetType()} - {e.Message}\n{e.StackTrace}");
            return null;
        }
        return null;
    }

    private async UniTask<bool> JoinAsClient(ConnectionManager manager, UnityLobby lobby, CancellationToken ct)
    {
        Debug.Log($"[LobbyStrategy] Joining Lobby: {lobby.Id}");

        // JoinCodeの取得
        string joinCode = null;
        if (lobby.Data != null && lobby.Data.TryGetValue(JoinCodeKey, out var dataObject))
        {
            joinCode = dataObject.Value;
        }

        if (string.IsNullOrEmpty(joinCode))
        {
            Debug.LogError("[LobbyStrategy] Join Code not found in lobby data.");
            return false;
        }

        // Relayへの参加
        var joinAllocation = await RelayService.Instance.JoinAllocationAsync(joinCode).AsUniTask().AttachExternalCancellation(ct);
        
        // Transport設定
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        transport.SetRelayServerData(
            joinAllocation.RelayServer.IpV4,
            (ushort)joinAllocation.RelayServer.Port,
            joinAllocation.AllocationIdBytes,
            joinAllocation.Key,
            joinAllocation.ConnectionData,
            joinAllocation.HostConnectionData
        );

        // クライアント開始
        return await manager.TryStartClientAsync(ct);
    }

    private async UniTask<bool> CreateAsHost(ConnectionManager manager, CancellationToken ct)
    {
        Debug.Log("[LobbyStrategy] Creating new Lobby and Relay...");

        // Relayの割り当て作成
        int maxPlayers = NetworkConfig.MatchingHostPlayerMax;
        var allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers).AsUniTask().AttachExternalCancellation(ct);
        
        // JoinCode取得
        var joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId).AsUniTask().AttachExternalCancellation(ct);

        // Transport設定
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        transport.SetRelayServerData(
            allocation.RelayServer.IpV4,
            (ushort)allocation.RelayServer.Port,
            allocation.AllocationIdBytes,
            allocation.Key,
            allocation.ConnectionData
        );

        // ホスト開始
        var success = await manager.TryStartHostAsync(ct);
        if (!success) return false;

        // 現在のUnixタイムスタンプを取得
        string createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

        var lobbyOptions = new CreateLobbyOptions
        {
            Data = new Dictionary<string, DataObject>
            {
                { JoinCodeKey, new DataObject(DataObject.VisibilityOptions.Member, joinCode) },
                
                // 引数名を指定せず、順番通りに渡します
                { "CreatedAt", new DataObject(
                    DataObject.VisibilityOptions.Public, 
                    createdAt, 
                    DataObject.IndexOptions.S1) 
                }
            },
            IsPrivate = false,
        };

        var lobbyName = $"Match_{Guid.NewGuid().ToString().Substring(0, 5)}";
        var lobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, maxPlayers, lobbyOptions).AsUniTask().AttachExternalCancellation(ct);

        Debug.Log($"[LobbyStrategy] Lobby Created: {lobby.Id} JoinCode: {joinCode}");

        // Heartbeatと削除処理の開始（バックグラウンド実行）
        HandleLobbyHeartbeat(manager, lobby.Id).Forget();

        return true;
    }

    // ホスト用: Heartbeat送信と、切断時のLobby削除
    private async UniTaskVoid HandleLobbyHeartbeat(ConnectionManager manager, string lobbyId)
    {
        var ct = manager.GetCancellationTokenOnDestroy();
        
        try
        {
            // 接続中かつキャンセルされていない間ループ
            while (NetworkManager.Singleton.IsListening && !ct.IsCancellationRequested)
            {
                // 15秒待機 (Heartbeat間隔)
                await UniTask.Delay(TimeSpan.FromSeconds(15), ignoreTimeScale: true, cancellationToken: ct);
                
                if (NetworkManager.Singleton.IsListening)
                {
                    await LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
                }
            }
        }
        catch (OperationCanceledException) { /* 正常なキャンセル */ }
        catch (Exception e)
        {
            Debug.LogWarning($"[LobbyStrategy] Heartbeat loop warning: {e.Message}");
        }
        finally
        {
            // ホスト終了時、Lobbyを削除
            if (AuthenticationService.Instance.IsSignedIn)
            {
                try 
                {
                    Debug.Log($"[LobbyStrategy] Deleting Lobby: {lobbyId}");
                    await LobbyService.Instance.DeleteLobbyAsync(lobbyId);
                }
                catch (Exception e) { Debug.LogError($"Failed to delete lobby: {e.Message}"); }
            }
        }
    }
}
