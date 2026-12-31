// The ground as one surface, from the heights that the solver keeps. Lawn uses the city's own grass picture, laid the same way.
Shader "Dirt/Ground"
{
    Properties { _MainTex ("Grass", 2D) = "white" {} _Tex2 ("Ground", 2D) = "white" {} _Tex3 ("Scrub", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf StandardSpecular vertex:vert addshadow fullforwardshadows
        #pragma target 5.0
        #include "UnityCG.cginc"
        struct data { float4 vertex : POSITION; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; uint id : SV_VertexID; };
        struct Input { float4 look; float3 more; float3 worldPos; float3 up; float4 rubble; };      // look: lawn, bare, hard, topsoil; more: loose, second and third kind of lawn; rubble: rgb linear, a=flag
        sampler2D _MainTex, _Tex2, _Tex3; float4 _MapU, _MapV, _MapU2, _MapV2, _MapU3, _MapV3; fixed4 _Tint, _Tint2, _Tint3;
        float _Cell; float3 _Origin; float4 _Square;       // first column, height of the mesh
    #if defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)
        #include "DirtPages.cginc"
        StructuredBuffer<float> _Tops; StructuredBuffer<uint> _Cover;
        // Past the edge of the soil the ground goes on as it was
        float Top(int2 c)
        {
            uint a = At(c); if (a >= PAGE) return _Tops[a];
            int2 low = (int2)_Square.xy, k = clamp(c, low, low + 127); float t = _Tops[At(k)]; return t + clamp(t - _Tops[At(clamp(2 * k - c, low, low + 127))], -.5, .5);
        }
    #endif
        void vert(inout data v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
        #if defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)
            int2 low = (int2)_Square.xy, c = low + (int2)(v.texcoord.xy + .5); uint at = At(c); if (at < PAGE) at = At(clamp(c, low, low + 127));
            uint cover = _Cover[at], kind = (cover >> 24) & 3; float h = Top(c), deep = ((cover >> 8) & 255) / 4.0; bool bare = (cover & 200) == 72;
            if ((cover & 5) == 5) h -= min(deep, .12);                 // the clods stick out of it
            else if (deep < 1) h -= deep * (1 - deep);                 // thin dirt is crumbs, not a skin
            if (bare) h -= .15;
            v.vertex.xyz = float3((v.texcoord.x + .5) * _Cell, _Origin.y + h * _Cell - _Square.z, (v.texcoord.y + .5) * _Cell);
            v.normal = normalize(float3(Top(c - int2(1, 0)) - Top(c + int2(1, 0)), 2, Top(c - int2(0, 1)) - Top(c + int2(0, 1)))); o.up = v.normal;
            o.look = float4((cover & 2) != 0, bare, (cover & 192) == 64, (cover & 144) != 0); o.more = float3(min(deep, 4), kind == 1, kind == 2);
            bool isRubble = (cover & 32u) != 0u;
            float3 rcol = float3((cover >> 16) & 15u, (cover >> 20) & 15u, (cover >> 26) & 15u) / 15.0;
            o.rubble = float4(rcol * rcol, isRubble ? 1.0 : 0.0);
        #endif
        }
        float hash(float2 p) { float3 q = frac(p.xyx * .1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
        float noise(float2 p) { float2 c = floor(p), f = p - c; f = f * f * (3 - 2 * f); return lerp(lerp(hash(c), hash(c + float2(1, 0)), f.x), lerp(hash(c + float2(0, 1)), hash(c + 1), f.x), f.y); }
        float lumps(float2 p) { return noise(p * 7) * .4 + noise(p * 19 + 5) * .35 + noise(p * 47 + 9) * .25; }
        // Crumbs of random size pressed together: height, and slope in x and z
        float3 crumbs(float2 p, float seed)
        {
            float2 c = floor(p); float3 best = 0;
            for (int z = -1; z <= 1; z++) for (int x = -1; x <= 1; x++)
            {
                float2 o = c + float2(x, z), at = o + float2(hash(o + seed), hash(o + seed + 31)); float u = hash(o + seed + 77), r = .28 + .75 * u * u; float2 d = p - at; float h = r * r - dot(d, d);
                if (h > 0) { h = sqrt(h); if (h > best.x) best = float3(h, -d / max(h, .12)); }
            }
            return best;
        }
        void surf(Input i, inout SurfaceOutputStandardSpecular o)
        {
            clip(.999 - i.look.y);                                     // bare road and kerb are the city's own
            // Steep sides take the pattern from the side, or it would be drawn out into streaks
            float2 p = i.worldPos.xz; float mixed = (noise(i.worldPos.xz * 5 + i.worldPos.y * 7) - .5) * .16;
            if (i.up.y + mixed < .72) p = abs(i.up.x) + mixed > abs(i.up.z) ? i.worldPos.zy + 31.7 : i.worldPos.xy + 17.3;
            float n = lumps(p), broad = noise(p * 1.3), looseHere = i.more.x;
            float cover = saturate((looseHere * .95 - n * .75 - broad * .25) * 4 + .1);        // how much of the spot the loose dirt hides
            if (i.look.z > .5) clip(cover - .5);
            float far = distance(i.worldPos, _WorldSpaceCameraPos); float3 coarse = crumbs(p * 9, 3) * saturate(1.5 - far / 30), fine = crumbs(p * 27, 11) * saturate(1.4 - far / 13);
            float lit = clamp(dot(coarse.yz * .55 + fine.yz * .4, _WorldSpaceLightPos0.xz), -.75, .9), pits = saturate(.55 + .5 * coarse.x + .35 * fine.x + saturate(far / 30) * .35);
            float3 firm = lerp(float3(.14, .087, .05), float3(.045, .031, .021), smoothstep(.3, .7, i.look.w + (n - .5) * .5));
            float3 loose = lerp(float3(.095, .06, .036), float3(.165, .104, .06), broad * .6 + n * .4);
            float3 at = float3(i.worldPos.xz, 1), grass = tex2D(_MainTex, float2(dot(_MapU.xyz, at), dot(_MapV.xyz, at))).rgb * _Tint.rgb;
            float3 second = tex2D(_Tex2, float2(dot(_MapU2.xyz, at), dot(_MapV2.xyz, at))).rgb * _Tint2.rgb, third = tex2D(_Tex3, float2(dot(_MapU3.xyz, at), dot(_MapV3.xyz, at))).rgb * _Tint3.rgb;
            grass = lerp(lerp(grass, second, step(.5, i.more.y)), third, step(.5, i.more.z));
            float3 dirt = lerp(firm, loose, cover) * (.62 + .5 * n) * pits * (1 + .75 * lit);
            float3 mortar = float3(.24, .23, .22);
            float3 rubbleBase = lerp(i.rubble.rgb, mortar, smoothstep(.45, .8, n) * .45);
            float3 rubbleMat = rubbleBase * (.65 + .55 * n) * pits * (1 + .85 * lit);
            float3 pile = lerp(dirt, rubbleMat, saturate(i.rubble.a * 1.5) * cover);
            float lawn = smoothstep(.35, .65, i.look.x + (n - .5) * .7) * (1 - cover);
            o.Albedo = lerp(pile, grass * (1 - .35 * saturate(looseHere * 1.5) * (1 - n)), lawn); o.Smoothness = .04 * lawn; o.Specular = .04 * lawn;       // dirt does not shine
        }
        ENDCG
    }
}
