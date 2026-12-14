Shader "CRBoom/CedarRiverWater"
{
    Properties
    {
        _DeepColor ("Deep River Color", Color) = (0.11, 0.19, 0.19, 1)
        _ShallowColor ("Shallow River Color", Color) = (0.18, 0.27, 0.24, 1)
        _FresnelPower ("Fresnel Power", Range(1, 6)) = 3.2
        _Glossiness ("Smoothness", Range(0, 1)) = 0.88
        _FlowSpeed ("Flow Speed", Range(0, 3)) = 0.55
        _RippleScale ("Ripple Scale", Range(0.05, 1.5)) = 0.18
        _RippleStrength ("Ripple Strength", Range(0, 0.2)) = 0.028
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        fixed4 _DeepColor;
        fixed4 _ShallowColor;
        half _FresnelPower;
        half _Glossiness;
        float _FlowSpeed;
        float _RippleScale;
        float _RippleStrength;

        struct Input
        {
            float3 worldPos;
            float3 viewDir;
        };

        // Smooth 2D value noise (zero regular grid/stripe artifacts from any camera height)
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
            f = f * f * (3.0 - 2.0 * f);
            float a = hash21(i);
            float b = hash21(i + float2(1.0, 0.0));
            float c = hash21(i + float2(0.0, 1.0));
            float d = hash21(i + float2(1.0, 1.0));
            return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
        }

        float waveHeight(float2 p, float t)
        {
            // Cedar River flows predominantly SE (+X, -Z) through Cedar Rapids
            float2 flow1 = float2(-0.58, 0.81) * (t * _FlowSpeed);
            float2 flow2 = float2(-0.34, 0.94) * (t * _FlowSpeed * 0.78);
            float2 flow3 = float2(-0.76, 0.65) * (t * _FlowSpeed * 1.15);

            // Non-orthogonal rotated octaves eliminate any directional banding from high views
            float2 p1 = p * _RippleScale + flow1;
            float2 p2 = float2(p.x * 0.82 - p.y * 0.57, p.x * 0.57 + p.y * 0.82) * (_RippleScale * 2.15) + flow2;
            float2 p3 = float2(p.x * 0.35 + p.y * 0.94, -p.x * 0.94 + p.y * 0.35) * (_RippleScale * 4.70) + flow3;

            float n = vnoise(p1) * 0.52 + vnoise(p2) * 0.31 + vnoise(p3) * 0.17;
            return (n - 0.5) * _RippleStrength;
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float t = _Time.y;
            float2 wp = IN.worldPos.xz;
            float eps = 0.65;

            float hC = waveHeight(wp, t);
            float hX = waveHeight(wp + float2(eps, 0), t);
            float hZ = waveHeight(wp + float2(0, eps), t);

            float3 nrm = normalize(float3(hC - hX, eps, hC - hZ));
            o.Normal = normalize(float3(nrm.x, nrm.z, max(0.55, nrm.y)));

            // Organic river current color variation (Murky Iowa river depth & subtle eddies)
            float eddy = vnoise(wp * 0.025 + float2(-0.58, 0.81) * (t * 0.06));
            fixed3 baseCol = lerp(_DeepColor.rgb, _ShallowColor.rgb, eddy * 0.72);

            // Sky/horizon Fresnel reflection driven by current atmosphere sky & fog colors
            float ndotv = saturate(dot(normalize(IN.viewDir), o.Normal));
            float fresnel = pow(1.0 - ndotv, _FresnelPower);
            fixed3 skyReflect = lerp(unity_FogColor.rgb, UNITY_LIGHTMODEL_AMBIENT.rgb * 1.25 + unity_FogColor.rgb * 0.50, 0.55);

            o.Albedo = lerp(baseCol, skyReflect, fresnel * 0.58);
            o.Metallic = 0.05;
            o.Smoothness = lerp(_Glossiness * 0.78, _Glossiness, fresnel);
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Standard"
}
