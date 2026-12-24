// The giant CamBot's laser: lines across (_Round 0), flares and embers (_Round 1). Adds light, never darkens.
Shader "CRBoom/CamBot Beam"
{
    Properties
    {
        _Color ("Colour", Color) = (1,.2,.05,1)
        _Gain ("Gain", Float) = 1
        _Round ("Round", Float) = 0
        _Sharp ("Sharpness", Float) = 2
        _Ripple ("Ripple", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            half4 _Color;
            half _Gain, _Round, _Sharp, _Ripple;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; float3 world : TEXCOORD1; };
            Varyings vert(Input v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv * 2 - 1;
                o.color = v.color;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half off = _Round > .5 ? length(i.uv) : abs(i.uv.y);
                half glow = pow(saturate(1 - off), _Sharp);
                half ripple = 1 + _Ripple * sin(dot(i.world, float3(.9, .7, .8)) - _Time.y * 60);
                return half4(_Color.rgb * i.color.rgb * (_Gain * glow * ripple * i.color.a), 0);
            }
            ENDCG
        }
    }
}
