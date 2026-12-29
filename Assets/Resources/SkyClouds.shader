Shader "Custom/SkyClouds"
{
    Properties
    {
        _SunDir ("Sun Dir", Vector) = (0.5, 0.7, 0.5, 0)
        _CloudLitColor ("Lit Color", Color) = (1, 0.99, 0.97, 1)
        _CloudShadowColor ("Shadow Color", Color) = (0.66, 0.74, 0.84, 1)
        _SunTint ("Sun Rim Tint", Color) = (1, 0.95, 0.85, 1)
        _HorizonColor ("Horizon Blend", Color) = (0.80, 0.86, 0.91, 1)
        _Coverage ("Coverage", Range(0, 1)) = 0.48
        _Opacity ("Opacity", Range(0, 1)) = 0.88
        _Speed ("Wind Speed", Float) = 0.008
    }
    SubShader
    {
        Tags { "Queue"="Transparent-200" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _SunDir;
            fixed4 _CloudLitColor;
            fixed4 _CloudShadowColor;
            fixed4 _SunTint;
            fixed4 _HorizonColor;
            float _Coverage;
            float _Opacity;
            float _Speed;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                #if defined(UNITY_REVERSED_Z)
                    o.pos.z = 0.0;
                #else
                    o.pos.z = o.pos.w;
                #endif
                o.dir = normalize(v.vertex.xyz);
                return o;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float fbm5(float2 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                for (int i = 0; i < 5; i++)
                {
                    sum += amp * vnoise(p);
                    p = mul(rot, p) * 2.03 + float2(17.1, 31.7);
                    amp *= 0.5;
                }
                return sum;
            }

            float sampleCumulus(float2 uv, float2 drift)
            {
                float2 p = uv * 0.85 + drift;
                float warp = vnoise(p * 0.65 + float2(4.2, 1.9));
                float n = fbm5(p + (warp - 0.5) * 0.55);
                float edge = lerp(0.66, 0.36, _Coverage);
                return smoothstep(edge, edge + 0.17, n);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                if (dir.y <= 0.005) return fixed4(0, 0, 0, 0);

                float horizonFade = smoothstep(0.015, 0.22, dir.y);
                float2 uv = dir.xz / (dir.y + 0.14);
                float2 drift = _Time.y * _Speed * float2(1.0, 0.35);

                // Main cumulus deck
                float density = sampleCumulus(uv, drift);

                // Subtle high-altitude wispy cirrus streaks
                float2 cUv = uv * 1.45 * float2(0.45, 1.6) + _Time.y * _Speed * float2(1.6, 0.2);
                float cirrus = smoothstep(0.56, 0.90, fbm5(cUv)) * 0.22;

                float alpha = saturate(density + cirrus * (1.0 - density * 0.7)) * horizonFade * _Opacity;
                if (alpha <= 0.002) return fixed4(0, 0, 0, 0);

                // Self-shadowing light approximation toward sun
                float3 sunDir = normalize(_SunDir.xyz);
                float densityLit = sampleCumulus(uv + sunDir.xz * 0.13, drift);
                float lightTerm = saturate(0.45 + (density - densityLit) * 2.1 + dir.y * 0.28);

                // Mie forward-scattering silver lining near sun
                float sunDot = saturate(dot(dir, sunDir));
                float silver = pow(sunDot, 8.0) * 0.35 * (1.0 - density * 0.45);

                float3 col = lerp(_CloudShadowColor.rgb, _CloudLitColor.rgb, lightTerm);
                col += _SunTint.rgb * silver;

                // Blend gently toward horizon haze at low elevation angles
                float hazeMix = 1.0 - smoothstep(0.03, 0.30, dir.y);
                col = lerp(col, _HorizonColor.rgb, hazeMix * 0.55);

                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
    FallBack Off
}
