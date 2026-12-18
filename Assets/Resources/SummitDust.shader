Shader "Hidden/SummitDust"
{
 Properties {
  _MainTex ("Scene", 2D) = "white" {}
  _Low ("Scattering", 2D) = "black" {}
  _Field ("Dust", 3D) = "" {}
 }
 SubShader
 {
  Cull Off ZWrite Off ZTest Always
  CGINCLUDE
  #include "UnityCG.cginc"
  sampler2D _MainTex, _Low;
  UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
  float4 _MainTex_TexelSize, _Low_TexelSize;
  sampler3D _Field;
  float3 _Origin, _InvSpan;
  float4x4 _ViewToWorld;
  float _Fade, _Light;
  float depthAt(float2 uv)
  {
    #if UNITY_UV_STARTS_AT_TOP
    if (_MainTex_TexelSize.y < 0) uv.y=1-uv.y;
    #endif
    return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,uv));
  }
  float4 march(v2f_img i) : SV_Target
  {
    float2 uv=i.uv;
    float depth=depthAt(uv);
    #if UNITY_UV_STARTS_AT_TOP
    if (_MainTex_TexelSize.y < 0) uv.y=1-uv.y;
    #endif
    float4 farPoint=mul(_ViewToWorld,float4(uv*2-1,0,1));
    float3 ray=normalize(farPoint.xyz/farPoint.w-_WorldSpaceCameraPos);
    float3 start=(_WorldSpaceCameraPos-_Origin).xzy*_InvSpan;
    float3 dir=ray.xzy*_InvSpan;
    float3 a=-start/(dir+1e-10), b=(1-start)/(dir+1e-10);
    float3 lo=min(a,b), hi=max(a,b);
    float nearT=max(0,max(lo.x,max(lo.y,lo.z)));
    float farT=min(depth/max(.01,dot(ray,-UNITY_MATRIX_V[2].xyz)),min(hi.x,min(hi.y,hi.z)));
    float ds=min(3800,max(0,farT-nearT))/32;
    float trans=1, scatter=0;
    float jitter=frac(52.982*frac(dot(i.pos.xy,float2(.06711,.005837))));
    [loop] for(int j=0;j<32 && ds>0 && trans>.025;j++)
    {
      float3 p=start+dir*(nearT+(j+jitter)*ds);
      float2 phase=p.xy*184+float2(-.24,.17)*_Time.y;
      p.z+=.027*sin(phase.x)*cos(phase.y+phase.x*.41);
      float d=tex3Dlod(_Field,float4(p,0)).r;
      float opacity=1-exp2(-d*ds*.019*_Fade);
      scatter+=trans*opacity*(.52+.54*saturate(p.z*2.4));
      trans*=1-opacity;
    }
    return float4(scatter,trans,0,min(depth,60000));
  }
  float4 composite(v2f_img i) : SV_Target
  {
    float2 uv=i.uv;
    float depth=depthAt(uv);
    float2 pixel=uv*_Low_TexelSize.zw-.5;
    float2 baseUV=(floor(pixel)+.5)*_Low_TexelSize.xy;
    float2 sum=0;
    float weight=0;
    [unroll] for(int j=0;j<4;j++)
    {
      float2 offset=float2(j%2,j/2);
      float4 c=tex2D(_Low,baseUV+offset*_Low_TexelSize.xy);
      float2 blend=1-abs(frac(pixel)-offset);
      float w=blend.x*blend.y*saturate(1-abs(c.a-depth)/max(4,depth*.05));
      sum+=w*c.rg;
      weight+=w;
    }
    float2 cloud=weight>.0001 ? sum/max(.0001,weight) : float2(0,1);
    float4 color=tex2D(_MainTex,uv);
    color.rgb=color.rgb*cloud.y+cloud.x*float3(.65,.54,.42)*_Light;
    return color;
  }
  ENDCG
  Pass
  {
   CGPROGRAM
   #pragma target 3.5
   #pragma vertex vert_img
   #pragma fragment march
   ENDCG
  }
  Pass
  {
   CGPROGRAM
   #pragma target 3.5
   #pragma vertex vert_img
   #pragma fragment composite
   ENDCG
  }
 }
}

