using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using R3;
using System;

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
    
    private IDisposable _disposable;

    private bool StartMatching()
    {
        if (_matchingHost!=null)
        {
            // ダイアログはまだない.
            Debug.LogError("すでにマッチング中です");
            return false;
        }

        _matchingHost = GetComponent<MatchingHost>();

        // マッチング処理のステートを購読.
        _disposable = _matchingHost.StateRP
        .Skip(1)
        .Subscribe(state => 
        {
            Debug.Log($"現在のステートは: {state}");

            if (state == MatchingHost.MatchState.Idle)
            {
                Stop();
            }
        }).AddTo(this);

        // マッチング処理開始.
        _matchingHost.StartMatching().Forget();

        return true;
    }

    private void Stop()
    {
        // 購読を破棄.
        _disposable?.Dispose();
        _disposable = null;

        // 接続処理を停止.
        _matchingHost?.Stop();
        _matchingHost = null;

        // Matchingボタンをアクティブ.
        if (!AppController.Instance.IsAppQuitting)
        {
            var uiDocument = GetComponent<UIDocument>();
            var _root = uiDocument?.rootVisualElement;
            var startButton = _root?.Q<Button>("Button-StartMatching");
            startButton?.SetEnabled(true);
        }

    }

    private void OnDestroy()
    {
        Stop();
    }
}
