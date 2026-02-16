using UnityEngine;
using System.Collections.Generic;
using System.Threading.Tasks;

public class AppController : MonoBehaviour
{
    // アプリケーションの起動時の設定
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void LightweightMode()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 30;
        Application.runInBackground = true;

        //QualitySettings.SetQualityLevel(0, true);
        //QualitySettings.shadows = ShadowQuality.Disable;
        QualitySettings.lodBias = 0.5f;

        Time.fixedDeltaTime = 1f / 30f;

        // Unity Main Thread Guard Initialize_
        UnityThreadGuard.Init();
    }

    public static AppController Instance { get; private set; }

    // 管理するマネージャーたち
    private List<IManager> _managers = new List<IManager>();

    // 各マネージャーのプロパティ（外部からアクセス用）
    public ConnectionManager Connection { get; private set; }
    // public DataManager Data { get; private set; } // 今後追加

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // マネージャーのインスタンスを生成・登録
        SetupManagers();
    }

    private void SetupManagers()
    {
        // ここでインスタンスを取得/生成してリストに入れる
        Connection = GetComponentInChildren<ConnectionManager>();
        
        _managers.Add(Connection);
        // _managers.Add(Data); // 今後増えたらここに追加するだけ
    }

    public async Task InitializeAllServices()
    {
        // 1. Unity Services 自体の初期化（全サービス共通の土台）
        await Unity.Services.Core.UnityServices.InitializeAsync();

        // 2. 登録された各マネージャーを順番に初期化
        foreach (var manager in _managers)
        {
            await manager.InitializeAsync();
        }
    }

    private void OnApplicationQuit()
    {
        Debug.Log("AppController: Starting Shutdown Sequence...");

        // 起動順と逆に終了させていく.
        var reverseManagers = new List<IManager>(_managers);
        reverseManagers.Reverse();

        foreach (var manager in reverseManagers)
        {
            try 
            {
                manager.Shutdown();
            }
            catch (System.Exception e)
            {
                // 一つのマネージャーが失敗しても、他を止めてはいけない
                Debug.LogError($"{manager.GetType().Name} shutdown failed: {e.Message}");
            }
        }
    }
}