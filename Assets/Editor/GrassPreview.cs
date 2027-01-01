using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.IO;
using System.Collections.Generic;
using AlliantTower.EditorTools;

public static class GrassPreview
{
    static bool Turf(Vector3 p, out RaycastHit h) =>
        Physics.Raycast(new Vector3(p.x,150,p.z), Vector3.down,out h,300) &&
        h.collider.name is "Grass" or "Ground base" && h.normal.y > .8f;

    public static void Run()
    {
        string path = Path.GetFullPath("../../.work/harness/grass");
        Directory.CreateDirectory(path);
        EditorSceneManager.OpenScene(ReducedSceneBuilder.ScenePath);
        Physics.SyncTransforms();
        var forward = Quaternion.Euler(0,40,0)*Vector3.forward;
        var right = Vector3.Cross(Vector3.up,forward);
        Vector3 at = default;
        for(int i=0;i<4000;i++){
            float a=i*2.4f,d=4*Mathf.Sqrt(i);
            var p=new Vector3(1500+d*Mathf.Cos(a),0,560+d*Mathf.Sin(a));
            if(!Turf(p,out var hit)) continue;
            int k=1;
            for(;k<8 && Turf(p+forward*k*2,out _);k++){}
            if(k==8){ at=hit.point; break; }
        }
        if(at==default) throw new System.Exception("No lawn found");
        Debug.Log("Grass preview at "+at);
        var cam=new GameObject("Lawn camera").AddComponent<Camera>();
        cam.fieldOfView=56; cam.nearClipPlane=.045f; cam.farClipPlane=3000;
        var rt=new RenderTexture(1920,1080,24){antiAliasing=4};
        cam.targetTexture=rt;
        var pic=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        void Shoot(string label){
            void Frame(string prefix,float height,float pitch){
                cam.transform.SetPositionAndRotation(at+Vector3.up*height,Quaternion.Euler(pitch,40,0));
                cam.Render(); RenderTexture.active=rt;
                pic.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                File.WriteAllBytes(Path.Combine(path,prefix+label+".png"),pic.EncodeToPNG());
                RenderTexture.active=null;
            }
            Frame("",1.55f,23);
            Frame("low-",.34f,12);
        }
        Shoot("before");
        var mat=new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/GrassPreview.shader"));
        foreach(string t in new[]{"LawnLush","LawnDry","LawnWorn"})
            mat.SetTexture("_"+t,AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/City/"+t+".png"));
        var rng=new System.Random(712);
        float R()=>(float)rng.NextDouble();
        var v=new List<Vector3>(); var colors=new List<Color32>(); var normals=new List<Vector3>(); var ids=new List<int>();
        // Sample the ground once per tuft. Increase spacing as blades become subpixel.
        for(float z=.1f;z<29;){
            float step=.037f+.0015f*z*z;
            for(float x=-1.4f*z-.9f;x<1.4f*z+.9f;x+=step){
                var p=at+forward*(z+R()*step)+right*(x+R()*step);
                if(!Turf(p,out var hit)) continue;
                float patch=Mathf.PerlinNoise(p.x*.87f,p.z*.87f);
                float fade=Mathf.Clamp01((29-z)/12);
                float height=(.025f+.073f*patch)*(.68f+.65f*R())*fade;
                float tint=.74f+.46f*R()+.12f*Mathf.Sin(p.x*4);
                var hue=Color.Lerp(new Color(.87f,1.08f,.69f),new Color(1.48f,1.12f,.67f),Mathf.Pow(R(),5))*tint;
                for(int j=0;j<7;j++){
                    float a=R()*6.283f;
                    var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    var w=Vector3.Cross(dir,Vector3.up)*(.0015f+.044f*step);
                    var root=hit.point+dir*(R()*step*.55f)-Vector3.up*.009f;
                    float h=height*(.5f+.7f*R());
                    var mid=root+Vector3.up*h*.6f+dir*h*.13f;
                    int n=v.Count;
                    void Point(Vector3 pos,float light,float bend){
                        v.Add(pos); var c=hue*light; c.a=bend; colors.Add(c); normals.Add(hit.normal);
                    }
                    Point(root-w,.105f,0); Point(root+w,.105f,0);
                    Point(mid-w*.68f,.46f,.27f); Point(mid+w*.68f,.46f,.27f);
                    Point(root+Vector3.up*h+dir*h*.52f,.86f,1);
                    ids.AddRange(new[]{n,n+2,n+1,n+1,n+2,n+3,n+2,n+4,n+3});
                }
            }
            z+=step;
        }
        var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        mesh.SetVertices(v); mesh.SetColors(colors); mesh.SetNormals(normals); mesh.SetTriangles(ids,0);
        var lawn=new GameObject("Temporary turf");
        lawn.AddComponent<MeshFilter>().sharedMesh=mesh;
        lawn.AddComponent<MeshRenderer>().sharedMaterial=mat;
        Shoot("after");
        EditorApplication.Exit(0);
    }
}
