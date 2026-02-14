using UnityEngine;

public class Naka
{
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
}
