// The skeleton CamBot's laser leaves: bone in the colours of its vertices, red hot at first and cooling.
Shader "CRBoom/Bones"
{
    Properties { _Born ("Born", Float) = -99 }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard addshadow
        #pragma target 3.0
        float _Born;
        struct Input { float4 color : COLOR; float3 worldPos; };
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float heat = exp(-max(0, _Time.y - _Born) * 1.1);
            #ifdef UNITY_COLORSPACE_GAMMA
            half3 bone = i.color.rgb;
            #else
            half3 bone = GammaToLinearSpace(i.color.rgb);
            #endif
            o.Albedo = bone * lerp(1, .35, heat);
            o.Emission = half3(1.6, .28, .04) * heat * bone;
            o.Smoothness = .25;
            o.Metallic = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
