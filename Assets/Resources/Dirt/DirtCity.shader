// The city's own lawns while there is digging: the same as CityLawn.shader, but not drawn in squares that have soil.
Shader "Dirt/City lawn"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1) _MainTex ("Grass for debris", 2D) = "white" {}
        _LawnDry ("Dry turf", 2D) = "white" {} _LawnLush ("Green turf", 2D) = "white" {} _LawnWorn ("Worn ground", 2D) = "white" {}
        [Normal] _LawnBump ("Turf bumps", 2D) = "bump" {} _Tired ("Neglected", Range(0,1)) = .3
        _Glossiness ("Smoothness", Range(0,1)) = .05 _Metallic ("Metallic", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard vertex:vert addshadow fullforwardshadows
        #pragma target 5.0
        #include "Lawn.cginc"
        sampler2D _LawnBump; fixed4 _Color; half _Tired, _Glossiness; float _Cell; float3 _Origin;
        struct Input { float3 worldPos; };
        void vert(inout appdata_full v) { float3 n = UnityObjectToWorldNormal(v.normal); v.tangent = float4(normalize(mul((float3x3)unity_WorldToObject, cross(n, float3(0, 0, 1)) + float3(1e-4, 0, 0))), -1); }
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
            float3 mix; o.Albedo = Lawn(i.worldPos.xz, _Tired, mix) * _Color.rgb;
            half3 n = UnpackNormal(tex2D(_LawnBump, i.worldPos.xz / 1.9)); n.xy *= .6; o.Normal = normalize(n); o.Smoothness = _Glossiness;
        }
        ENDCG
    }
}
