Shader "CupRimShimmer/GlassEdge"
{
    Properties
    {
        [HideInInspector] _GlintA ("Reflection A", Vector) = (0, 0.04, 0, 0)
        [HideInInspector] _GlintB ("Reflection B", Vector) = (0, 0.04, 0, 0)
        [HideInInspector] _GlintC ("Reflection C", Vector) = (0, 0.04, 0, 0)
        _Intensity ("Brightness of the catch", Range(0.5, 6)) = 4.5
        _Glow ("Extra light added on top (brighter than the background)", Range(0, 3)) = 1.8
        _ShoulderContrast ("Dark band inside the catch (reads on pale walls)", Range(0, 6)) = 5
    }
    HLSLINCLUDE
        float RimGaussian(float offset, float sigma)
        {
            float distanceInSigmas = offset / sigma;
            return exp2(-0.72134752 * distanceInSigmas * distanceInSigmas);
        }

        // x = centre in turns, y = angular standard deviation in turns, z = intensity.
        float RimStrength(float angle, float4 glint)
        {
            float distance = frac(angle - glint.x + 0.5) - 0.5;
            return saturate(glint.z) * RimGaussian(distance, clamp(glint.y, 0.002, 0.075));
        }

        float4 RimReflection(float2 uv, float4 glintA, float4 glintB, float4 glintC, float intensity, float shoulderContrast, float glow)
        {
            float along = saturate(RimStrength(uv.x, glintA)
                + RimStrength(uv.x, glintB)
                + RimStrength(uv.x, glintC));
            float across = uv.y;
            float feather = smoothstep(0.0, 0.12, across)
                * (1.0 - smoothstep(0.88, 1.0, across));
            float sheen = saturate(intensity * along * feather * (0.56 * RimGaussian(across - 0.60, 0.17)
                + 0.13 * RimGaussian(across - 0.55, 0.30)));
            // A faint, slightly darker band just inside the catch also reads against pale walls.
            float shoulder = saturate(shoulderContrast * along * feather * 0.115 * RimGaussian(across - 0.27, 0.13));
            float3 catchColor = float3(0.84, 0.94, 1.00); // slightly cool so it separates from warm pale walls
            float3 shoulderColor = float3(0.22, 0.28, 0.30);
            // Premultiplied blend: colour above alpha adds light, so the catch can outshine pale walls.
            float3 premultiplied = sheen * catchColor * (1.0 + glow) + shoulder * shoulderColor;
            return float4(premultiplied, saturate(sheen + shoulder));
        }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+40" }
        Pass
        {
            Name "GlassEdge"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend One OneMinusSrcAlpha
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _GlintA;
                float4 _GlintB;
                float4 _GlintC;
                float _Intensity;
                float _ShoulderContrast;
                float _Glow;
            CBUFFER_END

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

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return RimReflection(input.uv, _GlintA, _GlintB, _GlintC, _Intensity, _ShoulderContrast, _Glow);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+40" }
        Pass
        {
            Name "GlassEdgeBuiltin"
            Tags { "LightMode" = "Always" }
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend One OneMinusSrcAlpha
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "HLSLSupport.cginc"
            #include "UnityCG.cginc"

            float4 _GlintA;
            float4 _GlintB;
            float4 _GlintC;
            float _Intensity;
            float _ShoulderContrast;
            float _Glow;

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

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return RimReflection(input.uv, _GlintA, _GlintB, _GlintC, _Intensity, _ShoulderContrast, _Glow);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
