Shader "CRBoom/CityLifeFoliage"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Leaf Atlas (RGBA)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0.1, 0.9)) = 0.42
        _WindStrength ("Wind Sway", Range(0, 0.4)) = 0.08
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert alphatest:_Cutoff vertex:vert addshadow
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        float _WindStrength;

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
        UNITY_INSTANCING_BUFFER_END(Props)

        struct Input
        {
            float2 uv_MainTex;
            float4 color : COLOR;
        };

        void vert(inout appdata_full v)
        {
            // Gentle real-life Iowa breeze swaying upper foliage tips
            float3 wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float flex = saturate((v.vertex.y - 2.0) * 0.16);
            float phase = _Time.y * 1.65 + wpos.x * 0.27 + wpos.z * 0.21;
            float gust = sin(phase) + 0.35 * sin(phase * 2.3 + wpos.y);
            v.vertex.x += gust * _WindStrength * flex;
            v.vertex.z += cos(phase * 0.85) * _WindStrength * 0.65 * flex;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            fixed3 col = tex.rgb * IN.color.rgb * tint.rgb;
            o.Albedo = col;
            // Subtle foliage translucency so shaded underside stays rich green instead of muddy black
            o.Emission = col * UNITY_LIGHTMODEL_AMBIENT.rgb * 0.22;
            o.Alpha = tex.a;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/VertexLit"
}
