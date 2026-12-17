Shader "Wheelchair VR/Interaction Outline"
{
    Properties
    {
        _LineColor ("Outline", Color) = (0.6, 0.77, 0.71, 1)
        _MeshCenter ("Expansion Center", Vector) = (0, 0, 0, 0)
        _ClipCenter ("Handle Center", Vector) = (0, 0, 0, 0)
        _ClipSize ("Handle Size", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+35" }
        Pass
        {
            Name "Outline"
            Cull Front
            ZWrite Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _LineColor;
                float4 _MeshCenter;
                float4 _ClipCenter;
                float4 _ClipSize;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 position = TransformObjectToWorld(input.positionOS.xyz);
                float3 radial = position - TransformObjectToWorld(_MeshCenter.xyz);
                // Radial expansion keeps the outline together at hard mesh seams.
                position += radial * rsqrt(max(dot(radial, radial), 1e-8)) * 0.003;
                output.positionCS = TransformWorldToHClip(position);
                output.positionOS = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                if (_ClipSize.x > 0)
                {
                    float3 room = _ClipSize.xyz - abs(input.positionOS - _ClipCenter.xyz);
                    clip(min(room.x, min(room.y, room.z)));
                }
                return _LineColor;
            }
            ENDHLSL
        }
    }
}
