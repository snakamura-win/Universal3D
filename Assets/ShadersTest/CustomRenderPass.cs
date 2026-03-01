using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class CustomRenderPass : ScriptableRenderPass
{
    private Material _material;

    public CustomRenderPass(Material mat) => _material = mat;    
    
    // Unity 6 以降の推奨される録画メソッド
    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        // 必要なリソースをとってくる.
        UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();

        // 1. 現在のバックバッファ（カラー）を取得
        TextureHandle srcColor = resourceData.activeColorTexture;
        if (!srcColor.IsValid()) return;

        // 2. 中間テクスチャの記述（メインバッファと同じ設定）
        var desc = renderGraph.GetTextureDesc(srcColor);
        desc.depthBufferBits = 0; // カラーのみなのでデプスは不要
        TextureHandle intermediate = renderGraph.CreateTexture(desc);

        // --- PASS 1: Copy (Main -> Intermediate) ---
        using (var builder = renderGraph.AddRasterRenderPass<PassData>("CopyPass", out var passData))
        {
            passData.src = srcColor;
            builder.UseTexture(passData.src, AccessFlags.Read); // 読み込み宣言
            builder.SetRenderAttachment(intermediate, 0, AccessFlags.Write); // 書き込み先
            
            builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
            {
                // Blitでコピー
                Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), 0, false);
            });
        }

        // --- PASS 2: Invert (Intermediate -> Main) ---
        using (var builder = renderGraph.AddRasterRenderPass<PassData>("InvertPass", out var passData))
        {
            passData.src = intermediate;
            passData.mat = _material;
            builder.UseTexture(passData.src, AccessFlags.Read); // 中間バッファを読み込む
            builder.SetRenderAttachment(srcColor, 0, AccessFlags.Write); // メインに書き戻す

            builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
            {
                // マテリアル（反転シェーダー）を適用して描画
                Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), data.mat, 0);
            });
        }
    }

    private class PassData
    {
        public TextureHandle src;
        public Material mat;
    }
}