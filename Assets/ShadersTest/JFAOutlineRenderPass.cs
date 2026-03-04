using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public class JFAOutlineRenderPass : ScriptableRenderPass
{
    private Material _objectMapMaterial; // ObjectMapWriter.shader
    private Material _jfaBaseMaterial;   // JFA_Outline_Complete.shader

    private List<Material> _jfaMaterialPool = new List<Material>();

    private int _jfaResolveDiv = 4;

    public JFAOutlineRenderPass(Material objectMapMat, Material jfaMat)
    {
        _objectMapMaterial = objectMapMat;
        _jfaBaseMaterial = jfaMat;
    }

    private Material GetMaterialInstance(int index)
    {
        while (_jfaMaterialPool.Count <= index) _jfaMaterialPool.Add(null);
        if (_jfaMaterialPool[index] == null)
        {
            _jfaMaterialPool[index] = new Material(_jfaBaseMaterial);
            _jfaMaterialPool[index].name = $"JFA_Step_Material_{index}";
            _jfaMaterialPool[index].hideFlags = HideFlags.DontSave;
        }
        return _jfaMaterialPool[index];
    }

    public void Cleanup()
    {
        if (_jfaMaterialPool == null) return;
        foreach (var mat in _jfaMaterialPool)
        {
            if (mat != null)
            {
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
        var cameraTargetDesc = cameraData.cameraTargetDescriptor;

        // --- 1. ObjectMap作成 (R,G:UV, B:PackedID, A:Width) ---
        var objectMapDesc = new TextureDesc(cameraTargetDesc.width, cameraTargetDesc.height) {
            format = GraphicsFormat.R16G16B16A16_SFloat,
            depthBufferBits = DepthBits.None,
            name = "ObjectMap"
        };
        TextureHandle objectMap = renderGraph.CreateTexture(objectMapDesc);

        // 第1引数に ShaderTagId、第2引数に CullResults、第3引数に Camera を渡すコンストラクタを使用する場合、
        // プロパティで RenderQueueRange を明示的に指定する必要があります。
        // 1. コンストラクタで基本情報を渡す
        var renderListDesc = new RendererListDesc(new ShaderTagId("OutlineTarget"), universalData.cullResults, cameraData.camera);
        renderListDesc.renderQueueRange = RenderQueueRange.opaque; 
        renderListDesc.sortingCriteria = SortingCriteria.CommonOpaque;
        renderListDesc.overrideMaterial = _objectMapMaterial;
        renderListDesc.overrideMaterialPassIndex = 0;
        renderListDesc.layerMask = -1;
        renderListDesc.renderingLayerMask = uint.MaxValue;

        // 3. Render Graph に登録
        RendererListHandle rlHandle = renderGraph.CreateRendererList(renderListDesc);

        using (var builder = renderGraph.AddRasterRenderPass<PassData>("WriteObjectMap", out var passData))
        {
            passData.rendererList = rlHandle;
            builder.UseRendererList(rlHandle);
            builder.SetRenderAttachment(objectMap, 0, AccessFlags.Write);
            builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Read);

            builder.SetRenderFunc((PassData data, RasterGraphContext context) => {
                // 背景クリア: PackedID(B)=0, Width(A)=0
                context.cmd.ClearRenderTarget(false, true, new Color(-1.0f, -1.0f, 0, 0));
                context.cmd.DrawRendererList(data.rendererList);
            });
        }

        // --- 2. JFA Seed Pass (境界1px抽出) ---
        var jfaDesc = new TextureDesc(cameraTargetDesc.width/_jfaResolveDiv, cameraTargetDesc.height/_jfaResolveDiv) {
            format = GraphicsFormat.R16G16B16A16_SFloat,
            name = "JFA_Buffer_A",
            filterMode = FilterMode.Point
        };
        TextureHandle seedMap = renderGraph.CreateTexture(jfaDesc);
        using (var builder = renderGraph.AddRasterRenderPass<SeedPassData>("JFA_Seed_Pass", out var passData))
        {
            builder.UseTexture(objectMap, AccessFlags.Read);
            passData.objectMap = objectMap;
            passData.jfaMaterial = _jfaBaseMaterial;
            builder.SetRenderAttachment(seedMap, 0, AccessFlags.Write);

            builder.SetRenderFunc((SeedPassData data, RasterGraphContext context) => {
                // Pass 0 を実行
                Blitter.BlitTexture(context.cmd, data.objectMap, new Vector4(1, 1, 0, 0), data.jfaMaterial, 0);
            });
        }

        // RecordRenderGraph 内のループ処理部分を差し替え
        // --- 3. JFA Jump Passes ---
        TextureHandle jfaB = renderGraph.CreateTexture(jfaDesc);
        int maxPixels = 64; // アウトラインの最大太さ（フル解像度基準）
        // フル解像度基準でイテレーションを計算（64なら6回だが、余裕を見て+1しても良い）
        int iterations = Mathf.CeilToInt(Mathf.Log(maxPixels, 2)); 
        //Debug.Log($"JfaJumpPath maxPixels:{maxPixels} iterations:{iterations}");

        TextureHandle currentSrc = seedMap;
        TextureHandle currentDst = jfaB;

        for (int i = iterations - 1; i >= 0; i--)
        {
            float fullStep = Mathf.Pow(2, i);
            float stepSize = fullStep / _jfaResolveDiv; // フル解像度1pxまで追い込むためのサブピクセル計算

            int poolIndex = (iterations - 1) - i;
            using (var builder = renderGraph.AddRasterRenderPass<JumpPassData>($"JFA_Jump_Step_{fullStep}px", out var passData))
            {
                var instance = GetMaterialInstance(poolIndex);
                builder.UseTexture(currentSrc, AccessFlags.Read);
                passData.src = currentSrc;
                passData.jfaInstance = instance;
                passData.stepSize = stepSize;
                builder.SetRenderAttachment(currentDst, 0, AccessFlags.Write);

                builder.SetRenderFunc((JumpPassData data, RasterGraphContext context) => {
                    data.jfaInstance.SetVector("_StepSize", new Vector2(data.stepSize, data.stepSize));
                    Blitter.BlitTexture(context.cmd, data.src, new Vector4(1, 1, 0, 0), data.jfaInstance, 1);
                });

                var temp = currentSrc;
                currentSrc = currentDst;
                currentDst = temp;
            }
        }

        // --- 4. Resolve Pass (テクセルサイズ情報の提供) ---
        using (var builder = renderGraph.AddRasterRenderPass<ResolveData>("JFA_Resolve", out var passData))
        {
            builder.UseTexture(currentSrc, AccessFlags.Read);
            builder.UseTexture(objectMap, AccessFlags.Read);
            passData.jfaResult = currentSrc;
            passData.objectMap = objectMap;
            passData.jfaMaterial = _jfaBaseMaterial;
            builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.Write);

            builder.SetRenderFunc((ResolveData data, RasterGraphContext context) => {
                // フル解像度のサイズ情報を渡す（盾のロジック用）
                data.jfaMaterial.SetVector("_ObjectMap_TexelSize", new Vector4(1.0f/cameraTargetDesc.width, 1.0f/cameraTargetDesc.height, cameraTargetDesc.width, cameraTargetDesc.height));
                data.jfaMaterial.SetTexture("_ObjectMap", data.objectMap);
                Blitter.BlitTexture(context.cmd, data.jfaResult, new Vector4(1, 1, 0, 0), data.jfaMaterial, 2);
            });
        }
    }

    private class PassData { public RendererListHandle rendererList; }
    private class SeedPassData { public TextureHandle objectMap; public Material jfaMaterial; }
    private class JumpPassData { public TextureHandle src; public Material jfaInstance; public float stepSize; }
    private class ResolveData { public TextureHandle objectMap; public TextureHandle jfaResult; public Material jfaMaterial; }
}