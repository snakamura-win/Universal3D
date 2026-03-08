using System.Collections.Generic;
using UnityEngine;

// CameraのLateUpdateよりも後段で処理を行わないとジッターがでる.
// CinemachineBrainは200なのでそれよりも後ろに。

// HPバーの制御ハンドル（データのみ保持し、表示はManagerが管理する）
public class HPBarHandle
{
    public Transform Target;
    public Vector3 Offset;
    public float CurrentHP = 100f;
    public float MaxHP = 100f;
    public HPBarUI AssignedUI; // 現在割り当てられているUI（画面外ならnull）

    public void SetHP(float current, float max)
    {
        CurrentHP = current;
        MaxHP = max;
        // 表示中なら即座に反映
        if (AssignedUI != null) AssignedUI.SetHP(current, max);
    }
}

[DefaultExecutionOrder(500)]
public class HPBarManager : MonoSingleton<HPBarManager>
{
    [SerializeField] private HPBarUI _hpBarPrefab;
    [SerializeField] private Transform _canvasTransform;
    [SerializeField] private Camera _worldCamera;
    [SerializeField] private Camera _uiCamera;
    [SerializeField] private float _viewportBuffer = 0.1f; // 画面外判定のバッファ（0.1 = 10%余裕をもたせる）
    [SerializeField] private int _initialPoolSize = 50; // プールを事前生成して実行中のInstantiateを避ける

    // 利用可能なUIをキューで管理し、O(1)で取得/返却
    private readonly Queue<HPBarUI> _availablePool = new Queue<HPBarUI>();

    // 全てのハンドルを管理。削除をO(1)にするため辞書も併用
    private readonly List<HPBarHandle> _handles = new List<HPBarHandle>();
    private readonly Dictionary<HPBarHandle, int> _handleToIndexMap = new Dictionary<HPBarHandle, int>();

    protected override void Awake()
    {
        base.Awake();
        PrewarmPool();
    }

    private void PrewarmPool()
    {
        for (int i = 0; i < _initialPoolSize; i++)
        {
            var bar = Instantiate(_hpBarPrefab, _canvasTransform);
            bar.gameObject.SetActive(false);
            _availablePool.Enqueue(bar);
        }
    }

    // HPバーの利用登録（UIはまだ生成されません）
    public HPBarHandle RegisterHPBar(Transform target, Vector3 offset)
    {
        var handle = new HPBarHandle { Target = target, Offset = offset };
        
        // ハンドルとインデックスを登録
        _handles.Add(handle);
        _handleToIndexMap[handle] = _handles.Count - 1;

        return handle;
    }

    // 登録解除
    public void UnregisterHPBar(HPBarHandle handle)
    {
        if (handle == null || !_handleToIndexMap.ContainsKey(handle)) return;

        // UIが割り当てられていれば回収
        if (handle.AssignedUI != null)
        {
            ReturnToPool(handle.AssignedUI);
            handle.AssignedUI = null;
        }

        // Swap-and-PopによるO(1)でのリスト要素削除
        int indexToRemove = _handleToIndexMap[handle];
        int lastIndex = _handles.Count - 1;
        HPBarHandle lastHandle = _handles[lastIndex];

        // 末尾の要素を削除対象の位置に上書き
        _handles[indexToRemove] = lastHandle;
        _handleToIndexMap[lastHandle] = indexToRemove; // 移動した要素のインデックスを更新

        // 末尾の要素（重複データ）を削除
        _handles.RemoveAt(lastIndex);
        _handleToIndexMap.Remove(handle);
    }

    private void ReturnToPool(HPBarUI bar)
    {
        if (bar == null) return;
        bar.gameObject.SetActive(false);
        _availablePool.Enqueue(bar);
    }

    private HPBarUI GetFromPool()
    {
        if (_availablePool.Count > 0)
        {
            return _availablePool.Dequeue();
        }
        
        // プールが空なら新規作成
        return Instantiate(_hpBarPrefab, _canvasTransform);
    }

    void LateUpdate()
    {
        if (_worldCamera == null) return;

        // 全ハンドルを走査して、画面内ならUIを割り当て、画面外なら回収する
        for (int i = 0; i < _handles.Count; i++)
        {
            var handle = _handles[i];
            if (handle.Target == null) continue;

            // 1. 可視判定 (WorldToViewportPoint は軽量です)
            Vector3 viewportPos = _worldCamera.WorldToViewportPoint(handle.Target.position + handle.Offset);
            bool isVisible = (viewportPos.z > 0 &&
                              viewportPos.x > -_viewportBuffer && viewportPos.x < 1 + _viewportBuffer &&
                              viewportPos.y > -_viewportBuffer && viewportPos.y < 1 + _viewportBuffer);

            if (isVisible)
            {
                // 画面内: UIが必要
                if (handle.AssignedUI == null)
                {
                    HPBarUI bar = GetFromPool();

                    // 初期化と現在のHP状態を適用
                    bar.Initialize(handle.Target, handle.Offset, _worldCamera, _uiCamera);
                    bar.SetHP(handle.CurrentHP, handle.MaxHP);
                    bar.gameObject.SetActive(true);
                    
                    handle.AssignedUI = bar;
                }

                // 位置更新
                handle.AssignedUI.UpdatePosition();
            }
            else
            {
                // 画面外: UI不要
                if (handle.AssignedUI != null)
                {
                    ReturnToPool(handle.AssignedUI);
                    handle.AssignedUI = null;
                }
            }
        }
    }
}
