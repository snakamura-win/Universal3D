Shader "Custom/InvertColor"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline" = "UniversalPipeline"}
        LOD 100
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "InvertPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // URPの標準ライブラリをインクルード
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // Blitterを使用するための定義
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            SAMPLER(sampler_BlitTexture);

            // 頂点シェーダーはBlit.hlslに定義されている「Vert」をそのまま使用可能
            // フラグメントシェーダーのみ定義します

            float4 Frag(Varyings input) : SV_Target
            {
                // Unity 6のBlitterがセットするテクスチャをサンプリング
                // _BlitTexture は Blit.hlsl 内で定義されています
                float4 color = SAMPLE_TEXTURE2D(_BlitTexture, sampler_BlitTexture, input.texcoord);

                // RGBを反転 (1.0 - color)
                // Alphaはそのまま維持するのが一般的です
                return float4(1.0 - color.rgb, color.a);
            }
            ENDHLSL
        }
    }
}