// Projection of the MIRAGE output in a headset (VideoProjectionSurface): unlit, transparent, with the edges of the image faded out,
// so the DR video blends into the passthrough (or black) around it instead of ending at a hard frame.
// Single-pass instanced stereo (OpenXR) is supported. Alpha accumulates as straight coverage, so a passthrough underlay shows
// through exactly where the video fades.
Shader "MIRAGE/FeatheredProjection"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Feather ("Edge feather (fraction of the image)", Range(0, 0.25)) = 0.04
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        ZWrite Off
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Feather;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                float2 edge = min(input.uv, 1.0 - input.uv);
                float fade = _Feather > 0 ? smoothstep(0.0, _Feather, edge.x) * smoothstep(0.0, _Feather, edge.y) : 1.0;
                color.a *= fade;
                return color;
            }
            ENDHLSL
        }
    }
}
