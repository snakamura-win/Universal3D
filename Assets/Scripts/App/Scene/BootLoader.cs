using UnityEngine;

public class BootLoader : MonoBehaviour
{
    async void Start()
    {
        // AppControllerに全ての初期化を任せる
        await AppController.Instance.InitializeAllServices();

        Debug.Log("Start ScreenCurtaion InitializeAsync");

        await ScreenCurtain.Instance.InitializeAsync();

        Debug.Log("BootScene to HomeScene");

#if UNITY_EDITOR
        // Editor作業中にBootシーン以外から起動されたときにここまでの初期化系を走らせてから作業シーンへ戻る.
        // ビルド時にはこの「呼び出し」自体が消滅し、引数のラムダ式も生成されません。
        bool isReturning = false;
        AutoBootstrapper.CheckAndReturn(() => isReturning = true);

        if (isReturning)
        {
            // 起動時の暗転をここで解除.
            ScreenCurtain.Instance.Hide(AppConfig.CurtainReason.AppInitializing);
            return;
        }
#endif

        // 終わったらHomeへ
        await AppSceneManager.Instance.LoadSceneSaftyAsync("Scenes/Home");
    }
}