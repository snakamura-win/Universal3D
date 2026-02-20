using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

public class AppSceneManager : MonoBehaviour, IManager
{
    public static AppSceneManager Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    /// <summary>
    /// Boot時に AppController から呼ばれる初期化処理
    /// </summary>
    public async UniTask InitializeAsync(System.Threading.CancellationToken externalCt)
    {
        // Task.CompletedTask の代わりに UniTask.CompletedTask または return だけでOK
        await UniTask.CompletedTask; 
    }

    public void Shutdown()
    {
    }

    public async UniTask LoadSceneSaftyAsync(string sceneName)
    {
        var ct = this.GetCancellationTokenOnDestroy();
        var screenCurtain = ScreenCurtain.Instance;
        screenCurtain.Show(AppConfig.CurtainReason.SceneTransition);

        try
        {
            // 空シーンでリセット
            SceneManager.LoadScene("Scenes/Empty");
            await UniTask.Yield(ct); 

            // 本命シーンロード
            await SceneManager.LoadSceneAsync(sceneName).ToUniTask(cancellationToken: ct);
        }
        catch (OperationCanceledException)
        {
            if (AppController.Instance.IsAppQuitting) 
            {
                Debug.LogAssertion("AppSceneManager has been destroyed during transition!");
            }
            throw; 
        }
        catch (Exception e)
        {
            Debug.LogAssertion($"致命的なシーン遷移エラー: {sceneName}\n{e}");
            throw;
        }
        finally
        {
            // マネージャーが生きている場合のみカーテンを閉じる
            if (screenCurtain != null)
            {
                screenCurtain.Hide(AppConfig.CurtainReason.SceneTransition);
            }
        }
    }

    public async UniTask LoadSceneAsync(string sceneName)
    {
        var ct = this.GetCancellationTokenOnDestroy();
        var screenCurtain = ScreenCurtain.Instance;
        screenCurtain.Show(AppConfig.CurtainReason.SceneTransition);

        try
        {
            // 次のシーンロード_
            await SceneManager.LoadSceneAsync(sceneName).ToUniTask(cancellationToken: ct);
        }
        catch (OperationCanceledException)
        {
            if (AppController.Instance.IsAppQuitting) 
            {
                Debug.LogAssertion("AppSceneManager has been destroyed during transition!");
            }
            throw; 
        }
        catch (Exception e)
        {
            Debug.LogAssertion($"致命的なシーン遷移エラー: {sceneName}\n{e}");
            throw;
        }
        finally
        {
            // マネージャーが生きている場合のみカーテンを閉じる
            if (screenCurtain != null)
            {
                screenCurtain.Hide(AppConfig.CurtainReason.SceneTransition);
            }
        }
    }

    // Multiplay時のシーン遷移専用(サーバー側のみ利用可).
    // サーバー側でシーン遷移 →　クライアント側でシーン遷移.
    // 遷移終了はNetworkManagerのイベントを購読して判断.
    public async UniTask LoadSceneNetworkAsync(string sceneName)
    {
        var ct = this.GetCancellationTokenOnDestroy();
        var screenCurtain = ScreenCurtain.Instance;
        screenCurtain.Show(AppConfig.CurtainReason.NetworkSceneTransition);

        try
        {
            var cm = ConnectionManager.Instance;
            // 次のシーンロード_
            bool success = await cm.LoadScene(sceneName);
            if (!success)
            {
                throw null;
            }
        }
        catch (OperationCanceledException)
        {
            if (AppController.Instance.IsAppQuitting) 
            {
                Debug.LogAssertion("AppSceneManager has been destroyed during transition!");
            }
            throw; 
        }
        catch (Exception e)
        {
            Debug.LogAssertion($"致命的なシーン遷移エラー: {sceneName}\n{e}");
            throw;
        }
        finally
        {
            // マネージャーが生きている場合のみカーテンを閉じる
            if (screenCurtain != null)
            {
                screenCurtain.Hide(AppConfig.CurtainReason.SceneTransition);
            }
        }
    }
}
