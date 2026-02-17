using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

using CurtainReason = AppConfig.CurtainReason;

/// <summary>
/// 画面全体を覆う暗転幕（カーテン）を管理するクラス。
/// UI Toolkitの初期化をUniTaskで安全に待ち、複数の理由（Reason）による表示管理を行います。
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class ScreenCurtain : MonoBehaviour
{
    public static ScreenCurtain Instance { get; private set; }

    [Header("UI Resources")]
    [SerializeField] private VisualTreeAsset curtainTemplate;
    
    [Header("Debug Monitor")]
    [Tooltip("現在表示されている理由の一覧")]
    [SerializeField] private List<string> activeReasonsMonitor = new List<string>();
    [Tooltip("UI Toolkitの実体が準備完了しているか")]
    [SerializeField] private bool isUIReady = false;

    private readonly HashSet<CurtainReason> _reasons = new HashSet<CurtainReason>();
    private VisualElement _container;
    private Label _statusLabel;
    private UIDocument _uiDoc;
    private bool _isTransitioning;

    private void Awake()
    {
        // シングルトンの設定
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent == null) DontDestroyOnLoad(gameObject);
            _uiDoc = GetComponent<UIDocument>();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// UI Toolkitの実体が生成され、操作可能になるまで待機する初期化フロー
    /// </summary>
    public async UniTask InitializeAsync()
    {
        // 1. rootVisualElementが生成されるのを待つ
        await UniTask.WaitUntil(() => _uiDoc.rootVisualElement != null);

        Debug.Log("_container null wait");

        // 2. UXMLから実体(CurtainContainer)が生成されて取得できるまでリトライ
        while (_container == null)
        {
            SetupUI(_uiDoc.rootVisualElement);
            if (_container != null) break;
            
            // UIエンジンの解析待ちのため1フレーム待機
            await UniTask.Yield(PlayerLoopTiming.Update);
        }

        isUIReady = true;
        
        // 初期の表示理由（アプリ起動中）を追加
        Show(CurtainReason.AppInitializing);
        
        Debug.Log($"ScreenCurtaion InitializeAsync End:{_container}");
        Debug.Log("<color=green>[ScreenCurtain] Initialization complete. Ready to control.</color>");
    }

    private void SetupUI(VisualElement root)
    {
        if (curtainTemplate == null) return;

        // 二重生成防止：既存の要素があれば削除
        var old = root.Q<VisualElement>("CurtainContainer");
        if (old != null) root.Remove(old);

        // テンプレートから生成
        var tree = curtainTemplate.Instantiate();
        _container = tree.Q<VisualElement>("CurtainContainer");
        _statusLabel = tree.Q<Label>("StatusLabel");
        
        if (_container != null)
        {
            // 全画面表示設定
            _container.style.position = Position.Absolute;
            _container.style.width = Length.Percent(100);
            _container.style.height = Length.Percent(100);
            root.Add(_container);
            _container.BringToFront();
        }
    }

    #region Public API

    /// <summary>
    /// 初期化が完了するまで外部からawaitして待機できます
    /// </summary>
    public async UniTask WaitUntilReady() => await UniTask.WaitUntil(() => isUIReady);

    /// <summary>
    /// 特定の理由で幕を表示します
    /// </summary>
    public void Show(CurtainReason reason)
    {
        if (_reasons.Add(reason))
        {
            UpdateVisuals();
        }
    }

    /// <summary>
    /// 特定の理由を解除します。すべての理由がなくなると幕が消えます
    /// </summary>
    public void Hide(CurtainReason reason)
    {
        if (_reasons.Remove(reason))
        {
            UpdateVisuals();
        }
    }

    /// <summary>
    /// すべての理由をクリアして強制的に幕を閉じます（デバッグ・復旧用）
    /// </summary>
    public void ForceReset()
    {
        Debug.LogWarning("[ScreenCurtain] ForceReset executed.");
        _reasons.Clear();
        UpdateVisuals();
    }

    #endregion

    private void UpdateVisuals()
    {
        // インスペクター監視用リストの更新
        activeReasonsMonitor = _reasons.Select(r => r.ToString()).ToList();

        // UIの準備ができていない場合はデータの更新のみで終了
        if (!isUIReady || _container == null) return;

        if (_reasons.Count > 0)
        {
            // 表示処理
            _container.style.display = DisplayStyle.Flex;
            _container.style.opacity = 1;
            // 表示時はパッと出すためにDurationを0に
            _container.style.transitionDuration = new List<TimeValue> { new TimeValue(0, TimeUnit.Second) };

            if (_statusLabel != null)
            {
                _statusLabel.text = $"Processing...\n({string.Join(", ", activeReasonsMonitor)})";
            }
        }
        else
        {
            // 理由が空ならフェードアウト開始
            FadeOutAsync().Forget();
        }
    }

    private async UniTaskVoid FadeOutAsync()
    {
        if (_isTransitioning || _container == null) return;
        _isTransitioning = true;

        // フェードアウト用のDuration設定（UXML側の設定よりこちらが優先される）
        _container.style.transitionDuration = new List<TimeValue> { new TimeValue(0.5f, TimeUnit.Second) };
        
        // スタイル変更を反映させるための1フレーム待機
        await UniTask.Yield(PlayerLoopTiming.Update);
        
        // 透明度を0へ（ここでアニメーション開始）
        _container.style.opacity = 0;

        // アニメーション完了を待つ (0.5s + 余裕分)
        await UniTask.Delay(600);

        // 待機中に新たな理由が追加されていなければ、完全に非表示(display:None)にする
        if (_reasons.Count == 0 && _container != null)
        {
            _container.style.display = DisplayStyle.None;
        }
        
        _isTransitioning = false;
    }
}