// Parking lots and driveways: one surface, condition and direction for each outline of the county's map. Unpaved ones are gravel.
Shader "CRBoom/City lot"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1) _MainTex ("Asphalt", 2D) = "grey" {} [Normal] _BumpMap ("Asphalt bumps", 2D) = "bump" {}
        _Concrete ("Concrete", 2D) = "grey" {} [Normal] _ConcreteBump ("Concrete bumps", 2D) = "bump" {}
        _Broken ("Broken road, alpha: depth", 2D) = "grey" {} [Normal] _BrokenBump ("Broken road bumps", 2D) = "bump" {}
        _Marks ("Patch, patch level, tar, fine cracks", 2D) = "black" {} [Normal] _MarksBump ("Marks bumps", 2D) = "bump" {}
        _Streets ("Street condition", 2D) = "grey" {} _Ways ("Street heading", 2D) = "grey" {}
        _Lots ("Lot condition", 2D) = "grey" {} _LotWays ("Lot direction", 2D) = "black" {} _Gravel ("Gravel", 2D) = "grey" {} [Normal] _GravelBump ("Gravel bumps", 2D) = "bump" {}
        _Map ("Map corner and size", Vector) = (0,0,1,1) _HeadCos ("Headings, cosine", Vector) = (1,1,1,1) _HeadSin ("Headings, sine", Vector) = (0,0,0,0)
        _Glossiness ("Smoothness", Range(0,1)) = .12 _Metallic ("Metallic", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard vertex:vert addshadow fullforwardshadows
        #pragma target 4.0
        #include "CityPaving.cginc"
        UNITY_DECLARE_TEX2D_NOSAMPLER(_Lots); UNITY_DECLARE_TEX2D_NOSAMPLER(_Gravel); UNITY_DECLARE_TEX2D_NOSAMPLER(_GravelBump); UNITY_DECLARE_TEX2D_NOSAMPLER(_LotWays); float4 _LotWays_TexelSize;
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 p = i.worldPos.xz, m = (p - _Map.xy) / _Map.zw; float4 lot = ONMAP(_Lots); if (any(m < 0) || any(m > 1)) lot = float4(.4, 0, 0, 0);
        #ifdef SHADER_TARGET_SURFACE_ANALYSIS
            float way = ONMAP(_LotWays).r;
        #else
            float way = _LotWays.Load(int3(min(saturate(m) * _LotWays_TexelSize.zw, _LotWays_TexelSize.zw - 1), 0)).r;                       // never between two directions
        #endif
            float2 cs; sincos(round(way * 255) / 128 * UNITY_PI, cs.y, cs.x);
            float gravel = smoothstep(.86, .95, lot.r), wear = min(lot.r, .84);
            Pave(p, cs, float4(wear * .9, lot.g, wear * .5, wear), o);
            float2 dx = ddx(p), dy = ddy(p); float wide = noise(p / 11), small = noise(p / 1.9 + 30);
            // Fresh sealer is black; oil drips where cars stand
            o.Albedo *= lerp(.5, 1, saturate(smoothstep(.1, .3, wear) + lot.g)) * (1 - .4 * smoothstep(.74, .9, noise(p / .8 + 7) * .7 + small * .3) * (1 - gravel));
            float3 stones = LAY(_Gravel, p, 2.6).rgb * float3(.86, .82, .74) * (.7 + .35 * wide + .2 * small); half3 bump = UnpackNormal(LAY(_GravelBump, p, 2.6));
            o.Albedo = lerp(o.Albedo, stones, gravel); o.Normal = normalize(lerp(o.Normal, bump, gravel)); o.Smoothness *= 1 - gravel; o.Occlusion = lerp(o.Occlusion, 1, gravel);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
