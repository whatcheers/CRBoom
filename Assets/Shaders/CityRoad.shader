// Streets as bad as the real ones. _Streets holds the city's 2023 pavement survey: wear, concrete or asphalt, patching, cracking.
// The pictures come from downtown-walk/scripts/make_ground_textures.py.
Shader "CRBoom/City road"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1) _MainTex ("Asphalt", 2D) = "grey" {} [Normal] _BumpMap ("Asphalt bumps", 2D) = "bump" {}
        _Concrete ("Concrete", 2D) = "grey" {} [Normal] _ConcreteBump ("Concrete bumps", 2D) = "bump" {}
        _Broken ("Broken road, alpha: depth", 2D) = "grey" {} [Normal] _BrokenBump ("Broken road bumps", 2D) = "bump" {}
        _Marks ("Patch, patch level, tar, fine cracks", 2D) = "black" {} [Normal] _MarksBump ("Marks bumps", 2D) = "bump" {}
        _Streets ("Street condition", 2D) = "grey" {} _Ways ("Street heading", 2D) = "grey" {}
        _Map ("Map corner and size", Vector) = (0,0,1,1) _HeadCos ("Headings, cosine", Vector) = (1,1,1,1) _HeadSin ("Headings, sine", Vector) = (0,0,0,0)
        _Glossiness ("Smoothness", Range(0,1)) = .12 _Metallic ("Metallic", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Standard vertex:vert addshadow fullforwardshadows
        #pragma target 4.0
        #include "CityPaving.cginc"
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float2 p = i.worldPos.xz, m = (p - _Map.xy) / _Map.zw;
            float4 street = ONMAP(_Streets), way = ONMAP(_Ways);
            if (any(m < 0) || any(m > 1)) street = float4(.45, 0, .4, .45);
            Pave(p, Heading(way), street, o);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
