using UnityEngine;
using UnityEngine.SceneManagement;

public class HomeScene : MonoBehaviour
{
    void Start()
    {
        // 準備が整ったらスクリーン表示.
        ScreenCurtain.Instance.Hide(AppConfig.CurtainReason.AppInitializing);
    }

    public void StartLobby()
    {
        // シーン遷移のフェード開始.
        ScreenCurtain.Instance.Show(AppConfig.CurtainReason.SceneTransition);

        var sceneChange = SceneManager.LoadSceneAsync("Scene/Lobby");

    }
}
