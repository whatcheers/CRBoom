// Fake rooms behind glass: the view ray is traced into a box behind the pane, so there is depth without any geometry.
#ifndef WINDOW_ROOMS_INCLUDED
#define WINDOW_ROOMS_INCLUDED

float _NightFactor;                                                               // set by WindowReflections
float WrHash(float a, float b) { float3 q = frac(float3(a, b, a) * float3(.1031, .1030, .0973)); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }

// Directions of growing u and v on the surface, from screen derivatives, so it also holds on debris in flight
void WrFrame(float3 pos, float2 uv, float3 n, out float3 t, out float3 b)
{
    float3 p1 = ddx(pos), p2 = ddy(pos);
    float2 u1 = ddx(uv), u2 = ddy(uv);
    float3 a1 = cross(p2, n), a2 = cross(n, p1);
    float s = dot(p1, a1) < 0 ? -1 : 1;
    t = (a1 * u1.x + a2 * u2.x) * s;
    b = (a1 * u1.y + a2 * u2.y) * s;
    t /= max(length(t), 1e-12);
    b /= max(length(b), 1e-12);
}

void WrBox(float3 o, float3 d, float3 lo, float3 hi, float3 col, inout float best, inout float3 colour, inout float3 n)
{
    float3 a = (lo - o) / d, b = (hi - o) / d, mn = min(a, b), mx = max(a, b);
    float t = max(mn.x, max(mn.y, mn.z));
    if (t > 0 && t < best && t < min(mx.x, min(mx.y, mx.z)))
    {
        best = t; colour = col;
        n = t == mn.y ? float3(0, 1, 0) : t == mn.x ? float3(1, 0, 0) : float3(0, 0, 1);
    }
}

// p: metres from the room's lower left corner at the glass. d: view direction, z into the room. Linear colour.
float3 WrRoom(float2 p, float2 size, float3 d, float seed, bool shop, float blur)
{
    d.z = max(d.z, .02);
    d.xy = abs(d.xy) < 1e-4 ? 1e-4 : d.xy;
    float r1 = WrHash(seed, 1.7), r2 = WrHash(seed, 5.3), r3 = WrHash(seed, 9.1), r4 = WrHash(seed, 13.9);
    float W = size.x, H = size.y, D = shop ? 8 : lerp(4, 6, r1);
    float3 o = float3(p, 0);
    float lit = lerp(shop ? .75 : .45, shop ? .9 : .6, _NightFactor) > r2 ? 1 : 0;
    float3 paint = lerp(float3(.62, .58, .50), r3 > .5 ? float3(.46, .53, .56) : float3(.60, .50, .40), r4 * .7);

    float tx = ((d.x > 0 ? W : 0) - p.x) / d.x, ty = ((d.y > 0 ? H : 0) - p.y) / d.y, tz = D / d.z;
    float t = min(tx, min(ty, tz));
    float3 h = o + d * t, n = float3(0, 0, 1), c = paint;
    float glow = 0;
    if (t == ty)
    {
        n = float3(0, 1, 0);
        if (d.y > 0)
        {
            c = .7;
            float2 g = abs(frac(float2(h.x / max(W / max(round(W / 2.4), 1), .5), h.z / 2)) - .5);
            glow = g.x < .3 && g.y < .1 ? lit : 0;
        }
        else c = shop ? float3(.33, .28, .22) : lerp(float3(.13, .15, .18), float3(.24, .19, .14), r3);
    }
    else if (t == tx) { n = float3(1, 0, 0); c *= .85; }
    else
    {
        float dx = h.x - W * lerp(.2, .65, r4);                                   // a door, or a picture, on the back wall
        if (dx > 0 && dx < .95 && h.y < 2.1) c = float3(.20, .12, .07);
        else if (abs(h.x - W * r2) < .5 && abs(h.y - 1.65) < .32) c = float3(.12 + .3 * r1, .2, .15 + .25 * r3);
    }

    float x = lerp(.3, max(W - 1.8, .35), r1), z = lerp(1, 2, r3);
    float3 wood = lerp(float3(.30, .19, .11), float3(.45, .44, .42), step(.5, r4));
    if (shop)
    {
        WrBox(o, d, float3(W * .15, 0, 4.2), float3(W * .6, 1.05, 4.9), wood, t, c, n);
        WrBox(o, d, float3(.1, 0, 1.6), float3(.55, 1.7, 5.5), float3(.30, .22 + .08 * r1, .16), t, c, n);
        WrBox(o, d, float3(W - .9, 0, 2), float3(W - .3, 1.4, 3.4), float3(.22, .25, .27 + .06 * r3), t, c, n);
    }
    else
    {
        WrBox(o, d, float3(x, .69, z), float3(x + 1.5, .75, z + .75), wood, t, c, n);
        WrBox(o, d, float3(x + .05, 0, z + .05), float3(x + .45, .69, z + .7), wood * .7, t, c, n);
        WrBox(o, d, float3(x + .65, .85, z + .3), float3(x + 1.2, 1.2, z + .34), .025, t, c, n);
        WrBox(o, d, float3(W * r2 * .7, 0, D - .5), float3(W * r2 * .7 + .95, 1.9, D), wood * .8, t, c, n);
    }
    h = o + d * t;

    float day = exp(-h.z * .38) * (n.y > .5 && h.y < H * .5 ? 1.2 : n.x > .5 ? .8 : .65);
    float corner = .55 + .45 * saturate(4 * min(min(h.x, W - h.x), min(h.y, H - h.y)) + (n.z < .5 ? .6 : .3));
    float3 sky = max(unity_AmbientSky.rgb, .02);
    float3 lamp = float3(1, .86, .66) * lit * lerp(.13, .5, _NightFactor);
    float3 room = c * (sky * day * .45 + sky * .03 + lamp) * corner + glow * lerp(.55, 1.4, _NightFactor) * float3(1, .93, .8);

    // Far away the furniture would only sparkle
    float3 flat_ = paint * (sky * .08 + lamp * .8);
    return lerp(room, flat_, saturate(blur));
}
#endif
