using Cysharp.Threading.Tasks;
using R3;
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

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    public async void StartMatching()
    {
        var ct = this.GetCancellationTokenOnDestroy();
        _stateRP.Value = MatchState.Searching;
        // 部屋にはいる.
        var join = await ConnectionManager.Instance.StartQuickMatch(ct);
        if (!join)
        {
            _stateRP.Value = MatchState.Error;
            Stop();
            return;
        }
        _stateRP.Value = MatchState.Connecting;
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void Stop()
    {
        // マッチングの終了.(切断する).
        ConnectionManager.Instance.Shutdown();
    }
}
