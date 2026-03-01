using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class OutlineFeature : ScriptableRendererFeature
{
    [SerializeField] private Shader m_Shader;
    private Material m_Material;

    [SerializeField] private Shader m_PostShader;
    private Material m_PostMaterial;

    private OutlineRenderPass m_Pass;

    // Featureの初期化：エディタで設定を変更した際などに呼ばれる
    public override void Create()
    {
        if (m_Shader == null)
        {
            // シェーダーが未設定の場合は、名前から検索を試みる（任意）
            m_Shader = Shader.Find("Custom/ObjectIDWriter");
        }

        if (m_Shader != null)
        {
            m_Material = CoreUtils.CreateEngineMaterial(m_Shader);
        }

        m_Pass = new OutlineRenderPass(m_Material);

        // 実行タイミング：透明物の描画後（ポストプロセスに近いタイミング）
        m_Pass.renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
    }

    // 毎フレーム、レンダラーにパスを登録する
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (m_Material == null) return;

        // パスをレンダリングキューに追加
        renderer.EnqueuePass(m_Pass);
    }

    // メモリリーク防止：マテリアルを破棄
    protected override void Dispose(bool disposing)
    {
        CoreUtils.Destroy(m_Material);
    }
}