using UnityEngine;

public class SetObjectID : MonoBehaviour
{
    [SerializeField]
    private int _objectId = 255;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        var renderer = GetComponent<Renderer>();
        // 特定のレンダラーにIDをセット
        var mpb = new MaterialPropertyBlock();
        mpb.SetFloat("_ObjectID", _objectId / 255.0f); // 例: 0~1の範囲で扱う場合
        renderer.SetPropertyBlock(mpb);
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
