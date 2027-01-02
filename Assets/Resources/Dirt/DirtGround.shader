// The ground as one surface, from the heights that the solver keeps. Lawn is the city's own grass, from Lawn.cginc.
Shader "Dirt/Ground"
{
    Properties { _LawnDry ("Dry turf", 2D) = "white" {} _LawnLush ("Green turf", 2D) = "white" {} _LawnWorn ("Worn ground", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf StandardSpecular vertex:vert addshadow fullforwardshadows
        #pragma target 5.0
        #pragma multi_compile_local __ DIG_PREVIEW
        #ifdef DIG_PREVIEW
        sampler2D _Earth, _Imprints;
        float4 _StampArea;
        #endif
        #include "UnityCG.cginc"
        #include "Lawn.cginc"
        struct data { float4 vertex : POSITION; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; uint id : SV_VertexID; };
        struct Input { float4 look; float4 more; float3 worldPos; float4 up; float4 rubble; };      // look: lawn, bare, hard, topsoil; more: loose, second and third kind of lawn; rubble: rgb linear, a=flag; up: w how much it moves
        fixed4 _Tint, _Tint2, _Tint3; float4 _Tireds;
        float _Cell; float3 _Origin; float4 _Square;       // first column, height of the mesh
    #if defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)
        #include "DirtPages.cginc"
        float4 _GrainBase;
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
            float stir = (cover & 5) == 5 ? StirAt(c, _GrainBase) : 0;
            if ((cover & 5) == 5) h -= min(deep, lerp(.12, .45, stir));                 // the clods stick out of it
            else if (deep < 1) h -= deep * (1 - deep);                 // thin dirt is crumbs, not a skin
            if (bare) h -= .15;
            v.vertex.xyz = float3((v.texcoord.x + .5) * _Cell, _Origin.y + h * _Cell - _Square.z, (v.texcoord.y + .5) * _Cell);
            v.normal = normalize(float3(Top(c - int2(1, 0)) - Top(c + int2(1, 0)), 2, Top(c - int2(0, 1)) - Top(c + int2(0, 1)))); o.up = float4(v.normal, stir);
            o.look = float4((cover & 2) != 0, bare, (cover & 192) == 64, (cover & 144) != 0); o.more = float4(min(deep, 4), kind == 1, kind == 2, (cover & 0x40000000u) != 0);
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
            float still = 1 - i.up.w, n = lerp(.5, lumps(p), .2 + .8 * still), broad = noise(p * 1.3), looseHere = i.more.x;
            float cover = saturate((looseHere * .95 - n * .75 - broad * .25) * 4 + .1);        // how much of the spot the loose dirt hides
            if (i.look.z > .5) clip(cover - .5);
            float far = distance(i.worldPos, _WorldSpaceCameraPos); float3 coarse = crumbs(p * 9, 3) * saturate(1.5 - far / 30) * still, fine = crumbs(p * 27, 11) * saturate(1.4 - far / 13) * still;
            float lit = clamp(dot(coarse.yz * .55 + fine.yz * .4, _WorldSpaceLightPos0.xz), -.75, .9), pits = saturate(.55 + .5 * coarse.x + .35 * fine.x + saturate(far / 30) * .35);
            float3 firm = lerp(float3(.225, .094, .041), float3(.046, .029, .019), smoothstep(.3, .7, i.look.w + (n - .5) * .5));
            float3 loose = lerp(float3(.095, .06, .036), float3(.165, .104, .06), broad * .6 + n * .4);
            float isBase = step(.5, i.more.y), isScrub = step(.5, i.more.z); float3 shares;
            float3 grass = Lawn(i.worldPos.xz, lerp(lerp(_Tireds.x, _Tireds.y, isBase), _Tireds.z, isScrub), shares) * lerp(lerp(_Tint.rgb, _Tint2.rgb, isBase), _Tint3.rgb, isScrub);
            float3 dirt = lerp(firm, loose, cover) * (.62 + .5 * n) * pits * (1 + .75 * lit);
        #ifdef DIG_PREVIEW
            // Follow the solver's remaining sod and loose depth, even on vertical cuts.
            float top = smoothstep(.24,.74,i.look.w + (n-.5)*.6);
            float3 bank = lerp(float3(.217,.083,.035),float3(.052,.032,.021),top);
            float3 broken = lerp(float3(.097,.053,.03),float3(.21,.117,.055),broad);
            float3 soil = tex2D(_Earth,p*.69).rgb;
            float grain = dot(soil,float3(.3,.58,.12));
            float fleck = smoothstep(.66,.79,n)*smoothstep(.4,.86,fine.x);
            dirt = lerp(bank,broken,cover) * clamp(.48+grain*4,.55,1.8)
                 * (.50+.82*n) * lerp(.84,pits,.5) * (1+.48*lit);
            dirt = lerp(dirt,float3(.32,.246,.167)*(.76+.55*lit),fleck*.75);
            float2 uv = (i.worldPos.xz-_StampArea.xy)*_StampArea.z;
            float2 lightStep = _WorldSpaceLightPos0.xz*_StampArea.w;
            float press = tex2D(_Imprints,uv).r;
            float lip = tex2D(_Imprints,uv+lightStep).r-tex2D(_Imprints,uv-lightStep).r;
            dirt *= max(.16,1-.67*press+.54*lip);
        #endif
            // Broken limestone at the excavation floor, visible between loose deposits.
            float stone = smoothstep(.28,.67,i.more.w + (n-.5)*.3) * (1-cover);
            float2 slab = float2(p.x*2.6+p.y*.8,p.y*3.7-p.x*1.4) + (broad*.57+n*.14);
            float2 gap = abs(frac(slab)-.5);
            float seam = min(gap.x, gap.y);
            float3 rock = lerp(float3(.067,.061,.052),float3(.31,.285,.25),saturate(n*.67+.33*hash(floor(slab+.5))))
                        * (.31+.69*smoothstep(.004,.056,seam)) * (.88+.49*lit);
            dirt = lerp(dirt,rock,stone);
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
