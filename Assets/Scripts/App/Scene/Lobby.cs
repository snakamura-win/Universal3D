using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using R3;
using System;

public class Lobby : MonoBehaviour
{
    private MatchingHost _matchingHost;
    private Button _btnMatch;
    private Button _btnBack;
    private Label _labelRole;
    private Label _labelState;
    private Label _labelPlayerNum;
    private Label _labelText;
    
    private IDisposable _disposable;

    void Awake()
    {
        SetUp();
    }

    void OnEnable()
    {
        _btnMatch.clicked += OnBtnMatch;
        _btnBack.clicked += OnBtnBack;
    }

    void OnDisable()
    {
        _btnMatch.clicked -= OnBtnMatch;
        _btnBack.clicked -= OnBtnBack;
    }

    private void OnBtnMatch()
    {
        var isStart = StartMatching();
        if ( isStart )
        {
            _btnMatch.SetEnabled(false);
        }
    }

    private void OnBtnBack()
    {
        // マッチングの切断処理はOnDestroyにまかせる.
        // いまは同期ロード.
        AppSceneManager.Instance.LoadSceneSaftyAsync("Scenes/Home").Forget();        
    }

    void SetUp()
    {
        _matchingHost = GetComponent<MatchingHost>();

        var uiDocument = GetComponent<UIDocument>();
        var _root = uiDocument.rootVisualElement;
        _btnMatch = _root.Q<Button>("BtnMatch");
        _btnBack = _root.Q<Button>("BtnBack");
        
        _labelRole = _root.Q<Label>("DebugRole");
        _labelPlayerNum = _root.Q<Label>("DebugPlayerNum");
        _labelState = _root.Q<Label>("DebugState");
        _labelText = _root.Q<Label>("DebugText");
        
        var cm = ConnectionManager.Instance;
        if ( cm != null)
        {
            cm.Status
            .Where( _ => ConnectionManager.Instance != null )
            .Subscribe( (status) =>
            {
                var cm = ConnectionManager.Instance;
                if ( status == ConnectionManager.ConnectionStatus.Offline )
                {
                    _labelRole.text = "offline";
                }
                else
                {
                    _labelRole.text = cm.IsServer ? "Server" : "Client";  
                }
            })
            .AddTo(this);

            cm.ClientPlayerNum.Subscribe( (playerNum) =>
            {
                _labelPlayerNum.text = $"{playerNum}/ {NetworkConfig.MatchingHostPlayerMax}";
            })
            .AddTo(this);
        }
        
        _labelState.text = _matchingHost.StateRP.CurrentValue.ToString();
        _labelText.text = "";
    }

    private bool StartMatching()
    {
        if (_matchingHost.StateRP.CurrentValue!=MatchingHost.MatchState.Idle)
        {
            Debug.LogError("すでにマッチング中です");
            return false;
        }

        // マッチング処理のステートを購読.
        _disposable = _matchingHost.StateRP
        .Skip(1)
        .Subscribe(state => 
        {
            Debug.Log($"現在のステートは: {state}");
            _labelState.text = state.ToString();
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
        _matchingHost.Stop();

        // Matchingボタンをアクティブ.
        if (AppController.Instance != null && !AppController.Instance.IsAppQuitting)
        {
            _btnMatch?.SetEnabled(true);
        }

    }

    private void OnDestroy()
    {
        Stop();
    }
}
