using Cysharp.Threading.Tasks;
using System.Threading;
using UnityEngine;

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
/// (例) 将来的なLobby/Relay用の戦略の雛形
/// </summary>
public class LobbyConnectionStrategy : IConnectionStrategy
{
    public async UniTask<bool> ConnectAsync(ConnectionManager manager, CancellationToken ct)
    {
        // 1. Lobbyの検索 or 作成
        // 2. Relayの割り当て取得
        // 3. Transportの設定 (manager.NetworkConfig.NetworkTransport.SetRelayServerData...)
        // 4. manager.TryStartClientAsync(ct) または manager.TryStartHostAsync(ct) を呼ぶ
        
        Debug.LogWarning("LobbyConnectionStrategy is not implemented yet.");
        await UniTask.CompletedTask;
        return false;
    }
}
