using UnityEngine;
using System.Collections.Generic;
using Cysharp.Threading.Tasks; // 1. UniTaskのネームスペースを追加
using Unity.Services.Core;
using Unity.Services.Authentication;

public class AppController : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void LightweightMode()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 30;
        Application.runInBackground = true;
        QualitySettings.lodBias = 0.5f;
        Time.fixedDeltaTime = 1f / 30f;

        // UniTaskを使用する場合、独自のThreadGuardは不要になることが多いですが、
        // 既存の仕組みがある場合はそのまま呼び出します。
        // UnityThreadGuard.Init(); 
    }

    [SerializeField]
    private ConnectionManager _connectionManager;

    // アプリ終了時かの判定で利用.
    public bool IsAppQuitting { get; private set; }

    public static AppController Instance { get; private set; }

    private readonly List<IManager> _managers = new List<IManager>();

    public ConnectionManager Connection { get; private set; }
    public AppSceneManager SceneManager { get; private set; }

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        SetupManagers();

        // アプリ終了時処理を購読.
        Application.quitting += () => IsAppQuitting = true;
    }

    private void SetupManagers()
    {
        Connection = _connectionManager;
        if (Connection != null) _managers.Add(Connection);

        SceneManager = GetComponentInChildren<AppSceneManager>();
        if (SceneManager != null) _managers.Add(SceneManager);
    }

    // 2. Task を UniTask に変更
    public async UniTask InitializeAllServices()
    {
        // 3. GameObjectが破棄された時にタスクを止めるためのトークン
        var ct = this.GetCancellationTokenOnDestroy();

        try
        {
            Debug.Log("Initializing Unity Services...");
            var options = new InitializationOptions();
    
            // MPPMの各ウィンドウに固有のプロファイル名を割り当てる
            // これをしないと、全員同じユーザーとみなされてエラーになります
#if UNITY_EDITOR
            // コマンドライン引数からプロファイル名を決定する
            string profile = GetEditorProfileName();
            if (!string.IsNullOrEmpty(profile))
            {
                options.SetProfile(profile);
            }
#endif

            // Unity Servicesの初期化 (UniTaskはTaskからの暗黙変換に対応しています)
            await UnityServices.InitializeAsync(options).AsUniTask().AttachExternalCancellation(ct);

            // 4. 各マネージャーを順番に初期化
            foreach (var manager in _managers)
            {
                Debug.Log($"Initializing: {manager.GetType().Name}");
                // IManager側のInitializeAsyncもUniTaskを返す前提です
                await manager.InitializeAsync(ct);
            }
            
            Debug.Log("All services initialized successfully.");
        }
        catch (System.OperationCanceledException)
        {
            Debug.LogWarning("Initialization was cancelled because the AppController was destroyed.");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Initialization failed: {e.Message}");
            throw; // エラーを上位に伝播
        }
    }

    private void OnApplicationQuit()
    {
        Debug.Log("AppController: Starting Shutdown Sequence...");

        // 終了処理は通常同期的に行われるため、Reverseして実行
        for (int i = _managers.Count - 1; i >= 0; i--)
        {
            try
            {
                _managers[i].Shutdown();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"{_managers[i].GetType().Name} shutdown failed: {e.Message}");
            }
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// エディタ実行時にインスタンスごとのユニークなプロファイル名を取得する
    /// </summary>
    private string GetEditorProfileName()
    {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            // Multiplayer Play Mode (MPPM) は -tag <TagName> を付与する
            if (args[i] == "-tag" && i + 1 < args.Length)
            {
                return args[i + 1];
            }
            // ParrelSync は -customArgument <Arg> を付与する
            if (args[i] == "-customArgument" && i + 1 < args.Length)
            {
                return args[i + 1];
            }
        }
        // メインのエディタウィンドウ用
        return "Primary";
    }
#endif
}