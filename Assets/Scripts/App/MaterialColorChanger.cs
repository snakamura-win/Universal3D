using UnityEngine;

[RequireComponent(typeof(Renderer))]
public class MaterialColorChanger : MonoBehaviour
{
    private Renderer _targetRenderer;
    private MaterialPropertyBlock _propBlock;

    // 文字列ではなくIDで保持するのがプロの鉄則（高速化）
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    void Awake()
    {
        _targetRenderer = GetComponent<Renderer>();
        _propBlock = new MaterialPropertyBlock();
    }

    /// <summary>
    /// 指定した色にプレイヤーの見た目を変える（メモリリークなし）
    /// </summary>
    public void ChangeColor(Color color, bool useEmission = false)
    {
        // 1. 現在のブロック状態を読み込む（上書き防止）
        _targetRenderer.GetPropertyBlock(_propBlock);

        // 2. 値をセット
        _propBlock.SetColor(BaseColorId, color);
        
        if (useEmission)
        {
            _propBlock.SetColor(EmissionColorId, color);
        }

        // 3. 反映
        _targetRenderer.SetPropertyBlock(_propBlock);
    }

    /// <summary>
    /// 全ての設定をクリアして元のマテリアルの状態に戻す
    /// </summary>
    public void ResetColor()
    {
        _targetRenderer.SetPropertyBlock(null);
    }
}