using UnityEngine;

public class BootLoader : MonoBehaviour
{
    async void Start()
    {
        // AppControllerに全ての初期化を任せる
        await AppController.Instance.InitializeAllServices();

        // 終わったらHomeへ
        UnityEngine.SceneManagement.SceneManager.LoadScene("HomeScene");
    }
}