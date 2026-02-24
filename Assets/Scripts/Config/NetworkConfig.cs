public static class NetworkConfig
{
    // アプリ全体で共有するタイムアウト秒数
    public const float ConnectionTimeout = 7.0f;

    // ホスト用のタイムアウト秒数
    public const float ConnectionHostTimeout = 2.0f;

    // Host/Clientでのマッチング最大人数.
    public const int MatchingHostPlayerMax = 3;

    // Shutdown処理のタイムアウト秒数_
    public const float ShutdonwTimeout = 2.0f;
}