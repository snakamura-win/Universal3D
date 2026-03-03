using UnityEngine;

[ExecuteAlways] // エディタ上でもプレビューできるように
public class WriteObjectID : MonoBehaviour
{
    [SerializeField, Range(0, 255)]
    private int _objectId = 1;

    [SerializeField]
    private float _outlineWidth = 5.0f; // ピクセル単位の幅

    [SerializeField, Range(0, 255)]
    private int _priority = 128; // 前後関係（大きいほど手前）

    private Renderer _renderer;
    private MaterialPropertyBlock _mpb;

    private void OnEnable()
    {
        UpdateProperties();
    }

    // インスペクタで値をいじった時に即座に反映させる
    private void OnValidate()
    {
        UpdateProperties();
    }

    public void UpdateProperties()
    {
        if (_renderer == null) _renderer = GetComponent<Renderer>();
        if (_renderer == null) return;

        if (_mpb == null) _mpb = new MaterialPropertyBlock();

        // 1. ObjectID と Priority を正規化せずに「生の値」に近い状態で渡す
        // シェーダー側で priority + id * 0.001 を計算するため、そのまま渡してOKです
        _mpb.SetFloat("_ObjectID", (float)_objectId);
        _mpb.SetFloat("_OutlineWidth", _outlineWidth);
        _mpb.SetFloat("_Priority", (float)_priority);

        _renderer.SetPropertyBlock(_mpb);
    }

    private void OnDisable()
    {
        if (_renderer != null)
        {
            _renderer.SetPropertyBlock(null);
        }
    }
}