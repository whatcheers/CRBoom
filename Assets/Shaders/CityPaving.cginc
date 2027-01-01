// Worn paving, for the streets (CityRoad), the lots (CityLot) and the sidewalks (CityWalk).
#ifndef CITY_PAVING
#define CITY_PAVING
UNITY_DECLARE_TEX2D(_MainTex); UNITY_DECLARE_TEX2D(_Streets);
SamplerState sampler_trilinear_repeat_aniso8, sampler_linear_clamp;    // for all of them: a picture's own sampler is gone where the picture is not used
UNITY_DECLARE_TEX2D_NOSAMPLER(_BumpMap); UNITY_DECLARE_TEX2D_NOSAMPLER(_Concrete); UNITY_DECLARE_TEX2D_NOSAMPLER(_ConcreteBump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Broken);
UNITY_DECLARE_TEX2D_NOSAMPLER(_BrokenBump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Marks); UNITY_DECLARE_TEX2D_NOSAMPLER(_MarksBump); UNITY_DECLARE_TEX2D_NOSAMPLER(_Ways);
fixed4 _Color; half _Glossiness; float4 _Map, _HeadCos, _HeadSin;
struct Input { float3 worldPos; };
void vert(inout appdata_full v) { float3 n = UnityObjectToWorldNormal(v.normal); v.tangent = float4(normalize(mul((float3x3)unity_WorldToObject, cross(n, float3(0, 0, 1)) + float3(1e-4, 0, 0))), -1); }
float hash(float2 p) { float3 q = frac(p.xyx * .1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
float noise(float2 p) { float2 c = floor(p), f = p - c; f = f * f * (3 - 2 * f); return lerp(lerp(hash(c), hash(c + float2(1, 0)), f.x), lerp(hash(c + float2(0, 1)), hash(c + 1), f.x), f.y); }
#ifdef SHADER_TARGET_SURFACE_ANALYSIS                                        // Unity's first look at the code does not know these calls
#define LAY(t, at, size) UNITY_SAMPLE_TEX2D_SAMPLER(t, _MainTex, (at) / (size))
#define ONMAP(t) UNITY_SAMPLE_TEX2D_SAMPLER(t, _Streets, m)
#else
#define LAY(t, at, size) t.SampleGrad(sampler_trilinear_repeat_aniso8, (at) / (size), dx / (size), dy / (size))
#define ONMAP(t) t.SampleLevel(sampler_linear_clamp, m, 0)
#endif

/// The way the nearest street runs, as its cosine and sine. way: from _Ways
float2 Heading(float4 way)
{
    float2 run = way.xy * 2 - 1; float c = 1, s = 0, best = -9;
    for (int k = 0; k < 4; k++)
    {
        float hc = _HeadCos[k], hs = _HeadSin[k], fit = dot(run, float2(hc * hc - hs * hs, 2 * hc * hs));
        if (fit > best) { best = fit; c = hc; s = hs; } if (-fit > best) { best = -fit; c = -hs; s = hc; }        // that heading, or square to it
    }
    return float2(c, s);
}

/// Asphalt or concrete with patches, tar lines, cracks and holes. street: wear, concrete, patching, cracking. cs: heading.
/// q runs along the street and across it, so patches and joints line up with the kerb.
void Pave(float2 p, float2 cs, float4 street, inout SurfaceOutputStandard o)
{
    float c = cs.x, s = cs.y;
    float2 wx = ddx(p), wy = ddy(p);
    float2 q = float2(p.x * c + p.y * s, p.y * c - p.x * s), dx = float2(wx.x * c + wx.y * s, wx.y * c - wx.x * s), dy = float2(wy.x * c + wy.y * s, wy.y * c - wy.x * s);
    float wide = noise(q / 27 + 9), mid = noise(q / 6.3 + 5), small = noise(q / 1.7);
    float wear = saturate(street.r + (wide - .5) * .35), concrete = smoothstep(.4, .6, street.g);
    float4 marks = LAY(_Marks, q, 16);
    float patch = marks.r * smoothstep(-.02, .02, street.b * .75 + wear * .2 - .1 - marks.g - (hash(floor(q / 16)) - .5) * .4);
    float tar = marks.b * smoothstep(0, .12, street.a * 1.05 - mid * .55 - wide * .35 + .05) * (1 - patch * .8);
    float fine = marks.a * smoothstep(0, .25, wear * .75 + street.a * .35 - .35 - mid * .5) * (1 - patch) * lerp(1, .55, concrete);
    float2 r = q.yx, keepX = dx, keepY = dy; dx = dx.yx; dy = dy.yx;      // its wheel tracks run up the picture
    float4 broken = LAY(_Broken, r, 9.5); half3 brokenBump = UnpackNormal(LAY(_BrokenBump, r, 9.5)); dx = keepX; dy = keepY;
    float hole = smoothstep(0, .12, broken.a - lerp(1.35, .42, saturate((wear - .4) * 1.8)) - (wide * .5 + mid * .5) * .5 - concrete * .12) * (1 - patch);
    float3 black = LAY(_MainTex, q, 3.1).rgb; float3 asphalt = black * lerp(1.5, 3, saturate(wear * 1.1)) * (.8 + .25 * mid + .15 * wide);
    // Concrete: slabs of 5.33 by 4 m with a sawn joint, no two the same shade, here and there a new one
    float2 slab = q / float2(16 / 3.0, 4) + float2(.5, .5), in_ = abs(frac(slab) - .5) * float2(16 / 3.0, 4), soft = max(abs(dx) + abs(dy), .006);
    float joint = max(1 - smoothstep(0, soft.x + .008, 8 / 3.0 - in_.x), 1 - smoothstep(0, soft.y + .008, 2 - in_.y)) * saturate(.03 / max(soft.x, soft.y)); float one = hash(floor(slab) + 7);
    float3 pale = LAY(_Concrete, q, 4.7).rgb * float3(.60, .575, .505) * lerp(1, .72, wear) * (.93 + .14 * one) * (.86 + .2 * mid + .08 * small);
    pale = lerp(pale * (1 - .55 * joint), pale * 1.22, step(1 - street.b * .12, one) * (1 - joint));
    float3 road = lerp(asphalt, pale, concrete); half3 bump = lerp(UnpackNormal(LAY(_BumpMap, q, 3.1)), UnpackNormal(LAY(_ConcreteBump, q, 4.7)), concrete);
    float edge = saturate(4 * marks.r * (1 - marks.r)) * smoothstep(-.02, .02, patch - .02);
    road = lerp(road, broken.rgb * lerp(1.7, 2.3, small) * float3(1, .97, .9), hole);
    road = lerp(road, black * lerp(.75, 1.9, hash(floor(marks.g * 40) + floor(q / 16))), patch);
    road *= 1 - .6 * fine; road = lerp(road, float3(.014, .014, .015), saturate(tar * .9 + edge * .7));
    float show = saturate(max(max(patch, tar), fine)); half3 mark = UnpackNormal(LAY(_MarksBump, q, 16));
    bump.xy = bump.xy * .7 + mark.xy * show * .8 + brokenBump.xy * hole * 1.3;
    // Back from along the street to along the map
    bump.xy = float2(bump.x * c - bump.y * s, bump.x * s + bump.y * c); o.Normal = normalize(bump);
    o.Albedo = road * _Color.rgb; o.Smoothness = _Glossiness * (1 - hole) + .22 * saturate(tar); o.Occlusion = 1 - .35 * hole - .3 * fine;
}
#endif
