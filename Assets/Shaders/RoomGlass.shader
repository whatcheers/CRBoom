// Clear window glass. Drawn right after the solid world and written to depth, so dust in front of a building stays in front of it.
Shader "CRBoom/Room Glass"
{
    Properties { _Tint ("Tint (A = how much it darkens)", Color) = (.05,.08,.08,.22) }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="AlphaTest+10" }
        ZWrite On
        CGPROGRAM
        #pragma surface surf StandardSpecular alpha:premul
        #pragma target 4.0
        fixed4 _Tint;
        struct Input { float3 worldPos; };
        void surf (Input IN, inout SurfaceOutputStandardSpecular o)
        {
            o.Albedo = _Tint.rgb; o.Specular = .09; o.Smoothness = .96; o.Alpha = _Tint.a;
        }
        ENDCG
    }
}
