// Lit, coloured per vertex (alpha = smoothness). One material for the whole tower, so a merged floor is one draw call.
Shader "Alliant/VertexColor"
{
    Properties { _Color ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0
        struct Input { float4 color : COLOR; };
        fixed4 _Color;
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            o.Albedo = IN.color.rgb * _Color.rgb;
            o.Smoothness = IN.color.a * _Color.a;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
