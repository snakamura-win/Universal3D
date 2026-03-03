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

        // ObjectMap: Bチャンネルに PackedID (FloorでPriority, FracでID)
        TEXTURE2D(_ObjectMap);
        SAMPLER(sampler_ObjectMap);

        // JFAスコア計算関数
        float GetScore(float2 currentUV, float4 seedData, float aspect)
        {
            if (seedData.x < -5.0) return -1000000.0;

            float2 diff = (currentUV - seedData.xy);
            diff.x *= aspect;
            float dist = length(diff) * _ScreenParams.y;

            float priority = floor(seedData.z);
            float maxWidth = seedData.w;

            // 幅の外ならPriority加点を消す（これがないと細い線が太い線に負ける）
            float effectivePriority = (dist <= maxWidth + 0.5) ? priority : 0.0;

            return (effectivePriority * 2000.0) + (maxWidth - dist);
        }
        ENDHLSL

        // Pass 0: Seed (境界1px抽出)
        Pass
        {
            Name "JFA_Seed"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings input) : SV_Target {
                float2 uv = input.texcoord;
                float4 center = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                if (center.b <= 0) return float4(-10, -10, 0, 0);

                float2 texelSize = _BlitTexture_TexelSize.xy;
                bool isEdge = false;
                float2 offsets[4] = { float2(1,0), float2(-1,0), float2(0,1), float2(0,-1) };
                for (int j = 0; j < 4; j++) {
                    float4 neighbor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv + offsets[j] * texelSize);
                    if (abs(center.b - neighbor.b) > 0.0005) { isEdge = true; break; }
                }
                return isEdge ? float4(uv, center.b, center.a) : float4(-10, -10, 0, 0);
            }
            ENDHLSL
        }

        // Pass 1: Jump (計算パス - ここでは検閲せず情報をスルーさせる)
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
                float4 bestData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                float bestScore = GetScore(uv, bestData, aspect);

                float2 offsets[8] = { float2(-1,-1), float2(0,-1), float2(1,-1), float2(-1,0), float2(1,0), float2(-1,1), float2(0,1), float2(1,1) };
                [unroll]
                for (int j = 0; j < 8; j++) {
                    float4 nData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv + offsets[j] * _StepSize * _BlitTexture_TexelSize.xy);
                    float nScore = GetScore(uv, nData, aspect);
                    if (nScore > bestScore) { bestScore = nScore; bestData = nData; }
                }
                return bestData;
            }
            ENDHLSL
        }

        // Pass 2: Resolve (最終描画 - ここで「盾」による検閲を行う)
        Pass
        {
            Name "JFA_Resolve"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float4 jfaData = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (jfaData.x < -5.0) discard;

                // 1. 距離と幅の判定
                float2 diff = (uv - jfaData.xy);
                diff.x *= (_ScreenParams.x / _ScreenParams.y);
                float dist = length(diff) * _ScreenParams.y;
                if (dist > jfaData.w) discard;

                // 2. 【盾のロジック】自分のPriority vs 届いた情報のPriority
                float4 selfObj = SAMPLE_TEXTURE2D(_ObjectMap, sampler_ObjectMap, uv);
                float selfPackedID = selfObj.b;
                float incomingPackedID = jfaData.z;

                if (selfPackedID > 0)
                {
                    float selfPri = floor(selfPackedID);
                    float incomingPri = floor(incomingPackedID);

                    // A: 自分の方がPriorityが高い場合、外部からのエッジは「自分の体の下」にあるはずなので描画しない
                    if (selfPri > incomingPri) discard;

                    // B: 同じID（自分自身）の場合、内側の線なので描画しない
                    if (abs(selfPackedID - incomingPackedID) < 0.0005) discard;
                    
                    // C: 自分よりPriorityが高い敵が攻めてきた場合は、そのまま描画を許可（上書きされる）
                }

                // 3. 色とアルファ
                float edgeAlpha = saturate(jfaData.w - dist);
                int id = (int)(frac(incomingPackedID) * 1000.0 + 0.5);
                float hue = frac(id * 0.61803398875);
                float3 color = saturate(abs(frac(hue + float3(1.0, 2.0/3.0, 1.0/3.0)) * 6.0 - 3.0) - 1.0);

                return float4(color, edgeAlpha);
            }
            ENDHLSL
        }
    }
}