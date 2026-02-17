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

        // 終わったらHomeへ
        UnityEngine.SceneManagement.SceneManager.LoadScene("Scenes/HomeScene");
    }
}