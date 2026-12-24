// A piece of a building burning away to nothing: eaten through from random spots, glowing at the edges.
Shader "CRBoom/Disintegrate"
{
    Properties
    {
        _Atlas ("Atlas", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Born ("Born", Float) = 0
        _Span ("Seconds", Float) = .6
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Atlas;
            half4 _Tint;
            float _Born, _Span;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; half light : TEXCOORD2; };
            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.light = .3 + .4 * saturate(dot(UnityObjectToWorldNormal(v.normal), half3(.3, .85, .4)));
                return o;
            }
            float hash(float3 p) { p = frac(p * .3183099 + .1); p *= 17; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float noise(float3 x)
            {
                float3 p = floor(x), f = frac(x);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(hash(p), hash(p + float3(1,0,0)), f.x), lerp(hash(p + float3(0,1,0)), hash(p + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(p + float3(0,0,1)), hash(p + float3(1,0,1)), f.x), lerp(hash(p + float3(0,1,1)), hash(p + float3(1,1,1)), f.x), f.y), f.z);
            }
            half4 frag(Varyings i) : SV_Target
            {
                float gone = saturate((_Time.y - _Born) / _Span);
                float n = noise(i.world * 1.3) * .65 + noise(i.world * 5) * .35;
                float left = n - gone * 1.1 + .05;
                clip(left);
                half3 base = tex2D(_Atlas, i.uv).rgb * _Tint.rgb * i.light * (1 - gone);
                half edge = saturate(1 - left / .18);
                half3 fire = lerp(half3(1.6, .16, .02), half3(3, 2.2, 1.2), edge * edge) * (edge + gone * .5);
                return half4(base + fire, 1);
            }
            ENDCG
        }
    }
}
