Shader "Hidden/JFA_Outline_Complete"
{
    Properties
    {
        _StepSize("Step Size", Vector) = (1.0, 1.0, 0.0, 0.0)
    }
    
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        // ObjectMapの構造: 
        // R,G: UV | B: PackedID (Priority + ID*0.001) | A: Width
        
        // JFA内部バッファの構造:
        // R,G: SeedUV | B: PackedID | A: Width
        ENDHLSL

        // ------------------------------------------------------------------
        // Pass 0: Seed (境界抽出パス)
        // ObjectMapから、隣接ピクセルとIDが異なる部分だけを抜き出す
        // ------------------------------------------------------------------
        Pass
        {
            Name "JFA_Seed"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float4 center = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                
                // 背景（PackedIDが0）ならシードの資格なし
                if (center.b <= 0) return float4(-10, -10, 0, 0);

                float2 texelSize = _BlitTexture_TexelSize.xy;
                bool isEdge = false;

                // 4近傍をチェックして「境界線」を見つける
                float2 offsets[4] = { float2(1,0), float2(-1,0), float2(0,1), float2(0,-1) };
                for (int j = 0; j < 4; j++)
                {
                    float4 neighbor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + offsets[j] * texelSize);
                    
                    // 隣とPackedID(B)が違えば、そこは境界
                    if (abs(center.b - neighbor.b) > 0.0005)
                    {
                        isEdge = true;
                        break;
                    }
                }

                // 境界ピクセルなら、(SeedUV.x, SeedUV.y, PackedID, Width) を出力
                return isEdge ? float4(uv, center.b, center.a) : float4(-10, -10, 0, 0);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 1: Jump (ジャンプフローディング実行パス)
        // 優先度(Priority)と有効幅を考慮した最強の比較ロジック
        // ------------------------------------------------------------------
        Pass
        {
            Name "JFA_Jump"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float2 _StepSize;

            float GetScore(float2 currentUV, float4 seedData, float aspect)
            {
                if (seedData.x < -5.0) return -100000.0;

                float2 diff = (currentUV - seedData.xy);
                diff.x *= aspect;
                float dist = length(diff) * _ScreenParams.y;

                float priority = floor(seedData.z);
                float maxWidth = seedData.w;

                // 【修正ポイント】
                // 自分の最大幅(maxWidth)の中にいる時だけ Priority を有効にする。
                // 外側にいる時は priority を 0 として扱い、距離だけで比較させる。
                float effectivePriority = (dist <= maxWidth) ? priority : 0.0;

                // スコア計算（Priorityの影響範囲を限定）
                return (effectivePriority * 2000.0) + (maxWidth - dist);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 texelSize = _BlitTexture_TexelSize.xy;
                float aspect = _ScreenParams.x / _ScreenParams.y;

                float4 bestData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                float bestScore = GetScore(uv, bestData, aspect);

                float2 offsets[8] = {
                    float2(-1,-1), float2(0,-1), float2(1,-1),
                    float2(-1, 0),               float2(1, 0),
                    float2(-1, 1), float2(0, 1), float2(1, 1)
                };

                [unroll]
                for (int j = 0; j < 8; j++)
                {
                    float2 sampleUV = uv + offsets[j] * _StepSize * texelSize;
                    float4 neighborData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);
                    
                    float neighborScore = GetScore(uv, neighborData, aspect);
                    if (neighborScore > bestScore)
                    {
                        bestScore = neighborScore;
                        bestData = neighborData;
                    }
                }
                return bestData;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 2: Resolve (最終描画/合成パス)
        // ------------------------------------------------------------------
        Pass
        {
            Name "JFA_Resolve"
            
            // 背景（カメラの絵）の上に重ねる設定
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            TEXTURE2D(_ObjectMap);
            SAMPLER(sampler_ObjectMap);

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;

                // 1. オブジェクトの「内側」は描画しない（マスク処理）
                float4 objData = SAMPLE_TEXTURE2D(_ObjectMap, sampler_ObjectMap, uv);
                if (objData.b > 0) discard;

                // 2. JFA結果を取得
                float4 jfaData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (jfaData.x < -5.0) discard;

                // 3. 最終的なピクセル距離判定
                float2 diff = (uv - jfaData.xy);
                diff.x *= (_ScreenParams.x / _ScreenParams.y);
                float distInPixels = length(diff) * _ScreenParams.y;

                float targetWidth = jfaData.w;
                
                // アンチエイリアス（1px幅で滑らかに消す）
                float edgeAlpha = saturate(targetWidth - distInPixels);
                if (edgeAlpha <= 0) discard;

                // 4. IDの復元 (PackedIDの小数部)
                // 0.255123 -> 255.123 -> 255
                float idRaw = frac(jfaData.z) * 1000.0;
                int id = (int)(idRaw + 0.5);

                // --- IDごとの色生成ロジック ---
                // IDを元に、色相(Hue)をずらして鮮やかな色を作る簡単な手法
                float hue = id * 0.61803398875; // 黄金比を使って色を分散させる
                hue = frac(hue);
                
                // 簡易的な HSL to RGB 変換
                float3 rgb = saturate(abs(frac(hue + float3(1.0, 2.0/3.0, 1.0/3.0)) * 6.0 - 3.0) - 1.0);
                
                // IDが0（背景）に近い場合は目立つように、それ以外は生成した色を使用
                float3 finalColor = (id == 0) ? float3(1, 1, 1) : rgb;

                // 境界をさらに見やすくするため、少し輝度を調整
                return float4(finalColor, edgeAlpha);
            }
            ENDHLSL
        }
    }
}