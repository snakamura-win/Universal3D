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
        Searching,      // Room接続中.
        Join,           // Roomへ参加.
        WaitingOtherPlayer,　// 他のプレイヤーまち.
        WiatingReady,   // ゲーム開始準備.
        Success,        // 完了！ゲームシーンへ遷移
        Cancel,         // キャンセル.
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

        try
        {
            _stateRP.Value = MatchState.Searching;
            Start();

            // 部屋にはいる.
            // 部屋がない場合はHostとして参加.あればクライアントとして参加.
            var join = await ConnectionManager.Instance.StartQuickMatch(token);
            if (!join)
            {
                _stateRP.Value = MatchState.Error;
                Stop();
                return;
            }
            _stateRP.Value = MatchState.Join;

            // 他のプレイヤー接続まち.
            await WaitingForPlayers(token);

            // ゲーム準備まち.
            await WatingForReady(token);
        }
        catch (OperationCanceledException)
        {
            Debug.Log("Matching Canceled.");
            _stateRP.Value = MatchState.Cancel;
            Stop();
        }
        catch (Exception e)
        {
            Debug.LogError($"Matching Error: {e.Message}");
            _stateRP.Value = MatchState.Error;
            Stop();
        }

        _stateRP.Value = MatchState.Idle;
    }

    // プレイヤー人数まち.
    private async UniTask WaitingForPlayers(CancellationToken ct)
    {
        var nm = NetworkManager.Singleton;
        var cm = ConnectionManager.Instance;

        await UniTask.Yield(ct);
        _stateRP.Value = MatchState.WaitingOtherPlayer;

        // プレイヤー人数まちを行う.
        // ConnectionPlayerNumはサーバー側でインクリメントしてNetworkVariableで同期.
        while(cm.ConnectionPlayerNum < NetworkConfig.MatchingHostPlayerMax)
        {
            await UniTask.Yield(ct);
        }
    }

    // 突入準備まち
    // シーンまたぎのデータ保存などやることがあれば.
    private async UniTask WatingForReady(CancellationToken ct)
    {
        _stateRP.Value = MatchState.WiatingReady;

        await UniTask.Delay(1000, false, PlayerLoopTiming.Update, ct);

        // 準備完了後はゲームシーンへ遷移.
        // テストで終了させておく.
        Stop();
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
        var cm = ConnectionManager.Instance;
        if ( cm != null )
        {
            ConnectionManager.Instance.Shutdown();
        }
       
        _stateRP.Value = MatchState.Idle;
    }

    public void OnDestroy()
    {
        Stop();        
    }
}
