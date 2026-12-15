Shader "CupCaper/BuiltIn Skin"
{
 Properties
 {
  _BaseColor("Skin tint", Color) = (.73,.49,.36,1)
  _Smoothness("Smoothness", Range(0,1)) = .53
  _Pores("Micro surface", Range(0,1)) = .22
  _Fabric("Fabric weave", Range(0,1)) = 0
 }
 SubShader
 {
  Tags { "RenderType"="Opaque" "Queue"="Geometry" }
  LOD 300
  CGPROGRAM
  #pragma target 3.0
  #pragma surface Surf Standard fullforwardshadows vertex:Vert addshadow
  #include "UnityCG.cginc"
  fixed4 _BaseColor;
  half _Smoothness, _Pores, _Fabric;
  struct Input { float3 modelPosition; };
  void Vert(inout appdata_full v, out Input o)
  {
   UNITY_INITIALIZE_OUTPUT(Input,o);
   o.modelPosition=v.vertex.xyz;
   // Original mesh data carries normals but no UV tangents. Supply an orthogonal
   // basis for the procedural tangent-space micro normal used by Standard.
   float3 n=normalize(v.normal);
   float3 axis=abs(n.y)<.95 ? float3(0,1,0) : float3(1,0,0);
   v.tangent=float4(normalize(cross(axis,n)),1);
  }
  void Surf(Input i, inout SurfaceOutputStandard o)
  {
   float3 p=i.modelPosition;
   half mottle=sin(p.x*241+p.y*59)*sin(p.z*171+p.x*97);
   // Fade detail that is smaller than a screen pixel to avoid crawling speckles.
   float footprint=max(length(ddx(p)),length(ddy(p)));
   half micro=saturate(1-footprint*2200);
   half weave=sin(p.y*5200)*sin(p.x*5700)*micro;
   o.Albedo=_BaseColor.rgb*(1+mottle*.027+weave*_Fabric*.055);
   o.Metallic=0; o.Smoothness=saturate(_Smoothness+weave*_Fabric*.07);
   float2 detail=float2(sin(p.y*6200+p.z*3571),sin(p.z*7123+p.x*5621));
   o.Normal=normalize(float3(detail*(_Pores*.09*micro),1));
   o.Occlusion=1; o.Alpha=1;
  }
  ENDCG
 }
 FallBack "Standard"
}
