Shader "Dirt/DigGrass"
{
    Properties
    {
        _LawnDry ("Dry", 2D) = "white" {}
        _LawnLush ("Green", 2D) = "white" {}
        _LawnWorn ("Soil", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma geometry grow
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "DirtPages.cginc"
            #include "Lawn.cginc"
            #if defined(SHADOWS_SCREEN)
                UNITY_DECLARE_SCREENSPACE_SHADOWMAP(_ShadowMapTexture);
            #endif
            StructuredBuffer<float> _Tops;
            StructuredBuffer<uint> _Cover;
            float3 _Origin, _Focus;
            float2 _First, _Heading;
            float _Cell;
            uint _Side;

            struct Seed { float4 pos : SV_POSITION; nointerpolation uint id : TEXCOORD0; };
            struct Leaf { float4 pos : SV_POSITION; float2 world : TEXCOORD0; float3 tint : TEXCOORD1; };
            Seed vert(uint id : SV_VertexID)
            {
                Seed s;
                s.pos = float4(0,0,0,1);
                s.id = id;
                return s;
            }
            Leaf blade(float3 p, float3 tint)
            {
                Leaf o;
                o.pos = UnityWorldToClipPos(p);
                o.world = p.xz;
                o.tint = tint;
                return o;
            }
            float random01(inout uint state)
            {
                state = state * 1664525u + 1013904223u;
                return (state >> 8) * (1.0 / 16777216.0);
            }
            // Mirrored pairs of samples give the slope and identify the exposed lip.
            float neighbor(int2 c, float h, out float drop)
            {
                uint i = At(c);
                drop = 0;
                if (i < PAGE) return h;
                float y = _Tops[i];
                if ((_Cover[i] & 2u) == 0) drop = max(0, h - y);
                return y;
            }
            [maxvertexcount(100)]
            void grow(point Seed seed[1], inout TriangleStream<Leaf> stream)
            {
                uint id = seed[0].id;
                int2 c = int2(_First) + int2(id % _Side, id / _Side);
                uint i = At(c);
                if (i < PAGE) return;
                uint cover = _Cover[i];
                if ((cover & 2u) == 0) return;
                float loose = ((cover >> 8) & 255u) * .25;
                if (loose >= 1) return;
                float h = _Tops[i];
                float3 p = _Origin + float3(c.x + .5, h - loose, c.y + .5) * _Cell;
                float fade = 1 - smoothstep(10, 13.8, distance(p.xz, _Focus.xz));
                float dist = distance(p, _WorldSpaceCameraPos);
                fade *= 1 - smoothstep(18, 29, dist);
                if (fade <= 0) return;
                float4 clipPos = UnityWorldToClipPos(p);
                if (any(abs(clipPos.xy) > clipPos.w + .6)) return;

                float4 cut;
                float west = neighbor(c-int2(1,0), h, cut.x);
                float east = neighbor(c+int2(1,0), h, cut.y);
                float south = neighbor(c-int2(0,1), h, cut.z);
                float north = neighbor(c+int2(0,1), h, cut.w);
                float2 lip = float2(cut.y-cut.x, cut.w-cut.z);
                float depth = length(lip);
                lip /= max(depth, .001);
                uint rng = (uint)c.x * 73856093u ^ (uint)c.y * 19349663u;
                rng ^= rng >> 16;
                float patchHeight = (.025 + .073 * LawnNoise(p.xz * .87)) * fade;
                float density = 1 / (1 + .042 * dist * dist);
                int count = (int)((2 + 18 * density) * (1 - loose) * fade + random01(rng));
                float width = .0033 + .005 * (1 - density);
                float wind = .016 * sin(dot(p.xz,float2(1.8,.65)) + _Time.y * 2) * fade;
                for (int j = 0; j < count; ++j)
                {
                    bool root = depth > .45 && j < 2;
                    float2 offset;
                    offset.x = random01(rng) - .5;
                    offset.y = random01(rng) - .5;
                    if (root) offset = lip * .1 + float2(-lip.y,lip.x) * offset.x * .7;
                    float2 slope = float2(offset.x < 0 ? h-west : east-h, offset.y < 0 ? h-south : north-h);
                    float3 base = p + float3(offset.x, dot(offset, slope), offset.y) * _Cell;
                    base.y -= root ? .002 : .009;
                    float angle = random01(rng) * 6.283185;
                    float2 dir = float2(cos(angle),sin(angle));
                    float3 w = float3(-dir.y,0,dir.x) * width;
                    float height = patchHeight * (.48 + .97 * random01(rng));
                    float3 bend = float3(dir.x,0,dir.y) * height * .52;
                    bend.x += wind;
                    float tint = .74 + .46 * random01(rng) + .12 * sin(p.x * 4);
                    float3 hue = lerp(float3(.87,1.08,.69),float3(1.48,1.12,.67),pow(random01(rng),5)) * tint;
                    if (root)
                    {
                        height = -min(depth * _Cell, .12) * (.45 + .5 * random01(rng)) * fade;
                        bend = float3(lip.x,0,lip.y) * .085;
                        w *= .6;
                        hue = -float3(.37,.19,.07) * tint;
                    }
                    float3 mid = base + float3(0,height*.6,0) + bend * (root ? .86 : .25);
                    float3 tip = base + float3(0,height,0) + bend;
                    float2 local = base.xz - _Focus.xz;
                    float along = dot(local,_Heading);
                    float across = abs(dot(local,float2(_Heading.y,-_Heading.x)));
                    float crush = (1-smoothstep(.255,.31,abs(across-1.067))) *
                        smoothstep(-2.3,-1.5,along)*(1-smoothstep(1.5,1.7,along));
                    if (!root && crush > 0)
                    {
                        float3 flat = float3(-_Heading.x,.12,-_Heading.y) * height;
                        mid = lerp(mid,base+flat*.55,crush);
                        tip = lerp(tip,base+flat,crush);
                    }
                    stream.Append(blade(base-w,hue*.105));
                    stream.Append(blade(base+w,hue*.105));
                    stream.Append(blade(mid-w*.68,hue*.46));
                    stream.Append(blade(mid+w*.68,hue*.46));
                    stream.Append(blade(tip,hue*.86));
                    stream.RestartStrip();
                }
            }
            half4 frag(Leaf i) : SV_Target
            {
                float3 weights;
                half3 albedo = i.tint.x < 0 ? -i.tint :
                    Lawn(i.world,.25,weights) * saturate(i.tint) * float3(1.35,1.85,1.05);
                half shadow = 1;
                #if defined(SHADOWS_SCREEN)
                    shadow = UNITY_SAMPLE_SCREEN_SHADOW(_ShadowMapTexture, float4(i.pos.xy / _ScreenParams.xy,0,1));
                #endif
                half3 light = ShadeSH9(half4(0,1,0,1)) + _LightColor0.rgb * saturate(_WorldSpaceLightPos0.y) * shadow;
                return half4(albedo * light,1);
            }
            ENDCG
        }
    }
}
