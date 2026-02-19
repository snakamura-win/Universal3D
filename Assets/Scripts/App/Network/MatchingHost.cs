using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Netcode;
using UnityEngine;

// HostClient型のマッチングを担当.
public class MatchingHost : MonoBehaviour
{
    public enum MatchState
    {
        Idle,           // 待機中（初期状態・キャンセル後）
        Searching,      // マッチング検索中（「キャンセル」ボタンが出せる）
        Found,          // マッチング成立（「準備完了」確認などが必要な場合）
        Connecting,     // サーバー接続・同期中（キャンセル不可な最終フェーズ）
        Success,        // 完了！ゲームシーンへ遷移
        Error           // 失敗（エラーメッセージ表示、リトライ待ち）
    }

    // ステートを購読対象に公開.
    private readonly ReactiveProperty<MatchState> _stateRP = new(MatchState.Idle);
    public ReadOnlyReactiveProperty<MatchState> StateRP => _stateRP;

    private CancellationTokenSource  _cancelToken;

    // Roomの接続
    public async UniTask StartMatching()
    {
        _cancelToken?.Cancel();
        _cancelToken?.Dispose();

        _cancelToken = new ();
        var token = _cancelToken.Token;

        _stateRP.Value = MatchState.Searching;
        Start();

        // 部屋にはいる.
        var join = await ConnectionManager.Instance.StartQuickMatch(token);
        if (!join)
        {
            _stateRP.Value = MatchState.Error;
            Stop();
            return;
        }
        _stateRP.Value = MatchState.Connecting;

        WaitingForPlayers(token).Forget();
    }

    // プレイヤー人数まち.
    private async UniTask WaitingForPlayers(CancellationToken ct)
    {
        await UniTask.Yield(ct);
        _stateRP.Value = MatchState.Success;

        Stop();
        return;
    }

    IDisposable _disposable;
    private void Start()
    {
        _disposable?.Dispose();
        _disposable = ConnectionManager.Instance.ConnectedEvent
        .Subscribe( (arg) =>
        {
            var connected = arg.connected;
            var clientId = arg.clientId;

            // サーバーはすべてのクライアントの通知がくる.
            // クライアントは自分だけ.
            if ( connected )
            {
                Debug.Log($"clientId:{clientId}がRoomに接続しました");
            }
            else
            {
                Debug.Log($"clientId:{clientId}がRoomから切断されました");
                if ( NetworkManager.Singleton.LocalClientId == clientId )
                {
                    Stop();  
                }
            }
        });
    }

    public void Stop()
    {
        _cancelToken?.Cancel();
        _cancelToken?.Dispose();
        _cancelToken = null;

        _disposable?.Dispose();
        _disposable = null;

        // マッチングの終了.(切断する).
        ConnectionManager.Instance.Shutdown();
       
        _stateRP.Value = MatchState.Idle;
    }

    public void OnDestroy()
    {
        Stop();        
    }
}
