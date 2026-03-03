using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class JFAOutlineRenderPass : ScriptableRenderPass
{
    private Material _material;
    private Material _seedMaterial;

// マテリアルプール: JFAのステップ数分（最大12程度）のインスタンスを保持
    private List<Material> _jfaMaterialPool = new List<Material>();

    public JFAOutlineRenderPass(Material mat, Material seedMaterial)
    {
        _material = mat;
        _seedMaterial = seedMaterial;
    }

    private Material GetMaterialInstance(int index)
    {
        // リストのサイズを確保
        while (_jfaMaterialPool.Count <= index)
        {
            _jfaMaterialPool.Add(null);
        }

        // シーン遷移などで null になっていたら再生成
        if (_jfaMaterialPool[index] == null)
        {
            Material newMat = new Material(_seedMaterial);
            newMat.name = $"JFA_Step_Material_{index}";
            // シーン遷移で勝手に破棄されないようフラグを立てる（任意）
            newMat.hideFlags = HideFlags.DontSave; 
            _jfaMaterialPool[index] = newMat;
        }

        return _jfaMaterialPool[index];
    }

    // 外部から破棄するためのメソッド（RendererData等で呼び出す）
    public void Cleanup()
    {
        if (_jfaMaterialPool == null) return;
        foreach (var mat in _jfaMaterialPool)
        {
            if (mat != null) 
            {
                // エディタ実行中か否かで破棄方法を変えるのが一般的
                if (Application.isPlaying) Object.Destroy(mat);
                else Object.DestroyImmediate(mat);
            }
        }
        _jfaMaterialPool.Clear();
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalRenderingData universalData = frameData.Get<UniversalRenderingData>();
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
        var camera = cameraData.camera;
        var cameraTargetDesc = cameraData.cameraTargetDescriptor;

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
                context.cmd.ClearRenderTarget(false, true, new Color(-1.0f, -1.0f, 0, 0));
                context.cmd.DrawRendererList(data.rendererList);
            });
        }

        // 1. SeedMap テクスチャの作成（JFAの計算用なので、Depthは不要）
        var jfaDesc = new TextureDesc(cameraTargetDesc.width, cameraTargetDesc.height) {
            format = GraphicsFormat.R16G16B16A16_SFloat,
            name = "JFA_Buffer_A"
        };
        TextureHandle seedMap = renderGraph.CreateTexture(jfaDesc);

        // 2. Passの定義
        using (var builder = renderGraph.AddRasterRenderPass<SeedPassData>("JFA_Seed_Pass", out var passData))
        {
            builder.AllowPassCulling(false);
            
            // 重要：ソースとなる ObjectMap を Read として登録
            builder.UseTexture(objectMap, AccessFlags.Read);
            passData.objectMap = objectMap;

            passData.seedMaterial = _seedMaterial;
            
            // 書き込み先を設定
            builder.SetRenderAttachment(seedMap, 0, AccessFlags.Write );

            builder.SetRenderFunc((SeedPassData data, RasterGraphContext context) =>
            {
                // 第2引数の data.src がシェーダーの _BlitTexture にバインドされる
                // 第4引数の _seedMaterial の Pass 0 が実行される
                Blitter.BlitTexture(context.cmd, data.objectMap, new Vector4(1, 1, 0, 0), data.seedMaterial, 0);
            });
        }

        // 1. 2枚のバッファを用意
        TextureHandle jfaB = renderGraph.CreateTexture(jfaDesc); // SeedMap(BufferA)は既に作成済み

        // 2. ループ回数の計算 (例: 32ピクセル広げたい場合)
        int maxPixels = 32;
        int iterations = Mathf.CeilToInt(Mathf.Log(maxPixels, 2)); // 5回

        TextureHandle currentSrc = seedMap; // さっき作ったSeedMap
        TextureHandle currentDst = jfaB;

        for (int i = iterations - 1; i >= 0; i--)
        {
            float stepSize = Mathf.Pow(2, i);
            int poolIndex = (iterations - 1) - i; // ループごとの一意なインデックス
            
            using (var builder = renderGraph.AddRasterRenderPass<JumpPassData>($"JFA_Jump_Step_{stepSize}", out var passData))
            {
                // **流儀ポイント1**: 記録フェーズでマテリアルインスタンスを取得
                var instance = GetMaterialInstance(poolIndex);

                builder.AllowPassCulling(false);

                builder.UseTexture(currentSrc, AccessFlags.Read);
                passData.src = currentSrc;
                builder.SetRenderAttachment(currentDst, 0, AccessFlags.Write);

                passData.instanceSeedMaterial = instance;

                passData.stepSize = stepSize;

                builder.SetRenderFunc((JumpPassData data, RasterGraphContext context) =>
                {
                    data.instanceSeedMaterial.SetVector("_StepSize", new Vector2(data.stepSize, data.stepSize));
                    Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), data.instanceSeedMaterial, 1);
                });

                // AとBを入れ替える（ピンポン）
                var temp = currentSrc;
                currentSrc = currentDst;
                currentDst = temp;
            }
        }
        // 最終的な結果は currentSrc に入っている


        using (var builder = renderGraph.AddRasterRenderPass<ResolveData>("JFA_Resolve", out var passData))
        {
            // JFAの最終結果をRead
            builder.UseTexture(currentSrc, AccessFlags.Read);
            passData.jfaResult = currentSrc;
            
            // 最初に作った ObjectMap もマスク用にRead
            builder.UseTexture(objectMap, AccessFlags.Read);
            passData.objectMap = objectMap;

            passData.seedMaterial = _seedMaterial;

            // 書き込み先はメインのカラーバッファ
            builder.SetRenderAttachment(frameData.Get<UniversalResourceData>().activeColorTexture, 0, AccessFlags.Write);

            builder.SetRenderFunc((ResolveData data, RasterGraphContext context) =>
            {
                data.seedMaterial.SetTexture("_ObjectMap", data.objectMap);
                
                // Blend On / SrcAlpha OneMinusSrcAlpha の設定をしたマテリアルを使用
                Blitter.BlitTexture(context.cmd, data.jfaResult, new Vector4(1,1,0,0), data.seedMaterial, 2);
            });
        }
    }
    private class PassData
    {
        public RendererListHandle rendererList; // 描画するオブジェクトのリスト
        public TextureHandle objectMap;  // 2Pass目に渡すObjectMap.
    }

    private class SeedPassData
    {
        public TextureHandle objectMap;  // 2Pass目に渡すObjectMap.
        public Material seedMaterial;
    }

    private class JumpPassData
    {
        public TextureHandle src;  // 2Pass目の最終出力.
        public Material instanceSeedMaterial; // 各パス用にインスタンス化したマテリアル.
        public float stepSize;
    }

    private class ResolveData
    {
        public TextureHandle objectMap;  // ObjectMap.
        public TextureHandle jfaResult;  // 3Pass目の最終出力.
        public Material seedMaterial;
    }    
}