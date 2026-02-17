using Cysharp.Threading.Tasks;
using UnityEngine;

public class Home : MonoBehaviour
{
    void Start()
    {
        // 準備が整ったらスクリーン表示.
        ScreenCurtain.Instance.Hide(AppConfig.CurtainReason.AppInitializing);
    }

    public void StartLobby()
    {
        AppSceneManager.Instance.LoadSceneSaftyAsync("Scenes/Lobby").Forget();
    }
}
