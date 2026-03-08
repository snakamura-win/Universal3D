using UnityEngine;

public class HPBarUI : MonoBehaviour
{
    [Header("UI Components")]
    [SerializeField] private RectTransform fillImageRect;

    private Transform _target;
    private Vector3 _offset;
    private Camera _worldCamera;

    private Camera _uiCamera;
    private RectTransform _myRect;

    public void Initialize(Transform target, Vector3 offset, Camera mainCam, Camera uiCamera)
    {
        _target = target;
        _offset = offset;
        _worldCamera = mainCam;
        _uiCamera = uiCamera;
        _myRect = GetComponent<RectTransform>();

        Clear();
    }

    public void UpdatePosition()
    {
        if (_target == null) return;

        // 足元（ベース座標）のスクリーン位置を取得
        Vector3 baseScreenPos = _worldCamera.WorldToScreenPoint(_target.position);
        // 3D空間の座標をスクリーン座標に変換
        Vector3 topScreenPos = _worldCamera.WorldToScreenPoint(_target.position + _offset);

        // Zチェック（カメラの後ろにいる場合は非表示に）
        if (baseScreenPos.z < 0)
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
            return;
        }
        if (!gameObject.activeSelf) gameObject.SetActive(true);

        // 足元基準のx-zにTop基準のyでCameraの歪みに補正をかける.
        Vector3 finalScreenPos = new Vector3(baseScreenPos.x, topScreenPos.y, baseScreenPos.z);

        // 【重要】スクリーン座標(x,y)を、Canvas内のローカル座標に変換する
        // これにより、解像度やCanvasScalerのスケールを自動で打ち消します
        RectTransform canvasRect = _myRect.parent as RectTransform; // 親がCanvasの前提
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            canvasRect, 
            finalScreenPos, 
            _uiCamera, // UIカメラ（Overlay）を指定
            out Vector2 localPos
        );
        // UIの座標を更新（Z値にカメラからの距離をそのまま入れる）
        // これにより、さっき作ったシェーダーがZソートを正しく行う
        transform.localPosition = new Vector3(localPos.x, localPos.y, baseScreenPos.z);
    }

    public void SetHP(float current, float max)
    {
        float ratio = Mathf.Clamp01(current / max);

        var old = fillImageRect.localScale.x;
        if ( old < ratio )
        {
            Debug.Log("Hp Bar HP Up");
        }

        // Pivotを左(0)にしているので、Scaleを変えるだけで左端固定で縮む！
        fillImageRect.localScale = new Vector3(ratio, 1f, 1f);
    }

    public void Clear()
    {
        // Pivotを左(0)にしているので、Scaleを変えるだけで左端固定で縮む！
        fillImageRect.localScale = new Vector3(1f, 1f, 1f);
    }

    public float GetHPRate() => fillImageRect.localScale.x;
}
