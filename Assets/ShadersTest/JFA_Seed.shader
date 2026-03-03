Shader "Hidden/JFA_Seed"
{
    Properties
    {
        _StepSize("Step Size", Vector) = (1.0,1.0,0.0,0.0)  // ← これを追加！
        // 他のプロパティ...
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _ObjectMap_TexelSize; // Unityが自動で設定するテクセルサイズ

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                
                // SAMPLE_TEXTURE2D_X を使う（VRやマルチビュー対応のため）
                float4 center = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                
                if (center.b <= 0) return float4(-10, -10, 0, 0);

                // テクセルサイズも _BlitTexture_TexelSize を使用
                float2 texelSize = _BlitTexture_TexelSize.xy;
                bool isEdge = false;

                float2 offsets[4] = { float2(1,0), float2(-1,0), float2(0,1), float2(0,-1) };
                for (int j = 0; j < 4; j++)
                {
                    float2 sampleUV = uv + offsets[j] * texelSize;
                    float4 neighbor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUV);
                    
                    if (abs(center.b - neighbor.b) > 0.001)
                    {
                        isEdge = true;
                        break;
                    }
                }

                return isEdge ? center : float4(-10, -10, 0, 0);
            }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // JFA_Jump.shader
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // ObjectMapWriter.shader 内
            CBUFFER_START(JfaParams)
                float2 _StepSize;
            CBUFFER_END

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 texelSize = _BlitTexture_TexelSize.xy;
                
                float4 bestData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                // 初期の最短距離を計算 (seedがない場所は非常に大きな値になる)
                float minSourceDist = length(uv - bestData.xy);
                if (bestData.x < -5.0) minSourceDist = 1000.0; 

                // 8方向のジャンプ先をチェック
                float2 offsets[8] = {
                    float2(-1, -1), float2( 0, -1), float2( 1, -1),
                    float2(-1,  0),                 float2( 1,  0),
                    float2(-1,  1), float2( 0,  1), float2( 1,  1)
                };

                [unroll]
                for (int j = 0; j < 8; j++)
                {
                    float2 sampleUV = uv + offsets[j] * _StepSize * texelSize;
                    float4 neighborData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);
                    
                    // 有効な種データを持っている場合
                    if (neighborData.x > -5.0)
                    {
                        float dist = distance(uv, neighborData.xy);
                        if (dist < minSourceDist)
                        {
                            minSourceDist = dist;
                            bestData = neighborData; // より近いエッジ情報を採用
                        }
                    }
                }

                return bestData;
            }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // JFA_Resolve.shader
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D(_ObjectMap); // 最初に作ったIDマップ
            SAMPLER(sampler_ObjectMap);

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;

                // 1. 元のオブジェクトがいるかチェック
                float4 objData = SAMPLE_TEXTURE2D(_ObjectMap, sampler_ObjectMap, uv);
                if (objData.b > 0)
                {
                    // オブジェクトの内部なので、アウトラインは描画しない
                    // (透明を返して後ろのメインカラーを見せる)
                    discard; 
                    return 0;
                }

                // 2. JFAの結果（最短エッジ情報）を取得
                // Blitter経由なら _BlitTexture に JFA最終結果が入っている想定
                float4 jfaData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                
                // 有効な種がない場合は終了
                if (jfaData.x < -5.0) discard;

                // 3. 距離を計算（アスペクト比を考慮）
                float2 diff = (uv - jfaData.xy);
                // 画面が横長なら X 方向の距離を補正しないと、線が楕円になる
                diff.x *= (_ScreenParams.x / _ScreenParams.y);
                float dist = length(diff);

                // 4. 太さとアンチエイリアス
                float targetWidth = jfaData.a; // 保存しておいた太さ
                float aa = 0.002; // アンチエイリアス用の遊び
                float edgeAlpha = 1.0 - smoothstep(targetWidth - aa, targetWidth, dist);

                if (edgeAlpha <= 0) discard;

                // 5. IDに応じた色付け（ここでは簡易的にIDを色に変換）
                // 本来は C# から渡した色配列やテクスチャを参照します
                float3 color = float3(1.000, 0.000, 0.000); 
                
                return float4(color, edgeAlpha);
            }
            ENDHLSL
        }        
    }
}