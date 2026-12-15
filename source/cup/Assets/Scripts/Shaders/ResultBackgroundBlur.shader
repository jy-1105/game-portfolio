// 水平・垂直を分けてぼかす。双線形補間を利用し、9点分の重みを5回の読み取りで求める。
Shader "Hidden/CupGame/ResultBackgroundBlur"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
    }
    SubShader
    {
        ZTest Always Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float2 _Direction;
            float _Spread;

            fixed4 frag(v2f_img i) : SV_Target
            {
                float2 sampleOffset = _MainTex_TexelSize.xy * _Direction * _Spread;
                fixed4 blurred = tex2D(_MainTex, i.uv) * 0.2270270;
                blurred += tex2D(_MainTex, i.uv + sampleOffset * 1.3846154) * 0.3162162;
                blurred += tex2D(_MainTex, i.uv - sampleOffset * 1.3846154) * 0.3162162;
                blurred += tex2D(_MainTex, i.uv + sampleOffset * 3.2307692) * 0.0702703;
                blurred += tex2D(_MainTex, i.uv - sampleOffset * 3.2307692) * 0.0702703;
                blurred.a = 1;
                return blurred;
            }
            ENDCG
        }
    }
}
