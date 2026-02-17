using Cysharp.Threading.Tasks;
using UnityEngine;

// HostClient型のマッチングを担当.
public class MatchingHost : MonoBehaviour
{
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    public async void StartMatching()
    {
        var ct = this.GetCancellationTokenOnDestroy();
        // 部屋にはいる.
        var join = await ConnectionManager.Instance.StartQuickMatch(ct);
        if (!join)
        {
            Stop();
        }
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void Stop()
    {
        // マッチングの終了.(切断する).
        ConnectionManager.Instance.Shutdown();
    }
}
