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
    }

    private class PassData
    {
        public TextureHandle src;
        public Material mat;
    }
}