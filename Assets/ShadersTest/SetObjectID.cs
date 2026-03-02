using UnityEngine;

public class SetObjectID : MonoBehaviour
{
    [SerializeField]
    private int _objectId = 255;
    [SerializeField]
    private float _outlineWidht = 1.0f;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        var renderer = GetComponent<Renderer>();
        // 特定のレンダラーにIDをセット
        var mpb = new MaterialPropertyBlock();
        mpb.SetFloat("_ObjectID", _objectId / 255.0f); // 例: 0~1の範囲で扱う場合
        mpb.SetFloat("_OutlineWidth", _outlineWidht);
        renderer.SetPropertyBlock(mpb);
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
