// Sidewalks in slabs of 1.5 m, lined up with the nearest street and about as worn as it is: cracked, tipped, replaced, with weeds in the joints.
Shader "CRBoom/City walk"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1) _MainTex ("Asphalt", 2D) = "grey" {} [Normal] _BumpMap ("Asphalt bumps", 2D) = "bump" {}
        _Concrete ("Concrete", 2D) = "grey" {} [Normal] _ConcreteBump ("Concrete bumps", 2D) = "bump" {}
        _Broken ("Broken road, alpha: depth", 2D) = "grey" {} [Normal] _BrokenBump ("Broken road bumps", 2D) = "bump" {}
        _Marks ("Patch, patch level, tar, fine cracks", 2D) = "black" {} [Normal] _MarksBump ("Marks bumps", 2D) = "bump" {}
        _Streets ("Street condition", 2D) = "grey" {} _Ways ("Street heading", 2D) = "grey" {}
        _Map ("Map corner and size", Vector) = (0,0,1,1) _HeadCos ("Headings, cosine", Vector) = (1,1,1,1) _HeadSin ("Headings, sine", Vector) = (0,0,0,0)
        _Glossiness ("Smoothness", Range(0,1)) = .12 _Metallic ("Metallic", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard vertex:vert addshadow fullforwardshadows
        #pragma target 4.0
        #include "CityPaving.cginc"
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 p = i.worldPos.xz, m = (p - _Map.xy) / _Map.zw; float4 street = ONMAP(_Streets); if (any(m < 0) || any(m > 1)) street.r = .45;
            float2 cs = Heading(ONMAP(_Ways)), wx = ddx(p), wy = ddy(p); float c = cs.x, s = cs.y;
            float2 q = float2(p.x * c + p.y * s, p.y * c - p.x * s), dx = float2(wx.x * c + wx.y * s, wx.y * c - wx.x * s), dy = float2(wy.x * c + wy.y * s, wy.y * c - wy.x * s);
            float wide = noise(q / 23 + 50), mid = noise(q / 4.1 + 20), small = noise(q / .5), wear = saturate(street.r * .75 + (wide - .5) * .7);
            const float size = 1.5; float2 at = q / size, slab = floor(at), in_ = (at - slab - .5) * size; float soft = max(max(abs(dx.x) + abs(dy.x), abs(dx.y) + abs(dy.y)), .003), near = saturate(.03 / soft);
            float u1 = hash(slab + 3), u2 = hash(slab + 41), u3 = hash(slab + 77), fresh = step(.94, u1) * step(.25, wear);
            float gap = size / 2 - max(abs(in_.x), abs(in_.y)), joint = 1 - smoothstep(.002, .005 + soft * .6, gap);
            // One crack across a slab, wandering a little; bad stretches have shattered slabs
            float turn = u2 * 6.283; float2 along; sincos(turn, along.y, along.x); float off = dot(in_, along) + (u3 - .5) * .7 + (noise(q / .21) - .5) * .09 + (noise(q / .06) - .5) * .02;
            float crack = (1 - smoothstep(.002, .006 + soft, abs(off))) * step(u3, wear * .55) * (1 - fresh);
            float fine = LAY(_Marks, q, 9).a * step(u1, wear * .4 - .06) * (1 - fresh);
            float weeds = smoothstep(.55, .72, noise(q / .9 + 8) * .55 + small * .25 + wear * .3) * (1 - smoothstep(.01, .035 + small * .03, min(gap, lerp(9, abs(off), crack)))) * (1 - fresh);

            float3 pale = LAY(_Concrete, q, 4.7).rgb * float3(.74, .715, .645) * (.86 + .2 * u2) * lerp(1, .8, wear) * (.84 + .22 * mid + .06 * small);
            pale *= 1 - .22 * smoothstep(.55, .85, noise(q / 1.3 + 90) * .7 + small * .3) * wear; pale = lerp(pale, pale * 1.18, fresh);
            pale *= 1 - near * (.42 * joint + .6 * crack + .45 * fine); pale *= 1 - .1 * joint * (1 - near);
            o.Albedo = lerp(pale, float3(.055, .075, .022) * (.6 + small), weeds * near) * _Color.rgb;
            half3 bump = UnpackNormal(LAY(_ConcreteBump, q, 4.7)); bump.xy *= .6; bump.xy += (float2(u2, u3) - .5) * .09 * wear * (1 - fresh);          // slabs the roots have tipped
            bump.xy = float2(bump.x * c - bump.y * s, bump.x * s + bump.y * c); o.Normal = normalize(bump); o.Smoothness = _Glossiness; o.Occlusion = 1 - near * .25 * max(joint, crack);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
