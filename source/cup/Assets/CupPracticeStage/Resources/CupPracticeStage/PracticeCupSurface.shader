Shader "CupPractice/HandGlassAndWater"
{
    Properties
    {
        _Tint ("Color", Color) = (0.8, 0.9, 0.95, 1)
        _Finish ("Surface", Float) = 0
        [HideInInspector] _Src ("Source Blend", Float) = 1
        [HideInInspector] _Dst ("Destination Blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth Write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite [_ZWrite]
            Blend [_Src] [_Dst]
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct Input { float4 vertex : POSITION; float3 normal : NORMAL; };
            struct Varyings { float4 clip : SV_POSITION; float3 normal : TEXCOORD0; float3 world : TEXCOORD1; };
            float4 _Tint;
            float _Finish;

            Varyings vert(Input v)
            {
                Varyings o;
                o.clip = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }
            float4 frag(Varyings p) : SV_Target
            {
                float3 n = normalize(p.normal);
                float3 viewDir = normalize(_WorldSpaceCameraPos.xyz - p.world);
                float3 lightDir = normalize(float3(.37, .82, -.44));
                float ndl = max(0, dot(n, lightDir));
                float fresnel = pow(1 - saturate(dot(n, viewDir)), 3);
                float3 reflected = reflect(-viewDir, n);
                float pane = smoothstep(.65, .97, reflected.y * .88 + reflected.x * .33);
                float glint = pow(saturate(dot(n, normalize(lightDir + viewDir))), 64);
                if (_Finish < .5)
                    return float4(_Tint.rgb * (.72 + .31 * ndl) + .028 * glint, 1);
                if (_Finish < 1.5)
                    return float4(lerp(_Tint.rgb, float3(.98,.99,1), pane + .1 * glint), saturate(.025 + .46 * fresnel + .15 * pane + .22 * glint));
                float3 water = lerp(_Tint.rgb * (.78 + .22 * ndl), float3(.80,.94,.96), .36 * pane + .35 * fresnel);
                return float4(water + .14 * glint, saturate(.49 + .23 * fresnel + .15 * glint));
            }
            ENDCG
        }
    }
}
