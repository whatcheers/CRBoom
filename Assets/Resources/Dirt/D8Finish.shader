Shader "Dirt/D8Finish"
{
    Properties {
        _Color("Paint", Color) = (1,1,1,1)
        _Blade("Blade", Float) = 0
        _Clean("Away from the mud", Float) = 0
        _Gloss("Glass", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "DisableBatching"="True" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert
        #pragma target 3.0
        struct Input { float3 local; float3 direction; };
        fixed4 _Color;
        float _Blade, _Clean, _Gloss;
        void vert(inout appdata_full v, out Input o) {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            o.local = v.vertex.xyz;
            o.direction = v.normal.xyz;
        }
        float grain(float3 p) {
            p = frac(p * float3(.1031,.11369,.13787));
            p += dot(p,p.yzx+19.19);
            return frac((p.x+p.y)*p.z);
        }
        float mottling(float3 p) {
            float3 k=floor(p), t=frac(p);
            t=t*t*(3-2*t);
            float4 a=float4(grain(k),grain(k+float3(1,0,0)),grain(k+float3(0,1,0)),grain(k+float3(1,1,0)));
            k.z+=1;
            float4 b=float4(grain(k),grain(k+float3(1,0,0)),grain(k+float3(0,1,0)),grain(k+1));
            float4 c=lerp(a,b,t.z);
            float2 d=lerp(c.xy,c.zw,t.y);
            return lerp(d.x,d.y,t.x);
        }
        void surf(Input i, inout SurfaceOutputStandard o) {
            float3 p=i.local;
            float stain=mottling(p*4.6);
            float fleck=mottling(p*34);
            float grit=grain(floor(p*145));
            float low=(1-smoothstep(.35,1.65,p.y+stain*.38))*(1-_Clean);
            float paint=saturate((_Color.r-_Color.b)*3);
            float chip=smoothstep(.65,.74,stain*.32+fleck*.42+grit*.26+low*.075);
            float3 steel=float3(.16,.145,.125);
            float3 base=lerp(_Color.rgb,steel,chip*paint);
            base*=.76+.32*stain+.14*fleck;
            base=lerp(base,float3(.145,.085,.041),low*(.21+.45*fleck));
            // Soil polishes the inside curve in vertical streaks, leaving paint near the lip.
            float streak=mottling(p*float3(65,2,5));
            float scour=_Blade*step(.65,i.direction.z)*(1-smoothstep(.14,.56,p.y+.24*streak+.19*fleck));
            o.Albedo=lerp(base,float3(.32,.30,.26)*(.64+.64*streak+.2*grit),scour);
            o.Metallic=lerp(.08+.24*chip,.58,scour);
            o.Smoothness=lerp(.25,.48,scour);
            if(_Gloss>0) { o.Albedo=_Color.rgb*(.8+.3*stain); o.Metallic=.1; o.Smoothness=.9; }
        }
        ENDCG
    }
    FallBack "Diffuse"
}
