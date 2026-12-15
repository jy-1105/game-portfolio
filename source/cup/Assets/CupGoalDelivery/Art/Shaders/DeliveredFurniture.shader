Shader "CupGoalDelivery/Furniture Finish"
{
    Properties
    {
        _Color ("Surface colour", Color) = (1,1,1,1)
        _Grain ("Finish (plain, timber, plaster, linen)", Float) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.35
        _Metallic ("Metallic", Range(0,1)) = 0
        _Glow ("Daylight / lamp fill", Range(0,1)) = 0
    }
    HLSLINCLUDE
    float3 HomeFinish(float3 tint, float2 uv, float grain)
    {
        if (grain < 0.5) return tint;
        if (grain < 1.5)
        {
            float bend = .17*sin(uv.x*2.9 + uv.y*3.3) + .095*sin(uv.x*5.2+uv.y*6.1);
            float ring = sin((uv.y*14.0 + bend)*6.28318);
            float fine = sin((uv.y*51.0 + bend*.8)*6.28318);
            return tint * (1 + ring*.032 + fine*.011);
        }
        if (grain < 2.5)
            return tint * (1 + .009*sin(uv.x*43.4+uv.y*84.2)*sin(uv.y*27.1-uv.x*75.4));
        return tint * (1+.018*sin(uv.x*173.0)*sin(uv.y*138.0));
    }
    ENDHLSL
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
        Pass
        {
            Name "FurnitureForward"
            Tags {"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Grain, _Smoothness, _Metallic, _Glow;
            CBUFFER_END
            struct InputDataHome { float3 xyz : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct Interpolated { float4 pos : SV_POSITION; float3 ws : TEXCOORD0; half3 n : TEXCOORD1; float2 uv : TEXCOORD2; half fog : TEXCOORD3; half3 vertexLight : TEXCOORD4; };
            Interpolated Vert(InputDataHome i)
            {
                Interpolated o;
                o.ws=TransformObjectToWorld(i.xyz);
                o.pos=TransformWorldToHClip(o.ws);
                o.n=TransformObjectToWorldNormal(i.n);
                o.uv=i.uv;
                o.fog=ComputeFogFactor(o.pos.z);
                o.vertexLight=VertexLighting(o.ws,o.n);
                return o;
            }
            half3 ShadeHome(Light l,half3 n,half3 v,half3 baseTint)
            {
                half diffuse=saturate(dot(n,l.direction));
                half gloss=pow(saturate(dot(n,SafeNormalize(v+l.direction))),lerp(12.0,96.0,_Smoothness));
                return (baseTint*diffuse + lerp(half3(.065,.065,.065),baseTint,_Metallic)*gloss*_Smoothness*diffuse)
                    * l.color * (l.distanceAttenuation*l.shadowAttenuation);
            }
            half4 Frag(Interpolated i) : SV_Target
            {
                half3 n=normalize(i.n), v=SafeNormalize(GetWorldSpaceViewDir(i.ws));
                half3 albedo=HomeFinish(_Color.rgb,i.uv,_Grain);
                half3 c=albedo*(max(SampleSH(n),half3(.075,.075,.075))+_Glow);
                Light mainLight=GetMainLight(TransformWorldToShadowCoord(i.ws));
                c+=ShadeHome(mainLight,n,v,albedo);
                #if defined(_ADDITIONAL_LIGHTS)
                for(uint j=0;j<GetAdditionalLightsCount();j++)
                    c+=ShadeHome(GetAdditionalLight(j,i.ws),n,v,albedo);
                #elif defined(_ADDITIONAL_LIGHTS_VERTEX)
                c+=albedo*i.vertexLight;
                #endif
                return half4(MixFog(c,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
    SubShader
    {
        Tags {"RenderType"="Opaque" "Queue"="Geometry"}
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Standard fullforwardshadows addshadow vertex:VertexHome
        #include "UnityCG.cginc"
        float4 _Color;
        float _Grain, _Smoothness, _Metallic, _Glow;
        struct Input { float2 homeUv; };
        void VertexHome(inout appdata_full v,out Input o) { UNITY_INITIALIZE_OUTPUT(Input,o); o.homeUv=v.texcoord.xy; }
        void surf(Input i,inout SurfaceOutputStandard o)
        {
            // The built-in and universal passes share the same metre-scaled finishes.
            float2 uv=i.homeUv;
            float g=1;
            if (_Grain>.5 && _Grain<1.5) {
                float bend=.17*sin(uv.x*2.9+uv.y*3.3)+.095*sin(uv.x*5.2+uv.y*6.1);
                g+=.032*sin((uv.y*14+bend)*6.28318)+.011*sin((uv.y*51+bend*.8)*6.28318);
            } else if (_Grain>1.5 && _Grain<2.5)
                g+=.009*sin(uv.x*43.4+uv.y*84.2)*sin(uv.y*27.1-uv.x*75.4);
            else if (_Grain>2.5)
                g+=.018*sin(uv.x*173)*sin(uv.y*138);
            o.Albedo=_Color.rgb*g; o.Metallic=_Metallic; o.Smoothness=_Smoothness;
            o.Emission=_Color.rgb*_Glow; o.Alpha=1;
        }
        ENDCG
    }
    Fallback "Diffuse"
}
