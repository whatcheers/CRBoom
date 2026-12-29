// Facade shader for URP: baked facade atlas on UV0, tiling brick/siding/panel detail on UV1,
// masked by the atlas alpha so windows and storefronts stay clean. Built-in Standard does the
// same thing with its Detail Albedo x2 slot, but URP Lit only samples detail maps on UV0.
Shader "DowntownWalk/Facade URP"
{
    Properties
    {
        [MainTexture] _BaseMap ("Facade atlas (A = detail mask)", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "black" {}
        [Toggle] _UseMetallicMap ("Use metallic/smoothness map", Float) = 1
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.05
        _DetailAlbedoMap ("Detail albedo x2 (UV1)", 2D) = "grey" {}
        _DetailStrength ("Detail strength", Range(0, 1)) = 1
        _DetailBumpMap ("Detail normal (UV1)", 2D) = "bump" {}
        _DetailBumpScale ("Detail bump scale", Range(0, 2)) = 0
        _Cutoff ("Alpha cutoff (unused)", Range(0, 1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_DetailAlbedoMap);  SAMPLER(sampler_DetailAlbedoMap);
            TEXTURE2D(_DetailBumpMap);    SAMPLER(sampler_DetailBumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _DetailAlbedoMap_ST;
                half4 _BaseColor;
                half _UseMetallicMap;
                half _Metallic;
                half _Smoothness;
                half _DetailStrength;
                half _DetailBumpScale;
                half _Cutoff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float  fogCoord   : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1 * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw;
                o.fogCoord = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv0) * _BaseColor;
                half3 det = SAMPLE_TEXTURE2D(_DetailAlbedoMap, sampler_DetailAlbedoMap, i.uv1).rgb;
                #if defined(UNITY_COLORSPACE_GAMMA)
                    det *= 2.0;
                #else
                    det *= 4.59479;   // same "x2" convention as the Standard shader: 0.5 grey = no change
                #endif
                half4 ms = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, i.uv0);

                SurfaceData s = (SurfaceData)0;
                s.albedo = base.rgb * lerp(half3(1, 1, 1), det, base.a * _DetailStrength);
                s.metallic = lerp(_Metallic, ms.r, _UseMetallicMap);
                s.smoothness = lerp(_Smoothness, ms.a, _UseMetallicMap);
                s.occlusion = 1;
                s.alpha = 1;
                s.normalTS = half3(0, 0, 1);

                InputData d = (InputData)0;
                d.positionWS = i.positionWS;
                float3 N = normalize(i.normalWS);
                half bumpW = base.a * _DetailStrength * _DetailBumpScale;
                if (bumpW > 0.001)
                {
                    // Screen-space cotangent frame (safe after BuildingCutter slices meshes without tangents)
                    float3 dp1 = ddx(i.positionWS);
                    float3 dp2 = ddy(i.positionWS);
                    float2 duv1 = ddx(i.uv1);
                    float2 duv2 = ddy(i.uv1);
                    float detUV = duv1.x * duv2.y - duv1.y * duv2.x;
                    if (abs(detUV) > 1e-8)
                    {
                        float3 T = (dp1 * duv2.y - dp2 * duv1.y) / detUV;
                        float3 B = (dp2 * duv1.x - dp1 * duv2.x) / detUV;
                        float tLen = length(T);
                        float bLen = length(B);
                        if (tLen > 1e-5 && bLen > 1e-5)
                        {
                            T /= tLen;
                            B /= bLen;
                            half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailBumpMap, sampler_DetailBumpMap, i.uv1), bumpW);
                            N = normalize(T * nTS.x + B * nTS.y + N * nTS.z);
                        }
                    }
                }
                d.normalWS = N;
                d.viewDirectionWS = SafeNormalize(GetCameraPositionWS() - i.positionWS);
                d.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                d.fogCoord = i.fogCoord;
                d.bakedGI = SampleSH(d.normalWS);
                d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                d.shadowMask = half4(1, 1, 1, 1);

                half4 c = UniversalFragmentPBR(d, s);
                c.rgb = MixFog(c.rgb, d.fogCoord);
                c.a = 1;
                return c;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
    FallBack "Universal Render Pipeline/Lit"
}
