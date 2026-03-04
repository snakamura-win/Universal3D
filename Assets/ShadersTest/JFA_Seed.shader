Shader "Hidden/JFA_Outline_Fast_Shielded"
{
    Properties
    {
        [HideInInspector] _StepSize("Step Size", Vector) = (1.0, 1.0, 0.0, 0.0)
    }
    
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        TEXTURE2D(_ObjectMap);
        SAMPLER(sampler_ObjectMap);
        float4 _ObjectMap_TexelSize;

        // 軽量化したスコア計算（比較用の二乗距離版にする事も可能ですが、可読性重視でlengthを維持）
        float GetScore(float2 currentUV, float4 seedData, float aspect)
        {
            if (seedData.x < -5.0) return -2000.0;

            float2 diff = (currentUV - seedData.xy);
            diff.x *= aspect;
            float dist = length(diff) * _ScreenParams.y;

            float priority = floor(seedData.z);
            float maxWidth = seedData.w;

            if (dist > maxWidth + 4.0) return -2000.0; 

            float idBias = frac(seedData.z) * 0.01;
            return (priority * 100.0) + idBias - dist; 
        }
        ENDHLSL

        // Pass 0: Seed (精度維持のため変更なし)
        Pass
        {
            Name "JFA_Seed"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag_Seed

            // JFA_Outline_Fast_Shielded.shader の Pass 0: Frag_Seed 抜粋
            float4 Frag_Seed(Varyings input) : SV_Target {
                float2 uv = input.texcoord;
                float2 fullTexSize = _ObjectMap_TexelSize.xy;
                float4 bestSeed = float4(-10, -10, 0, 0);
                float bestScore = -2000.0;

                [unroll]
                for(int x = 0; x < 4; x++) {
                    for(int y = 0; y < 4; y++) {
                        float2 sampleUV = uv + (float2(x, y) - 1.5) * fullTexSize;
                        float4 center = SAMPLE_TEXTURE2D_X(_ObjectMap, sampler_PointClamp, sampleUV);
                        if (center.b <= 0) continue;

                        bool isEdge = false;
                        float2 offsets[4] = { float2(1,0), float2(-1,0), float2(0,1), float2(0,-1) };
                        for (int j = 0; j < 4; j++) {
                            float4 neighbor = SAMPLE_TEXTURE2D_X(_ObjectMap, sampler_PointClamp, sampleUV + offsets[j] * fullTexSize);
                            if (abs(center.b - neighbor.b) > 0.0005) { isEdge = true; break; }
                        }

                        if (isEdge) {
                            float s = (floor(center.b) * 100.0) + (frac(center.b) * 0.01);
                            if (s > bestScore) {
                                bestScore = s;
                                bestSeed = float4(sampleUV, center.b, center.a);
                            }
                        }
                    }
                }
                return bestSeed;
            }
            ENDHLSL
        }

        // Pass 1: Jump (計算簡略化)
        Pass
        {
            Name "JFA_Jump"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float2 _StepSize;

            float4 Frag(Varyings input) : SV_Target {
                float2 uv = input.texcoord;
                float aspect = _ScreenParams.x / _ScreenParams.y;
                float2 res = _BlitTexture_TexelSize.zw;
                float2 oneOverRes = _BlitTexture_TexelSize.xy;

                float2 currentPixel = floor(uv * res + 0.0001);
                float4 bestData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                float bestScore = GetScore(uv, bestData, aspect);

                float2 offsets[8] = { float2(-1,-1), float2(0,-1), float2(1,-1), float2(-1,0), float2(1,0), float2(-1,1), float2(0,1), float2(1,1) };
                
                [unroll]
                for (int j = 0; j < 8; j++) {
                    float2 targetPixel = currentPixel + offsets[j] * _StepSize;
                    if(any(targetPixel < 0) || any(targetPixel >= res)) continue;

                    float2 sampleUV = (targetPixel + 0.5) * oneOverRes;
                    float4 nData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);
                    float nScore = GetScore(uv, nData, aspect);
                    if (nScore > bestScore) {
                        bestScore = nScore;
                        bestData = nData;
                    }
                }
                return bestData;
            }
            ENDHLSL
        }

        // Pass 2: Resolve (5点サンプリング・軽量版)
        Pass
        {
            Name "JFA_Resolve"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag_Resolve

            float4 Frag_Resolve(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float aspect = _ScreenParams.x / _ScreenParams.y;
                float2 jfaTexelSize = _BlitTexture_TexelSize.xy; 

                // --- 【軽量化】3x3(9点) から 十字(5点) サンプリングへ ---
                float4 jfaData = float4(-10, -10, 0, 0);
                float bestScore = -2000.0;

                float2 crossOffsets[5] = {
                    float2(0, 0), float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1)
                };

                [unroll]
                for(int i = 0; i < 5; i++) {
                    float2 sampleUV = uv + crossOffsets[i] * jfaTexelSize;
                    float4 d = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);
                    float s = GetScore(uv, d, aspect); 
                    if(s > bestScore) {
                        bestScore = s;
                        jfaData = d;
                    }
                }

                if (jfaData.x < -5.0) discard;

                float2 diff = (uv - jfaData.xy);
                diff.x *= aspect;
                float dist = length(diff) * _ScreenParams.y;
                
                float fatWidth = jfaData.w + 1.5; 
                if (dist > fatWidth) discard;

                // --- 【軽量化】盾のロジック：
                float4 selfObj = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv);
                if (selfObj.b > 0)
                {
                    float2 f = _ObjectMap_TexelSize.xy;
                    // 上下左右のみ確認
                    float4 n1 = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv + float2(f.x, 0));
                    float4 n2 = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv + float2(-f.x, 0));
                    float4 n3 = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv + float2(0, f.y));
                    float4 n4 = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv + float2(0, -f.y));
                    
                    bool isSelfEdge = (abs(selfObj.b - n1.b) > 0.0005) || (abs(selfObj.b - n2.b) > 0.0005) ||
                                      (abs(selfObj.b - n3.b) > 0.0005) || (abs(selfObj.b - n4.b) > 0.0005);
                    
                    if (!isSelfEdge) {
                        if (floor(selfObj.b) > floor(jfaData.z)) discard;
                        if (abs(selfObj.b - jfaData.z) < 0.0001) discard;
                    }
                }

                // 色とアルファ
                float idVal = jfaData.z; 
                float h = frac(idVal * 0.333); 
                float3 color = saturate(float3(abs(h * 6.0 - 3.0) - 1.0, 2.0 - abs(h * 6.0 - 2.0), 2.0 - abs(h * 6.0 - 4.0)));

                return float4(color, saturate(fatWidth - dist));
            }
            ENDHLSL
        }
    }
}