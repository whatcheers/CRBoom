using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    static class FiveSeasonsTree
    {
        internal static readonly Vector3 Position = new Vector3(-198.85025f, 1.63922f, 113.28736f);

        const string Name = "Tree of Five Seasons";

        // New Game, hosting and Restart load the city again, and the tree goes with the old one
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneLoaded += Loaded;
            Install();
        }

        static void Loaded(Scene scene, LoadSceneMode mode) => Install();

        // Terrain mark 20261217_044307_001. Local dimensions in metres.
        static void Install()
        {
            if (SceneManager.GetActiveScene().name != "DowntownWalk" || GameObject.Find(Name)) return;
            var root = new GameObject(Name);
            root.transform.position = Position;
            root.transform.rotation = Quaternion.Euler(0, 20, 0);
            var steel = new Material(Shader.Find("Standard")) { color = new Color(.68f,.69f,.7f) };
            steel.SetFloat("_Metallic", .62f);
            steel.SetFloat("_Glossiness", .48f);
            var stone = new Material(steel) { color = new Color(.39f,.37f,.35f) };
            stone.SetFloat("_Metallic", 0);
            stone.SetFloat("_Glossiness", .16f);

            GameObject Part(string name, Mesh mesh, Material material)
            {
                mesh.RecalculateNormals();
                var obj = new GameObject(name);
                obj.transform.SetParent(root.transform, false);
                obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                obj.AddComponent<MeshRenderer>().sharedMaterial = material;
                return obj;
            }

            var pieces = new List<Piece>();
            Piece Section(string label, Mesh mesh, Quaternion rotation, int tier, float health, params Piece[] supports)
            {
                // Centre each rigid body on its own section and align its box with the steel.
                var points = mesh.vertices;
                var inverse = Quaternion.Inverse(rotation);
                for (int i=0;i<points.Length;i++) points[i]=inverse*points[i];
                mesh.vertices=points;
                mesh.RecalculateBounds();
                var center=mesh.bounds.center;
                for (int i=0;i<points.Length;i++) points[i]-=center;
                mesh.vertices=points;
                mesh.RecalculateBounds();
                var obj=Part(label,mesh,steel);
                obj.transform.SetLocalPositionAndRotation(rotation*center,rotation);
                obj.AddComponent<BoxCollider>().size=mesh.bounds.size;
                var piece=obj.AddComponent<Piece>();
                piece.ownsMesh=true;
                piece.kind=PieceKind.Core;
                piece.floor=tier;
                piece.maxHealth=health;
                piece.anchored=supports.Length==0;
                piece.restsOn=supports;
                pieces.Add(piece);
                return piece;
            }

            Mesh Base(float bottom, float top, float y0, float y1, int sides)
            {
                var v = new List<Vector3>();
                var t = new List<int>();
                Vector3 Rim(int i, float radius, float y) =>
                    Quaternion.Euler(0, i * 360f / sides, 0) * Vector3.forward * radius + Vector3.up * y;
                for (int i=0; i<sides; i++)
                {
                    int k=v.Count;
                    var a=Rim(i,bottom,y0);
                    var b=Rim(i+1,bottom,y0);
                    var c=Rim(i+1,top,y1);
                    var d=Rim(i,top,y1);
                    v.AddRange(new[]{a,b,c,d,d,c,Vector3.up*y1});
                    t.AddRange(new[]{k,k+1,k+2,k,k+2,k+3,k+4,k+5,k+6});
                }
                return new Mesh { vertices=v.ToArray(), triangles=t.ToArray() };
            }
            var footing=Base(4.1f,4.1f,-.55f,.17f,40);
            Part("Concrete footing",footing,stone).AddComponent<MeshCollider>().sharedMesh=footing;
            var panels=new Piece[10];
            for(int i=0;i<panels.Length;i++)
            {
                var yaw=Quaternion.Euler(0,36*i,0);
                Vector3 a=yaw*new Vector3(-1.19f,.17f,3.66f);
                Vector3 b=yaw*new Vector3(1.19f,.17f,3.66f);
                Vector3 c=yaw*new Vector3(.43f,2.16f,1.31f);
                Vector3 d=yaw*new Vector3(-.43f,2.16f,1.31f);
                Vector3 inset=yaw*new Vector3(0,-.14f,-.12f);
                var panel=new Mesh {
                    vertices=new[]{a,b,c,d,a+inset,b+inset,c+inset,d+inset},
                    triangles=new[]{0,1,2,0,2,3,4,6,5,4,7,6,0,4,5,0,5,1,1,5,6,1,6,2,
                                    2,6,7,2,7,3,3,7,4,3,4,0}
                };
                panels[i]=Section("Plinth panel",panel,yaw*Quaternion.Euler(-49.74f,0,0),0,230);
            }
            var collar=Section("Stem collar",Base(1.38f,1.32f,2.16f,4.05f,10),Quaternion.identity,1,300,panels);
            collar.minSupport=5;

            const int sides=12;
            Piece Tube(List<Vector2> path, Quaternion rotation, int tier, params Piece[] supports)
            {
                var vertices=new List<Vector3>();
                var triangles=new List<int>();
                for(int i=0;i<path.Count;i++)
                {
                    Vector2 tangent=(path[Mathf.Min(i+1,path.Count-1)]-path[Mathf.Max(i-1,0)]).normalized;
                    Vector3 across=new Vector3(-tangent.y,tangent.x,0);
                    int k=vertices.Count;
                    for(int j=0;j<sides;j++)
                    {
                        float angle=j*2*Mathf.PI/sides;
                        vertices.Add(rotation*((Vector3)path[i]+.145f*(across*Mathf.Cos(angle)+Vector3.forward*Mathf.Sin(angle))));
                        if(i==0) continue;
                        int a=k+j, b=k+(j+1)%sides;
                        triangles.AddRange(new[]{a-sides,b-sides,a,a,b-sides,b});
                    }
                }
                var direction=(Vector3)(path[path.Count-1]-path[0]);
                return Section(tier==2 ? "Steel stem" : "Steel loop",
                    new Mesh {vertices=vertices.ToArray(), triangles=triangles.ToArray()},
                    rotation*Quaternion.FromToRotation(Vector3.up,direction),tier,tier==2 ? 240 : 150,supports);
            }
            Vector2 hub=new Vector2(.16f,12.16f);
            var stems=new Piece[5];
            for(int i=0;i<5;i++)
                stems[i]=Tube(new List<Vector2>{new Vector2(1.15f,4),new Vector2(1.15f,11.85f)},
                              Quaternion.Euler(0,i*72,0),2,collar);
            var braces=new Piece[5];
            for(int i=0;i<5;i++)
                braces[i]=Tube(new List<Vector2>{new Vector2(1.15f,11.85f),hub},
                               Quaternion.Euler(0,i*72,0),3,stems[i]);
            for(int plane=0;plane<5;plane++)
            {
                Quaternion rotation=Quaternion.Euler(0,plane*72,0);

                for(int petal=0;petal<5;petal++)
                {
                    float angle=(18+36*petal)*Mathf.Deg2Rad;
                    Vector2 axis=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                    Vector2 normal=new Vector2(axis.y,-axis.x);
                    var path=new List<Vector2>{hub};
                    const float radius=1.12f, reach=5.14f;
                    float sweep=Mathf.Acos(-radius/reach);
                    for(int j=0;j<=24;j++)
                    {
                        float a=sweep*(2f*j/24-1);
                        path.Add(hub+axis*(reach+radius*Mathf.Cos(a))+normal*(radius*Mathf.Sin(a)));
                    }
                    // Two legs and four curved sections keep the loop opening clear.
                    var left=Tube(path.GetRange(0,2),rotation,4,braces);
                    var right=Tube(new List<Vector2>{hub,path[25]},rotation,4,braces);
                    left.minSupport=right.minSupport=2;
                    var l=Tube(path.GetRange(1,7),rotation,5,left);
                    var r=Tube(path.GetRange(19,7),rotation,5,right);
                    Tube(path.GetRange(7,7),rotation,6,l,r);
                    Tube(path.GetRange(13,7),rotation,6,l,r);
                }
            }
            root.AddComponent<StructureGraph>().Init(pieces.ToArray());
        }
    }
}
