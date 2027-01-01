Shader "Hidden/GrassPreview" {
Properties {
 _LawnDry ("Dry",2D)="white"{}
 _LawnLush ("Green",2D)="white"{}
 _LawnWorn ("Soil",2D)="white"{}
}
SubShader {
 Cull Off
 CGPROGRAM
 #pragma surface surf Lambert vertex:bend addshadow
 #pragma target 4.0
 #include "Assets/Resources/Dirt/Lawn.cginc"
 struct Input { float3 worldPos; float4 color:COLOR; };
 void bend(inout appdata_full v) {
    v.vertex.x += .016 * v.color.a * sin(dot(v.vertex.xz,float2(1.8,.65))+_Time.y*2);
 }
 void surf(Input i,inout SurfaceOutput o) {
    float3 weights;
    o.Albedo = Lawn(i.worldPos.xz,.25,weights) * i.color.rgb * float3(1.35,1.85,1.05);
 }
 ENDCG
}
}
