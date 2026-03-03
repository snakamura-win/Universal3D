Shader "Hidden/JFA_Outline_Final_Shielded"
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

        // JFAスコア計算関数
        float GetScore(float2 currentUV, float4 seedData, float aspect)
        {
            // 種がない、または無効なデータは除外
            if (seedData.x < -5.0) return -2000.0;

            float2 diff = (currentUV - seedData.xy);
            diff.x *= aspect;
            float dist = length(diff) * _ScreenParams.y;

            float priority = floor(seedData.z);
            float maxWidth = seedData.w;

            // 足切り：解像度誤差を考慮して少し広めに設定 (+4.0)
            if (dist > maxWidth + 4.0) return -2000.0; 

            // 精度問題回避のため、大きな値は使わず Priority(100倍) と ID差(0.01倍) で比較
            float idBias = frac(seedData.z) * 0.01;
            return (priority * 100.0) + idBias - dist; 
        }

        // デバッグ関数
        float4 CheckJFADebug(float2 uv, float4 bestData, float aspect)
        {
            if (bestData.x < -5.0) return float4(0, 0, 0, 0);

            float2 diff = (uv - bestData.xy);
            diff.x *= aspect;
            float dist = length(diff) * _ScreenParams.y;
            float maxWidth = bestData.w;

            // 異常値：100px以上離れた種を拾っている（赤）
            if (dist > 100.0) return float4(1, 0, 0, 1); 

            // 境界チェック：maxWidthのすぐ外側（緑）
            if (dist > maxWidth && dist < maxWidth + 2.0) return float4(0, 1, 0, 1);

            return float4(0, 0, 0, 0);
        }
        ENDHLSL

        // Pass 0: Seed
        Pass
        {
            Name "JFA_Seed"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag_Seed

            float4 Frag_Seed(Varyings input) : SV_Target {
                float2 uv = input.texcoord;
                float2 fullTexSize = _ObjectMap_TexelSize.xy;
                float4 bestSeed = float4(-10, -10, 0, 0);
                float bestScore = -2000.0;

                // 1/4解像度の1ピクセルに含まれる 4x4 の ObjectMap を走査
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
                            // GetScoreと一貫性のある基準で最も「強い」種を選ぶ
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

        // Pass 1: Jump (計算精度向上版)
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

                // 浮動小数点誤差を防ぐため 0.0001 を加算して整数化
                float2 currentPixel = floor(uv * res + 0.0001);
                float4 bestData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                float bestScore = GetScore(uv, bestData, aspect);

                float2 offsets[8] = { float2(-1,-1), float2(0,-1), float2(1,-1), float2(-1,0), float2(1,0), float2(-1,1), float2(0,1), float2(1,1) };
                
                [unroll]
                for (int j = 0; j < 8; j++) {
                    float2 targetPixel = currentPixel + offsets[j] * _StepSize;
                    
                    // 画面外サンプリング防止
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

        // Pass 2: Resolve (境界埋め立て強化版)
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

                // 1. 周囲9ピクセル（3x3）サンプリング（隙間対策）
                float4 jfaData = float4(-10, -10, 0, 0);
                float bestScore = -2000.0;

                [unroll]
                for(int x = -1; x <= 1; x++) {
                    for(int y = -1; y <= 1; y++) {
                        float2 sampleUV = uv + float2(x, y) * jfaTexelSize;
                        float4 d = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);
                        float s = GetScore(uv, d, aspect); 
                        if(s > bestScore) {
                            bestScore = s;
                            jfaData = d;
                        }
                    }
                }

                if (jfaData.x < -5.0) discard;

                // 2. 距離判定（わずかな「のりしろ」を維持）
                float2 diff = (uv - jfaData.xy);
                diff.x *= aspect;
                float dist = length(diff) * _ScreenParams.y;
                
                float fatWidth = jfaData.w + 1.5; 
                if (dist > fatWidth) discard;

                // 3. 盾のロジック（そのまま維持）
                float4 selfObj = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv);
                if (selfObj.b > 0)
                {
                    float2 fullTexel = _ObjectMap_TexelSize.xy;
                    bool isSelfEdge = false;
                    [unroll]
                    for(int ox = -2; ox <= 2; ox++) {
                        for(int oy = -2; oy <= 2; oy++) {
                            float4 n = SAMPLE_TEXTURE2D(_ObjectMap, sampler_PointClamp, uv + float2(ox, oy) * fullTexel);
                            if (abs(selfObj.b - n.b) > 0.0005) { isSelfEdge = true; break; }
                        }
                        if(isSelfEdge) break;
                    }
                    
                    if (!isSelfEdge) {
                        if (floor(selfObj.b) > floor(jfaData.z)) discard;
                        if (abs(selfObj.b - jfaData.z) < 0.0001) discard;
                    }
                }
                // ---------------------------------------------------------
                // 4. 色の復元 (IDのわずかな違いを色にする)
                // ---------------------------------------------------------
                float idVal = jfaData.z; 

                // IDの下1桁〜2桁くらいを抽出して色相(0~1)に変換
                // 大きなID（例：5001, 5002）でも、0.1, 0.2 ... と変化するようにします
                float h = frac(idVal * 0.333); // 0.333を掛けることで隣接IDの色を離す
                
                // 彩度と明度を固定した簡潔なHSV->RGB
                float3 color = saturate(float3(
                    abs(h * 6.0 - 3.0) - 1.0,
                    2.0 - abs(h * 6.0 - 2.0),
                    2.0 - abs(h * 6.0 - 4.0)
                ));

                // もし境界が「黒い隙間」なら、背景(discard)か、
                // あるいは Priority 判定で負けて「種(seedData.x)」が -10 になっている場所です。
                
                float edgeAlpha = saturate(fatWidth - dist);
                return float4(color, edgeAlpha);
            }
            ENDHLSL
        }
    }
}