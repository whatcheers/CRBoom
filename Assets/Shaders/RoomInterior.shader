// Real rooms. Vertex colour = paint (alpha = lamp panel). UV0 = metres from the window, room lottery number, place on the surface from -1 to 1.
// Sky light fades with depth instead of flooding in through the walls; the sun comes in through the openings by its shadow map.
Shader "CRBoom/Room Interior"
{
    Properties { _MainTex ("unused", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard noambient vertex:vert
        #pragma target 4.0
        float _NightFactor, _RoomSunReach;                                        // set by WindowReflections and RoomView
        struct Input { float4 color : COLOR; float4 room; float3 worldPos; float3 worldNormal; };
        void vert (inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.room = v.texcoord; }
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float3 n = IN.worldNormal, paint = IN.color.rgb;
            float lit = lerp(.45, .6, _NightFactor) > IN.room.y ? 1 : 0;
            float day = exp(-max(IN.room.x, 0) * .38) * (n.y > .5 ? 1.2 : abs(n.y) < .5 ? .8 : .65);
            float2 e = abs(IN.room.zw); e *= e; e *= e;
            float corner = (1 - .35 * e.x) * (1 - .35 * e.y);
            float3 sky = max(unity_AmbientSky.rgb, .02);
            float3 lamp = float3(1, .86, .66) * lit * lerp(.13, .5, _NightFactor) * (n.y > .5 ? 1.15 : 1);
            o.Emission = paint * (sky * day * .5 + sky * .03 + lamp) * corner + IN.color.a * lit * lerp(.55, 1.4, _NightFactor) * float3(1, .93, .8);
            // Past the reach of the shadows the sun would shine straight through the walls
            float reach = 1 - smoothstep(_RoomSunReach * .65, _RoomSunReach * .85, distance(IN.worldPos, _WorldSpaceCameraPos));
            o.Albedo = paint * reach;
            o.Smoothness = .1 * reach; o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
