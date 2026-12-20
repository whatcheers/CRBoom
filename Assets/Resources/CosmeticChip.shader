Shader "Alliant/CosmeticChip"
{
    Properties
    {
        _Atlas ("Atlas", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Opacity ("Opacity", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Atlas;
            half4 _Tint;
            half _Opacity;
            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 color : COLOR;
            };
            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                half3 n = UnityObjectToWorldNormal(v.normal);
                o.color = v.color.rgb * _Tint.rgb * (0.55 + 0.45 * saturate(dot(n, half3(.3,.85,.4))));
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                return half4(tex2D(_Atlas, i.uv).rgb * i.color, _Opacity);
            }
            ENDCG
        }
    }
}
