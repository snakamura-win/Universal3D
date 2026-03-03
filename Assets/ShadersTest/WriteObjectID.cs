using UnityEngine;

public class WriteObjectID : MonoBehaviour
{
    [SerializeField]
    private int _objectId = 255;

    [SerializeField]
    private float _outlineWidht = 1.0f;

    private Renderer _renderer;

    public void Start()
    {
        _renderer = GetComponent<Renderer>();
        if ( _renderer != null )
        {
            // 特定のレンダラーにIDをセット
            var mpb = new MaterialPropertyBlock();
            mpb.SetFloat("_ObjectID", _objectId / 255.0f); // 例: 0~1の範囲で扱う場合
            mpb.SetFloat("_OutlineWidth", _outlineWidht);
            _renderer.SetPropertyBlock(mpb);
        }
    }

    public void OnDisable()
    {
        if (_renderer != null)
        {
            _renderer.SetPropertyBlock(null); // MPBを解除
            _renderer = null;
        }
    }
}
