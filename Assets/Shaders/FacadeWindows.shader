// The Standard facade look (atlas on UV0, x2 detail on UV1) with rooms behind the painted glass.
// _RoomMap comes from the RealWindows editor script: R,G place in the room, B room size, A seed.
Shader "CRBoom/Facade Windows"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Facade atlas (A = detail mask)", 2D) = "white" {}
        _DetailAlbedoMap ("Detail x2 (UV1)", 2D) = "grey" {}
        _MetallicGlossMap ("Smoothness (A)", 2D) = "black" {}
        [NoScaleOffset] _RoomMap ("Rooms", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf StandardSpecular fullforwardshadows
        #pragma target 4.0
        #include "WindowRooms.cginc"
        sampler2D _MainTex, _DetailAlbedoMap, _MetallicGlossMap;
        #ifdef SHADER_TARGET_SURFACE_ANALYSIS
        sampler2D _RoomMap;                                                       // Unity's analysis pass can't parse Texture2D
        #define ROOM_TEXEL(uv) tex2D(_RoomMap, uv)
        #define ROOM_SMOOTH(uv) tex2D(_RoomMap, uv)
        #else
        Texture2D _RoomMap; SamplerState sampler_RoomMap;
        #define ROOM_TEXEL(uv) _RoomMap.Load(int3((uv) * _RoomMap_TexelSize.zw, 0))
        #define ROOM_SMOOTH(uv) _RoomMap.SampleLevel(sampler_RoomMap, uv, 0)
        #endif
        float4 _RoomMap_TexelSize;
        fixed4 _Color;
        struct Input { float2 uv_MainTex; float2 uv2_DetailAlbedoMap; float3 worldPos; float3 worldNormal; };

        void surf (Input IN, inout SurfaceOutputStandardSpecular o)
        {
            float3 pos = IN.worldPos, N = normalize(IN.worldNormal), T, B;
            WrFrame(pos, IN.uv2_DetailAlbedoMap, N, T, B);
            float blur = length(fwidth(pos)) * 3 - .25;
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half3 wall = c.rgb * lerp(1, tex2D(_DetailAlbedoMap, IN.uv2_DetailAlbedoMap).rgb * unity_ColorSpaceDouble.rgb, c.a);
            half smooth = tex2D(_MetallicGlossMap, IN.uv_MainTex).a;
            float4 code = ROOM_TEXEL(IN.uv_MainTex) * 255;
            // Blinds are painted in the window with a low gloss, so brightness tells them from glass
            half glass = smoothstep(.12, .3, (smooth - .05) / .83) * (1 - smoothstep(.24, .36, dot(wall, half3(.3, .5, .2)))) * step(.5, code.b);
            o.Albedo = wall; o.Specular = .04; o.Smoothness = smooth; o.Alpha = 1;
            if (glass > .01)
            {
                float wk = fmod(round(code.b), 32), hk = floor(round(code.b) / 32);
                float2 size = float2(1.5 + wk * .25, 2.4 + hk * .4);
                float2 p = saturate(ROOM_SMOOTH(IN.uv_MainTex).rg) * size;
                float3 v = normalize(pos - _WorldSpaceCameraPos);
                float seed = round(code.a);
                float3 room = WrRoom(p, size, float3(dot(v, T), dot(v, B), -dot(v, N)), fmod(seed, 128), seed > 127.5, blur);
                if (seed > 127.5)
                {
                    // The atlas is too coarse for shopfront bars, so they are drawn here: three lights to a bay and a transom
                    float bay = size.x / max(round(size.x / 3.4), 1), light = (bay - .44) / 3;
                    float2 off = float2(abs(frac((fmod(p.x, bay) - .22) / light + .5) - .5) * light, abs(p.y - 2.35));
                    float2 px = fwidth(IN.uv2_DetailAlbedoMap) * 2 + .004;
                    float2 bar = 1 - smoothstep(.03 - px * .5, .03 + px * .5, off);
                    glass *= 1 - max(bar.x, bar.y);
                    wall = lerp(half3(.07, .07, .075), wall, step(.5, c.a));
                }
                o.Albedo = lerp(wall, .012, glass);
                o.Specular = lerp(.04, .13, glass);
                o.Smoothness = lerp(smooth, .96, glass);
                o.Emission = room * float3(.74, .82, .80) * glass;
            }
        }
        ENDCG
    }
    FallBack "Standard"
}
