using UnityEngine;
using UnityEngine.Rendering.Universal;

public class JFAOutlineFeature : ScriptableRendererFeature
{
    [SerializeField] private Material m_Material;

    [SerializeField] private Material m_SeedMaterial;

    private JFAOutlineRenderPass m_Pass;

    // Featureの初期化：エディタで設定を変更した際などに呼ばれる
    public override void Create()
    {
        m_Pass = new JFAOutlineRenderPass(m_Material, m_SeedMaterial);

        // 実行タイミング：透明物の描画後（ポストプロセスに近いタイミング）
        m_Pass.renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
    }

    // 毎フレーム、レンダラーにパスを登録する
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (m_Material == null || m_Pass == null) return;

        // パスをレンダリングキューに追加
        renderer.EnqueuePass(m_Pass);
    }

    // メモリリーク防止：マテリアルを破棄
    protected override void Dispose(bool disposing)
    {
        if (m_Pass!=null)
        {
            m_Pass.Cleanup();
            m_Pass = null;
        }
    }
}