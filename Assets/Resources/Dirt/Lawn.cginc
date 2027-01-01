// The city's grass: a dry and a green turf laid at different angles and sizes, with worn spots, so no repeat shows.
// Used by the plain lawns, by the lawns beside a dig, and by the ground that has been dug.
#ifndef CITY_LAWN
#define CITY_LAWN
sampler2D _LawnDry, _LawnLush, _LawnWorn;
float LawnHash(float2 p) { float3 q = frac(p.xyx * .1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
float LawnNoise(float2 p) { float2 c = floor(p), f = p - c; f = f * f * (3 - 2 * f); return lerp(lerp(LawnHash(c), LawnHash(c + float2(1, 0)), f.x), lerp(LawnHash(c + float2(0, 1)), LawnHash(c + 1), f.x), f.y); }
/// p: metres on the map. tired: 0 a kept lawn, 1 a neglected one. mix: share of dry, green and worn, for the bumps.
float3 Lawn(float2 p, float tired, out float3 mix)
{
    float wide = LawnNoise(p / 37 + 11), mid = LawnNoise(p / 9.1 + 3), small = LawnNoise(p / 2.3), crumb = LawnNoise(p / .45);
    float dry = smoothstep(.25, .75, wide * .45 + mid * .4 + small * .15 + (tired - .3) * .45);
    float worn = smoothstep(.62, .82, mid * .5 + small * .32 + crumb * .1 + tired * .22) * .85;
    mix = float3(lerp(.2, .85, dry), 0, worn); mix.y = 1 - mix.x; mix.xy *= 1 - worn;
    float3 a = tex2D(_LawnDry, p / 1.9).rgb, b = tex2D(_LawnLush, float2(p.x * .8 - p.y * .6, p.x * .6 + p.y * .8) / 2.6).rgb, c = tex2D(_LawnWorn, float2(p.x * .6 + p.y * .8, p.y * .6 - p.x * .8) / 3.4).rgb;
    a *= lerp(float3(.86, .95, .8), float3(1.25, 1.1, 1), dry); c *= float3(.62, .6, .6);
    return (a * mix.x + b * mix.y + c * mix.z) * (.82 + .36 * LawnNoise(p / 17 + 40));
}
#endif
