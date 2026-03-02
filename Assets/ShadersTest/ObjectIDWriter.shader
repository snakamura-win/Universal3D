Shader "Hidden/ObjectIDOutline"
{
    Properties
    {
        // Pass 0 で使用：各オブジェクトから注入されるID
        _ObjectID("Object ID", Float) = 0.0
        
        // Pass 1 で使用：インスペクターで調整したい場合
        _OutlineColor("Outline Color", Color) = (0, 0, 1, 1)
        _OutlineThreshold("Threshold", Range(0.0, 0.1)) = 0.001
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always 
        ZWrite Off 
        Cull Off

        // ------------------------------------------------------------------
        // Pass 0: Object ID Map 描画用 (overrideMaterialとして使用)
        // ------------------------------------------------------------------
        Pass
        {
            Name "ObjectIDPass"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes {
                float4 positionOS : POSITION;
            };
            struct Varyings {
                float4 positionCS : SV_POSITION;
            };

            // MaterialPropertyBlock からの値を反映させるための器
            CBUFFER_START(UnityPerMaterial)
                float _ObjectID;
            CBUFFER_END

            Varyings vert(Attributes input) {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            float4 frag(Varyings input) : SV_Target {
                // RチャンネルにIDを書き込む
                return float4(_ObjectID, 0, 0, 1);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 1: Edge Detection & Synthesis (Blitter.BlitTextureで使用)
        // ------------------------------------------------------------------
        Pass
        {
            Name "OutlineSynthesis"

            // このパスだけ「背景と混ぜる」設定にする
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert // CoreUtilsのBlitter用頂点シェーダーを使用
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // C# の SetGlobalTexture("_ObjectIDMap", ...) で渡されるテクスチャ
            TEXTURE2D_X(_ObjectIDMap);
            SAMPLER(sampler_ObjectIDMap);
            
            // テクスチャのピクセルサイズ（エッジ検出のオフセット計算に使用）
            float4 _ObjectIDMap_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineColor;
                float _OutlineThreshold;
            CBUFFER_END

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;
                float2 texelSize = _ObjectIDMap_TexelSize.xy; // C#から渡された値

                // 1. 中心ピクセルのIDを取得
                float idCenter = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv).r;

                // 2. 探索範囲を広げる (十字方向に1〜3ピクセル先までサンプリング)
                // ※ ここをループにしたり、斜め方向も含めるとさらに太く・綺麗になります
                float id_R1 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2( texelSize.x, 0)).r;
                float id_R2 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2( texelSize.x * 2.0, 0)).r;
                float id_R3 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2( texelSize.x * 3.0, 0)).r;

                float id_L1 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(-texelSize.x, 0)).r;
                float id_L2 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(-texelSize.x * 2.0, 0)).r;
                float id_L3 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(-texelSize.x * 3.0, 0)).r;

                float id_U1 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0,  texelSize.y)).r;
                float id_U2 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0,  texelSize.y * 2.0)).r;
                float id_U3 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0,  texelSize.y * 3.0)).r;

                float id_D1 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0, -texelSize.y)).r;
                float id_D2 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0, -texelSize.y * 2.0)).r;
                float id_D3 = SAMPLE_TEXTURE2D_X(_ObjectIDMap, sampler_LinearClamp, uv + float2(0, -texelSize.y * 3.0)).r;

                // 3. IDの差分を計算
                float diff = 0;
                diff += abs(idCenter - id_R1);// + abs(idCenter - id_R2) + abs(idCenter - id_R3);
                diff += abs(idCenter - id_L1);// + abs(idCenter - id_L2) + abs(idCenter - id_L3);
                diff += abs(idCenter - id_U1);// + abs(idCenter - id_U2) + abs(idCenter - id_U3);
                diff += abs(idCenter - id_D1);// + abs(idCenter - id_D2) + abs(idCenter - id_D3);

                // 閾値判定(0 or 1)
                // float edge = diff > _OutlineThreshold ? 1.0 : 0.0;

                // 閾値判定(SmoothStepで滑らかに)
                // 例: 閾値の 50% から 100% の間でフェードさせる
                float fadeStart = 0.0;
                float fadeEnd = 1.0;
                float edge = smoothstep(fadeStart, fadeEnd, diff);

                // 4. 合成 (元の色にアウトライン色を lerp)
                //float4 sceneColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
                //return lerp(sceneColor, _OutlineColor, edge);

                // 中間バッファとLerpする場合は↑をつかう。こちらはAlphaBlendで解決する.
                return float4(_OutlineColor.rgb, edge * _OutlineColor.a);
            }

            ENDHLSL
        }
    }
}