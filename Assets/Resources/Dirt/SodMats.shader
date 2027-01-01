Shader "Dirt/SodMats"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        CGINCLUDE
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #if defined(SHADOWS_SCREEN)
            UNITY_DECLARE_SCREENSPACE_SHADOWMAP(_ShadowMapTexture);
        #endif
        StructuredBuffer<uint4> _Grains;
        StructuredBuffer<uint> _Visible;
        uint _Capacity;
        float4 _GrainBase;
        float3 _Origin;
        float _Cell;

        struct Seed { float4 pos : SV_POSITION; nointerpolation uint2 ids : TEXCOORD0; };
        struct Surface
        {
            float4 pos : SV_POSITION;
            float3 rgb : TEXCOORD0;
            float3 normal : TEXCOORD1;
            UNITY_FOG_COORDS(2)
        };
        Seed vert(uint v : SV_VertexID, uint i : SV_InstanceID)
        {
            Seed s;
            s.pos = float4(0,0,0,1);
            s.ids = uint2(i,v/3u);
            return s;
        }
        Surface emitAt(float3 p, float3 rgb, float3 n)
        {
            Surface o = (Surface)0;
            o.pos = UnityWorldToClipPos(p);
            #if defined(UNITY_PASS_SHADOWCASTER)
                o.pos = UnityApplyLinearShadowBias(o.pos);
            #endif
            o.rgb = rgb;
            o.normal = n;
            UNITY_TRANSFER_FOG(o,o.pos);
            return o;
        }
        float rnd(uint s)
        {
            s = s * 747796405u + 2891336453u;
            s = ((s >> ((s >> 28) + 4)) ^ s) * 277803737u;
            return ((s >> 22) ^ s) / 4294967296.0;
        }
        struct Edge { float3 top, bottom; };
        Edge rim(uint seed, uint k, float3 x, float3 y, float3 z)
        {
            uint s = seed + (k & 7u) * 137u;
            float a = (k & 7u) * .78539816 + .34 * (rnd(s) - .5);
            float3 spoke = (x * cos(a) + z * sin(a)) * (.48 + .81 * rnd(s+1));
            Edge e;
            e.top = spoke + y * (.004 + .025 * rnd(s+2));
            e.bottom = spoke * (.60 + .52 * rnd(s+3)) - y * (.006 + .026 * rnd(s+4));
            return e;
        }

        // Each input triangle owns half the perimeter. Both halves reconstruct
        // the same end points, including the seam between sectors 7 and 0.
        [maxvertexcount(90)]
        void grow(triangle Seed inputSeeds[3], inout TriangleStream<Surface> stream)
        {
            uint i = _Visible[inputSeeds[0].ids.x];
            uint4 g = _Grains[i];
            if ((g.w & 3u) != 0u) return;
            float tag = asfloat(_Grains[i + 3u * _Capacity].w);
            if (!(tag >= 2 && tag < 18)) return;
            bool torn = tag >= 10;
            float roll = tag - (torn ? 10 : 2);
            float3 p = _Origin + (asfloat(g.xyz) + float3(_GrainBase.x,0,_GrainBase.y)) * _Cell;
            uint seed = ((g.w >> 16) & 255u) * 65537u;
            float size = (.6 + .63 * rnd(seed+11)) * (torn ? .58 : 1);
            float yaw = -float((g.w >> 16) & 15u) * .19634954;
            float3 axis = float3(cos(yaw),0,sin(yaw));
            float3 up = float3(-axis.z * sin(roll),cos(roll),axis.x * sin(roll));
            float3 across = cross(axis,up);
            float twist = rnd(seed+12) * 6.2831853;
            float3 x = (axis*cos(twist)+across*sin(twist)) * (.139 * size);
            float3 y = up * size;
            float3 z = (across*cos(twist)-axis*sin(twist)) * ((.048 + .036 * rnd(seed+13)) * size);
            float3 crown = p + y * .022;
            float3 keel = p - y * .031;
            float3 soil = float3(.058,.035,.020) * (.74 + .52 * rnd(seed+14));
            float3 turf = lerp(float3(.043,.107,.014),float3(.121,.159,.032),rnd(seed+15));
            float dist = distance(p,_WorldSpaceCameraPos);
            uint first = inputSeeds[0].ids.y * 4u;
            Edge a = rim(seed,first,x,y,z);
            [loop] for (uint j=0; j<4; ++j)
            {
                uint k = first + j;
                uint s = seed + 3000u + k * 53u;
                Edge b = rim(seed,k+1,x,y,z);
                float3 side = normalize(cross(b.top-a.top,up));
                float3 dirt = soil * (.72 + .61 * rnd(s));
                float3 grass = lerp(soil,turf,.24+.76*rnd(s+1)) * (.72 + .58 * rnd(s+2));
                stream.Append(emitAt(crown,turf*.62,up));
                stream.Append(emitAt(p+a.top,grass,up+side*.24));
                stream.Append(emitAt(p+b.top,grass*.8,up+side*.24));
                stream.RestartStrip();
                stream.Append(emitAt(p+a.top,dirt*.63,side+up*.22));
                stream.Append(emitAt(p+a.bottom,dirt,side-up*.42));
                stream.Append(emitAt(p+b.top,dirt*.78,side+up*.22));
                stream.Append(emitAt(p+b.bottom,dirt*1.2,side-up*.42));
                stream.RestartStrip();
                stream.Append(emitAt(keel,soil*.6,-up));
                stream.Append(emitAt(p+a.bottom,dirt,side-up));
                stream.Append(emitAt(p+b.bottom,dirt,side-up));
                stream.RestartStrip();

                // Sample the triangular faces directly so strands stay anchored.
                int blades = (torn || dist > 15) ? 1 : 2;
                int roots = (j%2u == 0u && dist < 16) ? 1 : 0;
                [loop] for (int l=0; l<blades+roots; ++l)
                {
                    bool root = l == blades;
                    uint h = s + (root ? 30u : 4u + (uint)l * 10u);
                    float t = .16 + .68 * rnd(h);
                    float reach = .45 + .54 * rnd(h+1);
                    float3 foot = root ? lerp(keel,p+lerp(a.bottom,b.bottom,t),reach)
                                       : lerp(crown,p+lerp(a.top,b.top,t),reach);
                    float ang = rnd(h+2) * 6.2831853;
                    float3 dir = axis * cos(ang) + across * sin(ang);
                    float3 w = cross(dir,y) * (root ? .0025 : .0046);
                    float3 rise = y * ((.043 + .061 * rnd(h+3)) * (root ? -.85 : 1));
                    float3 lean = (dir*.038 + side*.029) * size;
                    float3 mid = foot + rise*.61 + lean*(root ? .88 : .21);
                    float3 tip = foot + rise + lean;
                    float3 hue = root ? float3(.24,.128,.046) : grass*1.87 + float3(.026,.066,.008);
                    float3 n = root ? -up : up;
                    stream.Append(emitAt(foot-w,hue*.19,n));
                    stream.Append(emitAt(foot+w,hue*.19,n));
                    stream.Append(emitAt(mid-w*.63,hue*.68,n));
                    stream.Append(emitAt(mid+w*.63,hue*.68,n));
                    stream.Append(emitAt(tip,hue,n));
                    stream.RestartStrip();
                }
                a = b;
            }
        }
        ENDCG
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma geometry grow
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ SHADOWS_SCREEN
            half4 frag(Surface i) : SV_Target
            {
                half shadow = 1;
                #if defined(SHADOWS_SCREEN)
                    shadow = UNITY_SAMPLE_SCREEN_SHADOW(_ShadowMapTexture,float4(i.pos.xy/_ScreenParams.xy,0,1));
                #endif
                half3 n = normalize(i.normal);
                half3 light = ShadeSH9(half4(n,1)) + _LightColor0.rgb * saturate(.17+.83*dot(n,_WorldSpaceLightPos0.xyz)) * shadow;
                half4 c = half4(i.rgb*light,1);
                UNITY_APPLY_FOG(i.fogCoord,c);
                return c;
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma geometry grow
            #pragma fragment depthOnly
            half4 depthOnly(Surface i) : SV_Target { return 0; }
            ENDCG
        }
    }
}

