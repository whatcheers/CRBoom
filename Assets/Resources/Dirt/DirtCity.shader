// The city's own lawns while there is digging: matches Unity's Standard PBR maps, but not drawn in squares that have soil.
Shader "Dirt/City lawn"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = .5
        _Metallic ("Metallic", Range(0,1)) = 0
        _MetallicGlossMap ("Metallic", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Scale", Float) = 1.0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Strength", Range(0,1)) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard addshadow fullforwardshadows
        #pragma target 5.0
        #pragma multi_compile _ _NORMALMAP
        #pragma multi_compile _ _METALLICGLOSSMAP
        sampler2D _MainTex, _MetallicGlossMap, _BumpMap, _OcclusionMap; fixed4 _Color; half _Glossiness, _Metallic, _BumpScale, _OcclusionStrength; float _Cell; float3 _Origin;
        struct Input { float2 uv_MainTex; float3 worldPos; };
    #if defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)
        #include "DirtPages.cginc"
    #endif
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            clip(i.worldPos.y + 1e5);                                  // always true: without it Unity does not see that the position is needed, and leaves it empty
        #if defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)
            // Its surface begins and ends in the middle of a column
            // On a slope the two do not meet exactly, so at the outer edge the lawn runs on a little under it
            float2 at = ((i.worldPos.xz - _Origin.xz) / _Cell - .5) / 128; float lap = clamp(distance(i.worldPos, _WorldSpaceCameraPos) * .003, .06, .5) / (_Cell * 128); int2 low = (int2)floor(at - lap), high = (int2)floor(at + lap);
            if (PageAt((int2)floor(at)) != 0 && PageAt(low) != 0 && PageAt(high) != 0 && PageAt(int2(low.x, high.y)) != 0 && PageAt(int2(high.x, low.y)) != 0) discard;
        #endif
            fixed4 c = tex2D(_MainTex, i.uv_MainTex) * _Color; o.Albedo = c.rgb;
        #ifdef _METALLICGLOSSMAP
            fixed4 ms = tex2D(_MetallicGlossMap, i.uv_MainTex); o.Metallic = ms.r; o.Smoothness = ms.a * _Glossiness;
        #else
            o.Metallic = _Metallic; o.Smoothness = _Glossiness;
        #endif
        #ifdef _NORMALMAP
            half3 n = UnpackNormal(tex2D(_BumpMap, i.uv_MainTex)); n.xy *= _BumpScale; o.Normal = normalize(n);
        #endif
            o.Occlusion = lerp(1.0, tex2D(_OcclusionMap, i.uv_MainTex).g, _OcclusionStrength);
        }
        ENDCG
    }
}
