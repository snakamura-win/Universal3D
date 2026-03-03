Shader "Hidden/JFAObjectMapWriter"
{
    Properties {
        _ObjectID ("Object ID", Float) = 0.0
        _OutlineWidth ("Outline Width", Float) = 0.0
        _Priority ("Priority (0-255)", Float) = 128.0 // 追加：前後関係を制御する嘘のZ
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            Name "JFAObjectMap"
            Tags { "LightMode"="ObjectOutlineMap" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing // インスタンシング対応を明示
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings {
                float4 positionCS : SV_POSITION;
                float2 screenUV : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float, _ObjectID)
                UNITY_DEFINE_INSTANCED_PROP(float, _OutlineWidth)
                UNITY_DEFINE_INSTANCED_PROP(float, _Priority)
            UNITY_INSTANCING_BUFFER_END(Props)

            Varyings vert(Attributes input) {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vertexInput.positionCS;
                
                // ScreenUVの計算（ComputeScreenPosの方が安全です）
                float4 scrPos = ComputeScreenPos(output.positionCS);
                output.screenUV = scrPos.xy / scrPos.w;

                return output;
            }

            float4 frag(Varyings input) : SV_Target {
                UNITY_SETUP_INSTANCE_ID(input);

                float id = UNITY_ACCESS_INSTANCED_PROP(Props, _ObjectID);
                float width = UNITY_ACCESS_INSTANCED_PROP(Props, _OutlineWidth);
                float priority = UNITY_ACCESS_INSTANCED_PROP(Props, _Priority);
                
                // --- パッキング戦略 ---
                // R, G: 自分のピクセル座標 (JFAの初期化で使用)
                // B: ID と Priority をパッキング
                //    Priorityを整数部、IDを小数部に置くと、比較が楽になります
                //    例: 128.0 (Priority) + (ID / 1000.0)
                float packedID = priority + (id * 0.001);

                // A: 幅（そのまま渡す）
                return float4(input.screenUV, packedID, width, 1.0);
            }
            ENDHLSL
        }
    }
}