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

        // 1. 現在のバックバッファ（カラー）を取得
        TextureHandle srcColor = resourceData.activeColorTexture;
        if (!srcColor.IsValid()) return;

        // 2. 中間テクスチャの記述（メインバッファと同じ設定）
        var desc = renderGraph.GetTextureDesc(srcColor);
        desc.name = "ObjectMap";
        desc.format = GraphicsFormat.R8_UNorm;
        desc.depthBufferBits = 0; // カラーのみなのでデプスは不要
        TextureHandle intermediate = renderGraph.CreateTexture(desc);

        // "OutlineTarget" というタグを持っているパス（＝キーワードが設定可能なパス）だけを収集
        var shaderTagId = new ShaderTagId("OutlineTarget");
        var desc2 = new RendererListDesc(shaderTagId, universalData.cullResults, camera);

        // ★ ここで単一のマテリアルで上書きして描画！
        desc2.renderingLayerMask = uint.MaxValue;
        desc2.renderQueueRange = RenderQueueRange.opaque;
        desc2.overrideMaterial = _material; 
        desc2.overrideMaterialPassIndex = 0;

        RendererListHandle rlHandle = renderGraph.CreateRendererList(desc2);

        // 1. 現在の画面を保存するための一時バッファを作成
        var desc3 = renderGraph.GetTextureDesc(srcColor);
        desc3.name = "CopyOfFrameBuffer";
        desc3.depthBufferBits = 0; // カラーコピーなのでデプスは不要
        TextureHandle tempColor = renderGraph.CreateTexture(desc3);

        // --- PASS 2A: 現在の画面を一時バッファへ退避 (Copy) ---
        // ※これをしないと、合成時に「古い画面」を参照できません
        renderGraph.AddBlitPass(srcColor, tempColor, Vector2.one, Vector2.zero);

        // 1. RecordRenderGraph の中でパスを定義する際
        using (var builder = renderGraph.AddRasterRenderPass<PassData>("ObjectMapPass", out var passData))
        {
            // ★ ここが書き込み先の指定！
            // 第1引数に書き込みたいテクスチャのハンドル、第2引数にインデックス(0)を渡します。
            builder.SetRenderAttachment(intermediate, 0, AccessFlags.Write);
            builder.AllowPassCulling(false); // 必要に応じて

            // RendererListの設定（中身は省略）
            builder.UseRendererList(rlHandle);
            passData.rendererList = rlHandle;

            builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
            {
                // ここで実行される DrawRendererList は、
                // 上で SetRenderAttachment されたテクスチャに対して描き込みます。
                context.cmd.ClearRenderTarget(true, true, Color.clear);
                context.cmd.DrawRendererList(data.rendererList);
            });
        }

        // --- PASS 2B: アウトライン合成 (Merge) ---
        using (var builder = renderGraph.AddRasterRenderPass<PostPassData>("OutlinePostPass", out var postData))
        {
            // 入力：コピーした画面(tempColor) + IDマップ(idMap)
            builder.UseTexture(tempColor, AccessFlags.Read);
            builder.UseTexture(intermediate, AccessFlags.Read);
            
            // 出力：元のフレームバッファ(srcColor)へ直接書き込む！
            builder.SetRenderAttachment(srcColor, 0, AccessFlags.Write);

            postData.src = tempColor; // ★読み込み元は temp
            postData.idMap = intermediate;
            postData.postMat = _material;

            // TextureDesc からサイズを取得して Vector4 を作成
            var idDesc = renderGraph.GetTextureDesc(intermediate);
            float w = idDesc.width;
            float h = idDesc.height;
            postData.texelSize = new Vector4(1f / w, 1f / h, w, h);        

            builder.SetRenderFunc((PostPassData data, RasterGraphContext context) =>
            {
                data.postMat.SetTexture("_ObjectIDMap", data.idMap);

                // ★ 保存しておいたサイズをセット
                data.postMat.SetVector("_ObjectIDMap_TexelSize", data.texelSize);
                
                // temp(コピー) を読み込んで、srcColor(メイン) にアウトラインを乗せて描く
                Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), data.postMat, 1);
            });
        }

        // --- PASS 2: Invert (Intermediate -> Main) ---
        // using (var builder = renderGraph.AddRasterRenderPass<PassData>("InvertPass", out var passData))
        // {
        //     passData.src = intermediate;
        //     passData.mat = _material;
        //     builder.UseTexture(passData.src, AccessFlags.Read); // 中間バッファを読み込む
        //     builder.SetRenderAttachment(srcColor, 0, AccessFlags.Write); // メインに書き戻す

        //     builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
        //     {
        //         // マテリアル（反転シェーダー）を適用して描画
        //         Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), data.mat, 0);
        //     });
        // }
    }

    private class PassData
    {
        // Render Graphが管理するリソースの「ハンドル」を格納する
        public RendererListHandle rendererList; // 描画するオブジェクトのリスト
        public TextureHandle objectMapTexture;  // 書き込み先のテクスチャ
    }

    private class PostPassData
    {
        // 1パス目で作った ObjectIDMap のハンドル
        public TextureHandle idMap;
        
        // ポストプロセス（エッジ検出）用のパスを持つマテリアル
        public Material postMat;

        // カラーバッファを格納した中間バッファのハンドル
        public TextureHandle src;

        public Vector4 texelSize; // ★これを見越して追加        
    }
}