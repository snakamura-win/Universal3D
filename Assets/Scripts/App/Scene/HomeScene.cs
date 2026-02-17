using UnityEngine;

public class HomeScene : MonoBehaviour
{
    void Start()
    {
        // 準備が整ったらスクリーン表示.
        ScreenCurtain.Instance.Hide(AppConfig.CurtainReason.AppInitializing);
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
