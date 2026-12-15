Shader "CupCaper/BuiltIn Optics"
{
 Properties
 {
  _Tint("Tint", Color) = (.88,.97,1,1)
  _Opacity("Base opacity", Range(0,1)) = .035
  _Fresnel("Edge reflection", Range(0,1)) = .65
  _Roughness("Reflection roughness", Range(0,1)) = .045
  _Refraction("Background contribution", Range(0,1)) = .04
  _Distortion("Screen distortion", Range(0,.03)) = .003
  _Ripple("Surface micro ripples", Range(0,1)) = 0
 }
 SubShader
 {
  Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
  // Capture separately for water, glass, and stream. Glass can then include
  // the water already drawn at queue 3000. This has a framebuffer-copy cost.
  GrabPass { }
  Pass
  {
   Name "Optics"
   Tags { "LightMode"="ForwardBase" }
   Blend SrcAlpha OneMinusSrcAlpha
   ZWrite Off
   Cull Off
   CGPROGRAM
   #pragma target 3.0
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile_fwdbase
   #pragma multi_compile_fog
   #include "UnityCG.cginc"
   #include "Lighting.cginc"
   sampler2D _GrabTexture;
   half4 _Tint;
   half _Opacity,_Fresnel,_Roughness,_Refraction,_Distortion,_Ripple;
   struct A { float4 vertex:POSITION; float3 normal:NORMAL; };
   struct V
   {
    float4 pos:SV_POSITION;
    float3 positionWS:TEXCOORD0;
    half3 normalWS:TEXCOORD1;
    float4 grabPos:TEXCOORD2;
    float3 positionOS:TEXCOORD3;
    UNITY_FOG_COORDS(4)
   };
   V Vert(A v)
   {
    V o; o.pos=UnityObjectToClipPos(v.vertex);
    o.positionWS=mul(unity_ObjectToWorld,v.vertex).xyz;
    o.normalWS=UnityObjectToWorldNormal(v.normal);
    o.positionOS=v.vertex.xyz; o.grabPos=ComputeGrabScreenPos(o.pos);
    UNITY_TRANSFER_FOG(o,o.pos);
    return o;
   }
   half4 Frag(V i, fixed facing:VFACE):SV_Target
   {
    half3 n=normalize(i.normalWS)*(facing>=0 ? 1 : -1);
    half3 v=normalize(UnityWorldSpaceViewDir(i.positionWS));
    float3 p=i.positionOS; float t=_Time.y;
    float3 ripple=float3(sin(p.x*430+p.z*213+t*2.3),0,cos(p.z*391-p.x*127-t*2.9));
    n=normalize(n+mul((float3x3)unity_ObjectToWorld,ripple)*_Ripple*.025);
    half f=.02+.98*pow(1-saturate(dot(n,v)),5);
    half3 reflectedDirection=reflect(-v,n);
    half4 probe=UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0,reflectedDirection,_Roughness*6);
    half3 reflection=DecodeHDR(probe,unity_SpecCube0_HDR);
    half3 l=normalize(UnityWorldSpaceLightDir(i.positionWS));
    half3 h=normalize(l+v+half3(.00001,.00001,.00001));
    half3 spec=_LightColor0.rgb*(pow(saturate(dot(n,h)),256)*2.4+pow(saturate(dot(n,h)),48)*.10);
    float2 uv=i.grabPos.xy/max(i.grabPos.w,.0001);
    float3 nv=mul((float3x3)UNITY_MATRIX_V,n);
    half3 scene=tex2D(_GrabTexture,saturate(uv+nv.xy*_Distortion)).rgb;
    half alpha=saturate(_Opacity+f*_Fresnel+_Refraction);
    half3 ambient=max(ShadeSH9(half4(n,1)),half3(0,0,0));
    half3 col=lerp(_Tint.rgb*(ambient*.35+.08),reflection,saturate(f*_Fresnel/max(alpha,.001)));
    col=lerp(col,scene*_Tint.rgb,saturate(_Refraction/max(alpha,.001)));
    col+=spec/max(alpha,.08);
    UNITY_APPLY_FOG(i.fogCoord,col);
    return half4(col,alpha);
   }
   ENDCG
  }
 }
 FallBack Off
}
