public class AppConfig
{
    public enum CurtainReason
    {
        SceneTransition,   // シーンの読み込み中
        NetworkSceneTransition, // マルチプレイ中のシーン遷移.
        NetworkConnecting, // NGOの接続処理中
        DataLoading,       // ゲームデータの初期化中
        ErrorDisplay,      // エラー画面表示中（背面操作防止）
        AppInitializing,    // 起動時の初期化
        ManualDebug         // デバッグ機能

    }
}
