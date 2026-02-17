using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

public class Lobby : MonoBehaviour
{
    private MatchingHost _matchingHost;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        SetUp();
    }

    void SetUp()
    {
        var uiDocument = GetComponent<UIDocument>();
        var _root = uiDocument.rootVisualElement;
        var startButton = _root.Q<Button>("Button-StartMatching");
        startButton.clicked += () =>
        {
            var isStart = StartMatching();
            if ( isStart )
            {
                startButton.SetEnabled(false);
            }
        };
        _root.Q<Button>("Button-GoHome").clicked += () =>
        {
            // マッチングの切断処理はOnDestroyにまかせる.
            // いまは同期ロード.
            AppSceneManager.Instance.LoadSceneSaftyAsync("Scenes/Home").Forget();
        };
    }
    
    private bool StartMatching()
    {
        if (_matchingHost!=null)
        {
            // ダイアログはまだない.
            Debug.LogError("すでにマッチング中です");
            return false;
        }

        // マッチング処理開始.
        _matchingHost = GetComponent<MatchingHost>();
        _matchingHost.StartMatching();

        return true;
    }

    private void Oestroy()
    {
        if (_matchingHost!=null)
        {
            _matchingHost.Stop();
            _matchingHost = null;
        }        
    }
}
