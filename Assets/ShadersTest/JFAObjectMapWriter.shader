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
                
                // ComputeScreenPos は float4 を返します
                float4 scrPos = ComputeScreenPos(output.positionCS);
                // screenUV を float4 として Varyings に渡すか、ここで除算します
                output.screenUV = scrPos.xy / scrPos.w;

                return output;
            }

            float4 frag(Varyings input) : SV_Target {
                UNITY_SETUP_INSTANCE_ID(input);

                float id = UNITY_ACCESS_INSTANCED_PROP(Props, _ObjectID);
                float width = UNITY_ACCESS_INSTANCED_PROP(Props, _OutlineWidth);
                float priority = UNITY_ACCESS_INSTANCED_PROP(Props, _Priority);
                
                // パッキング
                float packedID = priority + (id * 0.001);

                // エラー箇所の修正：
                // input.screenUV は既に vert で float2 になっているので、
                // そのまま float4 のコンストラクタに渡します。
                return float4(input.screenUV.x, input.screenUV.y, packedID, width);
            }
            ENDHLSL
        }
    }
}