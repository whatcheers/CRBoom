// Soft round puff, no texture needed.
Shader "Alliant/Dust"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv * 2 - 1;
                return o;
            }
            fixed4 frag (v2f i) : SV_Target
            {
                if (i.uv.x >= 3) {
                    fixed4 front = i.color;
                    front.a *= .83 + .17 * sin(i.uv.x * 3.141593 + i.uv.y * 6 + _Time.y * 4);
                    return front;
                }
                float wobble = sin(i.uv.x * 7 + i.uv.y * 3) * sin(i.uv.y * 6 - i.uv.x * 2) * .12;
                float a = saturate(1 - length(i.uv) + wobble) * saturate((1 - length(i.uv)) * 4);
                fixed4 c = i.color;
                c.a *= a;
                return c;
            }
            ENDCG
        }
    }
}
