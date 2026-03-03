using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

public class OutlineRenderPass : ScriptableRenderPass
{
    private Material _material;

    public OutlineRenderPass(Material mat)
    {
        _material = mat;
    }
    
    // Unity 6 以降の推奨される録画メソッド
    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        // 必要なリソースをとってくる.
        UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalRenderingData universalData = frameData.Get<UniversalRenderingData>();
        var camera = cameraData.camera;
        var cameraTargetDesc = cameraData.cameraTargetDescriptor;

        // 1. 現在のバックバッファ（カラー）を取得
        TextureHandle srcColor = resourceData.activeColorTexture;
        if (!srcColor.IsValid()) return;

        // ObjectMap テクスチャの定義
        var texDesc = new TextureDesc(cameraTargetDesc.width, cameraTargetDesc.height) {
            format = GraphicsFormat.R16G16B16A16_SFloat,
            depthBufferBits = DepthBits.None,
            name = "ObjectMap"
        };
        TextureHandle objectMap = renderGraph.CreateTexture(texDesc);

        // RendererList の設定
        var sortingSettings = new SortingSettings(camera);
        // DrawRendererList を使う場合、ShaderTagId は元のオブジェクトが持つタグ（"OutlineTarget"等）を指定
        var renderListDesc = new RendererListDesc(new ShaderTagId("OutlineTarget"), universalData.cullResults, camera);
        renderListDesc.renderingLayerMask = uint.MaxValue;
        renderListDesc.renderQueueRange = RenderQueueRange.opaque;
        renderListDesc.overrideMaterial = _material; // ObjectMap 書き出し用シェーダー
        renderListDesc.overrideMaterialPassIndex = 0;
        
        RendererListHandle rlHandle = renderGraph.CreateRendererList(renderListDesc);

        // ラスタライズパスの登録
        using (var builder = renderGraph.AddRasterRenderPass<PassData>("WriteObjectMap", out var passData))
        {
            builder.AllowPassCulling(false);
            passData.rendererList = rlHandle;
            builder.UseRendererList(rlHandle); // Render Graph にリストの使用を通知
            
            builder.SetRenderAttachment(objectMap, 0, AccessFlags.Write);
            // メインの深度テクスチャを再利用して、不透明物との前後関係を一致させる
            builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Read);

            builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
            {
                // ID=0, 座標=-10 などでクリア
                context.cmd.ClearRenderTarget(false, true, new Color(-10, -10, 0, 0));
                context.cmd.DrawRendererList(data.rendererList);
            });
        }

        // --- PASS 2B: アウトライン合成 (Merge) ---
        using (var builder = renderGraph.AddRasterRenderPass<PostPassData>("OutlinePostPass", out var postData))
        {
            // 入力：コピーした画面(tempColor) + IDマップ(idMap)
            builder.UseTexture(objectMap, AccessFlags.Read);
            
            // 出力：元のフレームバッファ(srcColor)へ直接書き込む！(AlphaBlendしたいのでReadWrite指定)
            builder.SetRenderAttachment(srcColor, 0, AccessFlags.ReadWrite);

            postData.idMap = objectMap; // オブジェクトMAP.
            postData.postMat = _material; // アウトライン用のポストマテリアル.

            // TextureDesc からサイズを取得して Vector4 を作成
            var idDesc = renderGraph.GetTextureDesc(objectMap);
            float w = idDesc.width;
            float h = idDesc.height;
            postData.texelSize = new Vector4(1f / w, 1f / h, w, h);        

            builder.SetRenderFunc((PostPassData data, RasterGraphContext context) =>
            {
                data.postMat.SetTexture("_ObjectIDMap", data.idMap);

                // ★ 保存しておいたサイズをセット
                data.postMat.SetVector("_ObjectIDMap_TexelSize", data.texelSize);
                
                // srcColor(メイン) にAlphaBlendでエッジ描く
                Blitter.BlitTexture(context.cmd, data.idMap, new Vector4(1, 1, 0, 0), data.postMat, 1);
            });
        }
    }

    private class PassData
    {
        public RendererListHandle rendererList; // 描画するオブジェクトのリスト
        public TextureHandle objectMapTexture;  // 2Pass目に渡すObjectMap.
    }

    private class PostPassData
    {
        // 1パス目で作った ObjectIDMap のハンドル
        public TextureHandle idMap;
        
        // ポストプロセス（エッジ検出）用のパスを持つマテリアル
        public Material postMat;

        public Vector4 texelSize;
    }
}