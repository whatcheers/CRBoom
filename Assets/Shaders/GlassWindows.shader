// Modelled glass panes with rooms behind. The RealWindows editor script writes the UVs:
// UV0.x = seed + 64 * tint (4 bits a channel), UV0.y = room width and height in decimetres (w * 1000 + h, 0 = no room), UV1 = metres.
Shader "CRBoom/Glass Windows"
{
    Properties { _MainTex ("unused", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf StandardSpecular fullforwardshadows vertex:vert
        #pragma target 4.0
        #include "WindowRooms.cginc"
        struct Input { float2 code; float2 metres; float3 worldPos; float3 worldNormal; };
        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.code = v.texcoord.xy; o.metres = v.texcoord1.xy;
        }
        void surf (Input IN, inout SurfaceOutputStandardSpecular o)
        {
            float3 pos = IN.worldPos, N = normalize(IN.worldNormal), T, B;
            WrFrame(pos, IN.metres, N, T, B);
            float blur = length(fwidth(pos)) * 3 - .25;
            float a = round(IN.code.x), wh = round(IN.code.y), tint = floor(a / 64);
            float3 col = float3(floor(tint / 256), fmod(floor(tint / 16), 16), fmod(tint, 16)) / 15;
            col *= col;
            o.Albedo = col * .5; o.Specular = .13; o.Smoothness = .96; o.Alpha = 1;
            if (wh > 0)
            {
                float2 size = float2(floor(wh / 1000), fmod(wh, 1000)) * .1;
                float2 cell = floor(IN.metres / size), p = IN.metres - cell * size;
                float3 v = normalize(pos - _WorldSpaceCameraPos);
                float seed = fmod(a, 64) + dot(cell, float2(7, 31));
                float3 room = WrRoom(p, size, float3(dot(v, T), dot(v, B), -dot(v, N)), seed, false, blur);
                // Roller blind on some, hung just inside the glass
                float drop = WrHash(seed, 21.3) < .3 ? size.y * lerp(.45, .8, WrHash(seed, 4.4)) : 99;
                if (p.y > drop) room = float3(.50, .47, .40) * (max(unity_AmbientSky.rgb, .02) * .4 + .02);
                float3 glass = col / max(max(col.r, max(col.g, col.b)), .02);
                o.Albedo = .012;
                o.Emission = room * lerp(float3(.8, .86, .85), glass, .35);
            }
        }
        ENDCG
    }
    FallBack "Standard"
}
