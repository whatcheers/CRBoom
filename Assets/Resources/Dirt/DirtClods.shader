// Loose dirt: every grain is an angular lump, cut out of a ball by eight planes in the pixel shader, so it costs two triangles.
// Three kinds: grains that are being worked out, FLYING ones in the air, and CRUMBS that dress settled loose dirt.
Shader "Dirt/Clods"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        CGINCLUDE
        #pragma target 5.0
        #pragma multi_compile _ FLYING CRUMBS
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #include "AutoLight.cginc"
        struct Flying { float3 position; uint kind; float3 velocity; float extra; uint source; };
        #include "DirtPages.cginc"
        StructuredBuffer<uint4> _Grains; StructuredBuffer<uint> _Visible, _Crumbs, _Cover; StructuredBuffer<float> _Tops; StructuredBuffer<Flying> _Flying;
        float _Cell, _Radius; float3 _Origin; uint _Capacity; float4 _GrainBase;
        float4 _HoldAt, _HoldTurn, _HoldExtent;                       // the bucket, in metres
        float3 Unturned(float4 q, float3 v) { float3 t = 2 * cross(-q.xyz, v); return v + q.w * t + cross(-q.xyz, t); }
        struct Clod { float3 centre; float r, seed, turf; float3 ax, ay, colour; };
        float hash(uint s) { s = s * 747796405u + 2891336453u; s = ((s >> ((s >> 28) + 4)) ^ s) * 277803737u; return ((s >> 22) ^ s) / 4294967296.0; }
        // Mostly crumbs, some clods, now and then a big chunk
        float SizeOf(float u) { return min(.27 * pow(max(1 - u, 1e-4), -.34), 2.3); }
        float3 RubbleRgb(uint bits) { return float3((bits >> 16) & 15u, (bits >> 20) & 15u, (bits >> 26) & 15u) / 15.0; }
        Clod Get(uint i)
        {
            Clod c = (Clod)0; float e, size, spin = 0; uint kind = 0, rbits = 0; float stir = 0;
        #if defined(FLYING)
            Flying f = _Flying[i]; c.centre = f.position * _Cell + _Origin; e = f.extra; rbits = f.kind & 0x3CFF0020u; kind = f.kind & 3u; size = SizeOf(frac(e * 91.7)); spin = _Time.y * (frac(e * 57.3) - .5) * 26;
        #elif defined(CRUMBS)
            uint id = _Crumbs[i], col = id & 0x3ffffff, k = id >> 26, cover = _Cover[col]; rbits = cover & 0x3CFF0020u; int2 place = WhereIs(col); uint own = place.x + place.y * 16411; e = hash(own * 7 + k * 131071); float deep = ((cover >> 8) & 255) / 4.0;
            float2 at = place + float2(hash(own * 3 + k), hash(own * 5 + k * 17)); size = SizeOf(hash(own * 11 + k * 977)) * (k == 0 ? 1.25 : .8);
            float dip = deep < 1 ? deep * (1 - deep) : 0;               // the sheet lies this much lower under thin dirt
            c.centre = _Origin + float3(at.x, _Tops[col] - dip, at.y) * _Cell + float3(0, _Radius * size * .3, 0);
            float far = distance(c.centre, _WorldSpaceCameraPos); size *= 1 + saturate((far - 25) / 60); if (far > 30 && frac(e * 13.3) < saturate((far - 30) / 70)) size = 0;
        #else
            i = _Visible[i]; uint4 g = _Grains[i]; e = asfloat(_Grains[i + 3 * _Capacity]).w; bool masonry = e < 0; if (masonry) e = -1 - e; kind = g.w & 3u; c.centre = (asfloat(g.xyz) + float3(_GrainBase.x, 0, _GrainBase.y)) * _Cell + _Origin; size = 1;
            uint col = At((int2)floor(asfloat(g.xz)) + (int2)_GrainBase.xy); if (col >= PAGE) rbits = _Cover[col] & 0x3CFF0020u;
            if (masonry && rbits == 0) rbits = 0x18690020u;
        #endif
        #if !defined(FLYING) && !defined(CRUMBS)
            // Fine soil that lies with the rest is part of the ground's surface; it only shows as grains while it is off it
            size = SizeOf(frac(e * 91.7)); int2 cell = (int2)floor(asfloat(g.xz)); if (size < .52 && asfloat(g.y) < _Tops[At(cell + (int2)_GrainBase.xy)] + .45) size = 0;
            // Where the dirt moves, its whole skin is clods that go with it
            if (e >= 0 && e < 2) { float u = frac(e * 53.1); stir = StirAt(cell + (int2)_GrainBase.xy, _GrainBase); size = lerp(size, max(size, .5 + 1.15 * u * u), stir); }
        #endif
        #if !defined(FLYING) && !defined(CRUMBS)
            // A load has to look full, and a falling stream like dirt and not like a few crumbs
            if (_HoldAt.w > 0) { if (all(abs(Unturned(_HoldTurn, c.centre - _HoldAt.xyz)) < _HoldExtent.xyz)) size = clamp(size * 1.9, 1.05, 2.1); else if (asfloat(g.y) > _Tops[At(cell + (int2)_GrainBase.xy)] + 6) size = max(size, .8); }
        #endif
            c.seed = e; c.r = size * _Radius * (.8 + .75 * frac(e * 7.31));
            float a = e * 6.283 * 17 + spin, b = frac(e * 23.1) * 6.283 + spin * .6; float3 s = float3(sin(a) * cos(b), cos(a), sin(a) * sin(b));
            c.ax = s; c.ay = normalize(cross(s, abs(s.y) < .9 ? float3(0, 1, 0) : float3(1, 0, 0)));
            if ((rbits & 32u) != 0u)
            {
                float3 mc = RubbleRgb(rbits); mc = mc * mc;
                float3 baseCol = frac(e * 11.9) < 0.25 ? float3(.26, .25, .24) : mc;
                c.r *= 1.45; c.colour = baseCol * (.75 + .45 * frac(e * 37.7)); c.turf = 2.0;
                return c;
            }
        #if !defined(FLYING) && !defined(CRUMBS)
            if (e >= 20)
            {
                c.r = _Radius * (.58 + .69 * frac(e*137));
                c.colour = float3(.19,.17,.14) * (.72+.66*frac(e*47));
                return c;
            }
            if (e >= 2) c.r *= .35; // the mat renderer supplies the rest of this clod
        #endif
            c.r *= .73;
            // Black topsoil, brown subsoil, and what a mix of them looks like
            float3 sod = float3(.045, .031, .021), sub = float3(.15, .093, .052), mix = lerp(float3(.085, .055, .034), float3(.165, .105, .062), frac(e * 5.7));
            c.colour = (kind == 1 ? sub : kind == 2 ? sod : lerp(mix, sod, step(frac(e * 11.9), .18 - .12 * stir))) * (.75 + .5 * frac(e * 37.7)) * (1 + .3 * stir); c.turf = kind == 2 && frac(e * 3.3) < .3 ? 1 : 0;
            return c;
        }
        static const float2 corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
        ENDCG
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ SHADOWS_SCREEN
            struct v2f { float4 pos : SV_POSITION; float3 from : TEXCOORD0; nointerpolation float4 centre : TEXCOORD1; nointerpolation float4 ax : TEXCOORD2; nointerpolation float4 ay : TEXCOORD3; nointerpolation float3 colour : COLOR; UNITY_FOG_COORDS(4) SHADOW_COORDS(5) };
            v2f vert(uint v : SV_VertexID, uint i : SV_InstanceID)
            {
                Clod c = Get(i); v2f o = (v2f)0; float3 look = _WorldSpaceCameraPos - c.centre; float far = max(length(look), 1e-3); look /= far;
                float3 right = normalize(cross(float3(0, 1, 0), look)), up = cross(look, right); float2 q = corners[v];
                // The square lies in front of the lump, so the real depth is never nearer than it
                o.from = (look + (right * q.x + up * q.y) * 1.02 * saturate((far - c.r) / far)); o.centre = float4(c.centre, c.r); o.ax = float4(c.ax, c.seed); o.ay = float4(c.ay, c.turf); o.colour = c.colour;
                o.pos = mul(UNITY_MATRIX_VP, float4(c.centre + o.from * c.r, 1)); UNITY_TRANSFER_FOG(o, o.pos); TRANSFER_SHADOW(o); return o;
            }
            float4 frag(v2f i, out float depth : SV_DepthLessEqual) : SV_Target
            {
                float r = i.centre.w; float3 p = i.from, ray = normalize(i.centre.xyz + p * r - _WorldSpaceCameraPos);
                float b = dot(p, ray), h = b * b - dot(p, p) + 1; clip(h); h = sqrt(h); float into = -b - h, out_ = -b + h; float3 n = p + ray * into;
                float3 az = cross(i.ax.xyz, i.ay.xyz); float3x3 turn = float3x3(i.ax.xyz, i.ay.xyz, az);
                bool isRubble = i.ay.w > 1.5;
                static const float3 way[8] = { float3(.577, .577, .577), float3(-.577, .577, -.577), float3(.577, -.577, -.577), float3(-.577, -.577, .577), float3(.94, .1, -.33), float3(-.9, .2, .4), float3(-.1, .33, -.94), float3(.15, -.97, .2) };
                static const float3 wayRubble[8] = { float3(1, 0, 0), float3(-1, 0, 0), float3(0, 1, 0), float3(0, -1, 0), float3(0, 0, 1), float3(0, 0, -1), float3(.667, .667, .333), float3(-.640, -.640, .426) };
                [loop] for (int k = 0; k < 8; k++)
                {
                    float3 w = mul(isRubble ? wayRubble[k] : way[k], turn);
                    float reach = isRubble ? (k < 2 ? .58 + .26 * frac(i.ax.w * 19.3) : k < 4 ? .34 + .24 * frac(i.ax.w * 43.1) : k < 6 ? .46 + .28 * frac(i.ax.w * 61.7) : .64 + .26 * frac(i.ax.w * (31.7 + 13.1 * k))) : (.64 + .32 * frac(i.ax.w * (31.7 + 13.1 * k)));
                    float along = dot(w, ray), gap = reach - dot(w, p);
                    if (along < 0) { float t = gap / along; if (t > into) { into = t; n = w; } } else out_ = min(out_, gap / max(along, 1e-5));
                }
                clip(out_ - into);
                float3 hit = p + ray * into, own = mul(turn, hit); n = normalize(n + hit * (isRubble ? .12 : .8) + (isRubble ? .08 : .3) * sin(own.yzx * 9 + i.ax.w * 40) * cos(own.zxy * 13));
                float4 at = mul(UNITY_MATRIX_VP, float4(i.centre.xyz + hit * r, 1)); depth = at.z / at.w;
                float3 colour = i.colour * (.8 + .3 * sin(own.x * 11 + 3) * sin(own.y * 12) * sin(own.z * 10 + 1)); if (i.ay.w > 0.5 && i.ay.w < 1.5 && own.y > .3) colour = float3(.06, .115, .022) * (.8 + .5 * sin(own.x * 40) * sin(own.z * 37));
                float shade = saturate(.62 + .45 * hit.y);                      // darker where it lies in the others
                float4 c = float4(colour * (_LightColor0.rgb * saturate(dot(n, _WorldSpaceLightPos0.xyz)) * SHADOW_ATTENUATION(i) + ShadeSH9(float4(n, 1)) * shade), 1); UNITY_APPLY_FOG(i.fogCoord, c); return c;
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(uint v : SV_VertexID, uint i : SV_InstanceID) { Clod c = Get(i); v2f o; o.uv = corners[v]; float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz; o.pos = UnityApplyLinearShadowBias(mul(UNITY_MATRIX_VP, float4(c.centre + (right * o.uv.x + up * o.uv.y) * c.r * .8, 1))); return o; }
            float4 frag(v2f i) : SV_Target { clip(1 - dot(i.uv, i.uv)); return 0; }
            ENDCG
        }
    }
}
