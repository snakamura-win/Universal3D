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
        // 実行中に外部でnullにされてもいいようにローカルに対比してStop.
        var currentToken = _cancelToken;
        _cancelToken = null;
        currentToken?.Cancel();
        currentToken?.Dispose();

        // 新規でキャンセルトークンを発行.
        _cancelToken = new ();
        var token = _cancelToken.Token;

        try
        {
            _stateRP.Value = MatchState.Searching;
            SetupEvent();

            // 部屋にはいる.
            // 部屋がない場合はHostとして参加.あればクライアントとして参加.
            var join = await ConnectionManager.Instance.StartQuickMatch(token, new LobbyConnectionStrategy());
            if (!join)
            {
                HandleMatchError();
                return;
            }

            _stateRP.Value = MatchState.Join;

            // 他のプレイヤー接続まち.
            await WaitingForPlayers(token);

            await StartGame(token);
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
            HandleMatchError();
        }

        _stateRP.Value = MatchState.Idle;
    }

    private void HandleMatchError()
    {
        _stateRP.Value = MatchState.Error;
        Stop();
    }

    // プレイヤー人数まち.
    private async UniTask WaitingForPlayers(CancellationToken ct)
    {
        var nm = NetworkManager.Singleton;
        var cm = ConnectionManager.Instance;

        await UniTask.Yield(ct);
        _stateRP.Value = MatchState.WaitingOtherPlayer;

        // 人数が揃ったあとも切断の可能性があるためReadyも含めまつ.
        while (true)
        {
            await UniTask.Yield(ct);

            // キャンセルチェック.
            ct.ThrowIfCancellationRequested();

            // プレイヤー人数まちを行う.
            // ConnectionPlayerNumはサーバー側でインクリメントしてNetworkVariableで同期.
            while(cm.ClientPlayerNum.CurrentValue < NetworkConfig.MatchingHostPlayerMax)
            {
                await UniTask.Yield(ct);
            }

            // ここから人数まちとReadyチェックを並列で監視していきます.
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var lct = linkedCts.Token;
                _stateRP.Value = MatchState.WiatingReady;

                try
                {
                    int completedTaskIndex = await UniTask.WhenAny(
                        MonitorPlayerLeft(lct), // Index 0: 人数監視
                        WatingForReady(lct)     // Index 1: サーバー側の準備まち.
                    );

                    // どちらかが終わったら、もう一方をキャンセル
                    linkedCts.Cancel();

                    if (completedTaskIndex == 0)
                    {
                        // 人数に変更があったので再度プレイヤーまちへ.
                        _stateRP.Value = MatchState.WaitingOtherPlayer;
                        continue; 
                    }

                    // WatingForReady が無事に終わった場合
                    break; 
                }
                catch (OperationCanceledException)
                {
                    // ct（全体）がキャンセルされた場合は外に投げる
                    if (ct.IsCancellationRequested) throw;
                }
            }
        }
    }

    // 人数が減るのをじっと待つだけのタスク
    private async UniTask MonitorPlayerLeft(CancellationToken ct)
    {
        var cm = ConnectionManager.Instance;
        var max = NetworkConfig.MatchingHostPlayerMax;

        // 人数が最大を下回るまで待機
        await UniTask.WaitUntil(() => cm.ClientPlayerNum.CurrentValue < max, cancellationToken: ct);
    }

    // サーバー側のゲームシーン突入準備.
    private async UniTask WatingForReady(CancellationToken ct)
    {
        // 例：5秒の演出やデータ読み込み待ち
        await UniTask.Delay(TimeSpan.FromSeconds(5), cancellationToken: ct);
    }

    // プレイヤー人数まち.
    private async UniTask StartGame(CancellationToken ct)
    {
        await UniTask.Yield();

        _stateRP.Value = MatchState.Success;
        var cm = ConnectionManager.Instance;
        if ( cm!=null)
        {
            if(cm.IsServer)
            {
                // サーバー側でシーン遷移させる.
                await cm.LoadScene("scenes/game", UnityEngine.SceneManagement.LoadSceneMode.Single);
            }
            else
            {
                // サーバー側のロードシーンを待つ.
                // シーンロード時にトークンがキャンセルされるのでそちらで終了.
                await UniTask.Delay(TimeSpan.FromSeconds(30), cancellationToken: ct);
            }
        }
    }


    IDisposable _disposable;
    private void SetupEvent()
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
                if (NetworkManager.Singleton.LocalClientId == clientId )
                {
                    Debug.Log($"自分:{clientId}がRoomに接続しました");
                }
                else
                {
                    Debug.Log($"clientId:{clientId}がRoomに接続しました");
                }
            }
            else
            {
                
                if ( NetworkManager.Singleton.LocalClientId == clientId )
                {
                    Debug.Log($"自分:{clientId}がRoomから切断されました");
                    Stop();  
                }
                else
                {
                    Debug.Log($"clientId:{clientId}がRoomから切断されました");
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

        if ( _stateRP.Value != MatchState.Idle)
        {
            Debug.Log($"MachingHostを終了します {_stateRP.Value} to Idle");
        }
       
        _stateRP.Value = MatchState.Idle;
    }

    public void OnDestroy()
    {
        Stop();        
    }
}
