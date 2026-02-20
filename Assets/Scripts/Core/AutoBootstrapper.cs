using UnityEngine;
using UnityEngine.SceneManagement;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

public static class AutoBootstrapper
{
    private const string BOOT_PATH = "Assets/Scenes/Boot.unity";
    private const string KEY_SCENE = "AutoBoot_LastScene";
    private const string KEY_ENABLED = "AutoBoot_Enabled";

#if UNITY_EDITOR
    // --- エディタ専用の内部処理 ---
    
    [InitializeOnLoadMethod]
    private static void Init()
    {
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    [MenuItem("Tools/Enable Auto Boot")]
    private static void Toggle() => EditorPrefs.SetBool(KEY_ENABLED, !EditorPrefs.GetBool(KEY_ENABLED, true));

    [MenuItem("Tools/Enable Auto Boot", true)]
    private static bool Validate() { Menu.SetChecked("Tools/Enable Auto Boot", EditorPrefs.GetBool(KEY_ENABLED, true)); return true; }

    private static void OnPlayMode(PlayModeStateChange state)
    {
        if (!EditorPrefs.GetBool(KEY_ENABLED, true)) return;

        if (state == PlayModeStateChange.ExitingEditMode)
            EditorPrefs.SetString(KEY_SCENE, EditorSceneManager.GetActiveScene().path);

        if (state == PlayModeStateChange.EnteredPlayMode)
            if (EditorSceneManager.GetActiveScene().path != BOOT_PATH)
                EditorSceneManager.LoadScene(BOOT_PATH);
    }
#endif

    // --- ランタイム（ConnectionManager）から呼ぶ窓口 ---

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    public static void CheckAndReturn(System.Action onReturn)
    {
#if UNITY_EDITOR
        if (!EditorPrefs.GetBool(KEY_ENABLED, true)) return;

        string lastScene = EditorPrefs.GetString(KEY_SCENE, "");
        if (!string.IsNullOrEmpty(lastScene) && lastScene != SceneManager.GetActiveScene().path)
        {
            EditorPrefs.DeleteKey(KEY_SCENE);
            Debug.Log($"<color=cyan>【AutoBoot】</color> {lastScene} へ戻ります。");
            SceneManager.LoadScene(lastScene);
            
            // 遷移が発生したことを呼び出し元に伝える
            onReturn?.Invoke();
        }
#endif
    }
}