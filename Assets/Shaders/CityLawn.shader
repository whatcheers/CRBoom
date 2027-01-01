// The city's lawns, yards and scrub. The grass itself is in Lawn.cginc.
Shader "CRBoom/City lawn"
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
        #pragma target 4.0
        #include "Assets/Resources/Dirt/Lawn.cginc"
        sampler2D _LawnBump; fixed4 _Color; half _Tired, _Glossiness;
        struct Input { float3 worldPos; };
        // The bumps lie along the map, whatever way the mesh is unwrapped
        void vert(inout appdata_full v) { float3 n = UnityObjectToWorldNormal(v.normal); v.tangent = float4(normalize(mul((float3x3)unity_WorldToObject, cross(n, float3(0, 0, 1)) + float3(1e-4, 0, 0))), -1); }
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float3 mix; o.Albedo = Lawn(i.worldPos.xz, _Tired, mix) * _Color.rgb;
            half3 n = UnpackNormal(tex2D(_LawnBump, i.worldPos.xz / 1.9)); n.xy *= .6; o.Normal = normalize(n); o.Smoothness = _Glossiness;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
