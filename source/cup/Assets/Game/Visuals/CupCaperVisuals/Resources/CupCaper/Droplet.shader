Shader "CupCaper/BuiltIn Droplet"
{
 SubShader
 {
  Tags { "RenderType"="Transparent" "Queue"="Transparent+30" "IgnoreProjector"="True" }
  Pass
  {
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
   struct A { float4 vertex:POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; };
   struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; UNITY_FOG_COORDS(1) };
   V Vert(A v)
   {
    V o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color;
    UNITY_TRANSFER_FOG(o,o.pos); return o;
   }
   half4 Frag(V i):SV_Target
   {
    float2 p=i.uv*2-1; float r=dot(p,p); clip(1-r);
    half rim=pow(saturate(r),3);
    half glint=exp(-dot(p-float2(-.32,.38),p-float2(-.32,.38))*36);
    half3 light=max(ShadeSH9(half4(0,1,0,1)),half3(.09,.10,.11))+_LightColor0.rgb*.22;
    half3 col=light*(.65+rim*.5)+glint*2.5;
    UNITY_APPLY_FOG(i.fogCoord,col);
    half edge=1-smoothstep(.78,1,r);
    return half4(col,(.10+rim*.52+glint*.4)*edge*i.color.a);
   }
   ENDCG
  }
 }
 FallBack Off
}
