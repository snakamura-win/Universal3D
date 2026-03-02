// ObjectMapWriter.shader
Shader "Hidden/JFAObjectMapWriter"
{
    Properties {
        _ObjectID ("Object ID", Float) = 1.0
        _OutlineWidth ("Outline Width", Float) = 0.02
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            Name "JFAObjectMap"
            // LightModeタグを独自のものにする（RenderGraphでこれを狙い撃ちして描画するため）
            Tags { "LightMode"="ObjectOutlineMap" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes {
                float4 positionOS : POSITION;
            };

            struct Varyings {
                float4 positionCS : SV_POSITION;
                float2 screenUV : TEXCOORD0;
            };

            // ObjectMapWriter.shader 内
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float, _ObjectID)
                UNITY_DEFINE_INSTANCED_PROP(float, _OutlineWidth)
            UNITY_INSTANCING_BUFFER_END(Props)

            Varyings vert(Attributes input) {
                Varyings output;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vertexInput.positionCS;
                
                // 画面上のUV座標を計算
                float4 projPos = output.positionCS;
                float2 uv = projPos.xy / projPos.w;
                // [-1, 1] -> [0, 1] に変換
                output.screenUV = uv * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                    output.screenUV.y = 1.0 - output.screenUV.y;
                #endif
                return output;
            }

            float4 frag(Varyings input) : SV_Target {
                // インスタンシングされている場合は各オブジェクトの値を、
                // そうでない場合は MaterialPropertyBlock の値を参照する
                float id = UNITY_ACCESS_INSTANCED_PROP(Props, _ObjectID);
                float width = UNITY_ACCESS_INSTANCED_PROP(Props, _OutlineWidth);
                
                return float4(input.screenUV, id, width);
            }
            ENDHLSL
        }
    }
}