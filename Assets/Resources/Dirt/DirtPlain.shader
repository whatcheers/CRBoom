Shader "Dirt/Plain"
{
    Properties { _Color("Colour", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert addshadow
        struct Input { float3 worldPos; }; fixed4 _Color;
        void surf(Input i, inout SurfaceOutput o) { o.Albedo = _Color.rgb; }
        ENDCG
    }
}
