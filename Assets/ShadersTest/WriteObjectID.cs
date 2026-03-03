using UnityEngine;

public class WriteObjectID : MonoBehaviour
{
    [SerializeField]
    private int _objectId = 255;

    [SerializeField]
    private float _outlineWidht = 1.0f;

    public void Start()
    {
        var renderer = GetComponent<Renderer>();
        if ( renderer != null )
        {
            // 特定のレンダラーにIDをセット
            var mpb = new MaterialPropertyBlock();
            mpb.SetFloat("_ObjectID", _objectId / 255.0f); // 例: 0~1の範囲で扱う場合
            mpb.SetFloat("_OutlineWidth", _outlineWidht);
            renderer.SetPropertyBlock(mpb);
        }
    }
}
