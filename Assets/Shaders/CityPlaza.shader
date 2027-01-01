// Plazas in brick, and the ballfields, tracks and courts that are plazas in the model: flat colours measured in the city's aerial, with a grain of their own.
Shader "CRBoom/City plaza"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1) _MainTex ("Brick", 2D) = "white" {} [Normal] _BumpMap ("Brick bumps", 2D) = "bump" {}
        _MetallicGlossMap ("Brick, alpha: smoothness", 2D) = "black" {} _OcclusionMap ("Brick occlusion", 2D) = "white" {}
        _Index ("Which fields", 2D) = "black" {} _Ground ("Fields, alpha: half hard, one turf", 2D) = "black" {} _Grit ("Grit", 2D) = "grey" {}
        _LawnDry ("Dry turf", 2D) = "white" {} _LawnLush ("Green turf", 2D) = "white" {} _LawnWorn ("Worn ground", 2D) = "white" {} [Normal] _LawnBump ("Turf bumps", 2D) = "bump" {}
        _Map ("Map corner and size", Vector) = (0,0,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard addshadow fullforwardshadows
        #pragma target 4.0
        #include "Assets/Resources/Dirt/Lawn.cginc"
        #include "SportFields.cginc"
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap, _OcclusionMap, _Ground, _Grit, _LawnBump, _Index; float4 _Index_TexelSize, _Map; fixed4 _Color;
        struct Input { float3 worldPos; float2 uv_MainTex; };
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 p = i.worldPos.xz, m = (p - _Map.xy) / _Map.zw, dx = ddx(p), dy = ddy(p);
            float4 brick = tex2D(_MainTex, i.uv_MainTex); half3 bump = UnpackNormal(tex2D(_BumpMap, i.uv_MainTex)); bump.xy *= .8;
            float shine = tex2D(_MetallicGlossMap, i.uv_MainTex).a, dark = lerp(1, tex2D(_OcclusionMap, i.uv_MainTex).g, .7);
            // The middle of a pixel: never a number between two fields
            float2 cell = (floor(m * _Index_TexelSize.zw) + .5) * _Index_TexelSize.xy;
            int field = any(m < 0) || any(m > 1) ? 0 : (int)round(tex2Dlod(_Index, float4(cell, 0, 0)).r * 255);
            float4 at = SportAt[field]; float reach = max(1, max(length(dx), length(dy)) / 2);          // not past the margin round each field
            float2 uv = ((p - at.xy) / .25 + at.zw) / SportSize, k = 4 / SportSize / reach;
            float4 g = tex2Dgrad(_Ground, uv, dx * k, dy * k); float sport = field > 0 ? smoothstep(.1, .4, g.a) : 0, turf = smoothstep(.6, .9, g.a);
            float3 mix; float3 grass = Lawn(p, .1, mix) / float3(.1006, .1367, .0276); grass = lerp(dot(grass, 1 / 3.0), grass, .6);        // its light and shade only; the colour is the field's
            float mid = LawnNoise(p / 6.3 + 5), small = LawnNoise(p / .7 + 9); float3 grit = tex2D(_Grit, p / 3.1).rgb; float coarse = dot(grit, 1 / 3.0) / max(dot(tex2Dlod(_Grit, float4(.5, .5, 0, 9)).rgb, 1 / 3.0), .01);
            float3 hard = lerp(.8, 1.1, mid) * lerp(.94, 1.04, small) * lerp(1, clamp(coarse, .5, 1.6), .45);
            half3 blades = UnpackNormal(tex2D(_LawnBump, p / 1.9)); blades.xy *= .6 * turf;
            o.Albedo = lerp(brick.rgb, g.rgb * lerp(hard, grass, turf), sport) * _Color.rgb; o.Normal = normalize(lerp(bump, blades, sport));
            o.Smoothness = lerp(shine, lerp(.12, .05, turf), sport); o.Occlusion = lerp(dark, 1, sport); o.Metallic = 0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
