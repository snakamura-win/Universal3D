using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[CreateAssetMenu(fileName = "NetworkConfig", menuName = "Config/NetworkConfig")]
public class NetworkConfig : ScriptableObject
{
    // シングルトンインスタンス（静的アクセス用）
    private static NetworkConfig _instance;
    public static NetworkConfig Instance
    {
        get
        {
            if (_instance == null)
            {
                // Resourcesフォルダ内の "NetworkConfig" アセットを読み込む
                _instance = Resources.Load<NetworkConfig>("NetworkConfig");
            }
            return _instance;
        }
    }

    // 初期値を定数として定義（リセット機能で使用）
    private const float DefaultConnectionTimeout = 2.0f;
    private const float DefaultConnectionHostTimeout = 2.0f;
    private const int DefaultMatchingHostPlayerMax = 2;
    private const float DefaultShutdownTimeout = 2.0f;

    // インスペクターで設定する実体（静的プロパティと名前が被らないようにリネーム）
    [SerializeField] private float _connectionTimeout = DefaultConnectionTimeout;
    [SerializeField] private float _connectionHostTimeout = DefaultConnectionHostTimeout;
    [SerializeField] private int _matchingHostPlayerMax = DefaultMatchingHostPlayerMax;
    [SerializeField] private float _shutdownTimeout = DefaultShutdownTimeout;
    [SerializeField] private bool _useLobbyAndRelay = false;

    // 外部からアクセスするための静的プロパティ
    // インスタンスがロードできていればその値を、なければデフォルト値を返す（これで今まで通りの書き方が可能）
    public static float ConnectionTimeout => Instance != null ? Instance._connectionTimeout : DefaultConnectionTimeout;
    public static float ConnectionHostTimeout => Instance != null ? Instance._connectionHostTimeout : DefaultConnectionHostTimeout;
    public static int MatchingHostPlayerMax => Instance != null ? Instance._matchingHostPlayerMax : DefaultMatchingHostPlayerMax;
    public static float ShutdownTimeout => Instance != null ? Instance._shutdownTimeout : DefaultShutdownTimeout;
    public static bool UseLobbyAndRelay => Instance != null ? Instance._useLobbyAndRelay : false;


    /// <summary>
    /// 設定値を初期値に戻す
    /// </summary>
    public void ResetToDefaults()
    {
        _connectionTimeout = DefaultConnectionTimeout;
        _connectionHostTimeout = DefaultConnectionHostTimeout;
        _matchingHostPlayerMax = DefaultMatchingHostPlayerMax;
        _shutdownTimeout = DefaultShutdownTimeout;
        _useLobbyAndRelay = false;
    }
}

#if UNITY_EDITOR
[CustomEditor(typeof(NetworkConfig))]
public class NetworkConfigEditor : Editor
{
    public override void OnInspectorGUI()
    {
        // 通常のインスペクター表示
        base.OnInspectorGUI();

        EditorGUILayout.Space();

        // リセットボタン
        if (GUILayout.Button("Reset to Defaults"))
        {
            NetworkConfig config = (NetworkConfig)target;
            Undo.RecordObject(config, "Reset Network Config"); // Undo対応
            config.ResetToDefaults();
            EditorUtility.SetDirty(config); // 変更を保存対象にする
        }
    }
}
#endif