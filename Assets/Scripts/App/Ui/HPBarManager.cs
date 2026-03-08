using System.Collections.Generic;
using UnityEngine;

// CameraのLateUpdateよりも後段で処理を行わないとジッターがでる.
// CinemachineBrainは200なのでそれよりも後ろに。

[DefaultExecutionOrder(500)]
public class HPBarManager : MonoSingleton<HPBarManager>
{
    [SerializeField] private HPBarUI _hpBarPrefab;
    [SerializeField] private Transform _canvasTransform;
    [SerializeField] private Camera _worldCamera;
    [SerializeField] private Camera _uiCamera;

    private List<HPBarUI> _pool = new List<HPBarUI>();
    private List<HPBarUI> _activeBars = new List<HPBarUI>();

    protected override void Awake()
    {
        base.Awake();
    }

    // HPバーを借りる
    public HPBarUI GetHPBar(Transform target, Vector3 offset)
    {
        HPBarUI bar = null;

        // プールに空きがあるか確認
        foreach (var p in _pool)
        {
            if (!p.gameObject.activeSelf)
            {
                bar = p;
                break;
            }
        }

        // なければ新しく作る
        if (bar == null)
        {
            bar = Instantiate(_hpBarPrefab, _canvasTransform);
            _pool.Add(bar);
        }

        bar.Initialize(target, offset, _worldCamera, _uiCamera);
        bar.gameObject.SetActive(true);
        _activeBars.Add(bar);
        return bar;
    }

    // 使い終わったら返す（ミニオンが死んだ時など）
    public void ReleaseBar(HPBarUI bar)
    {
        bar.gameObject.SetActive(false);
        _activeBars.Remove(bar);
    }

    void LateUpdate()
    {
        // アクティブなバー全員の位置を一括更新
        for (int i = _activeBars.Count - 1; i >= 0; i--)
        {
            _activeBars[i].UpdatePosition();
        }
    }
}
