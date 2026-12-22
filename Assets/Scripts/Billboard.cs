using System.Collections;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>
    /// The picture on the billboard that stands on a roof downtown, on both sides of it.
    /// The board is part of the building's own model, so when the building is cut up the picture goes along with the piece that holds the board.
    /// </summary>
    public sealed class Billboard : MonoBehaviour
    {
        // The board in the model: the two ends of its eastern face, how thick it is to the west, and its lower and upper edge
        static readonly Vector2 South = new(-52.97f, 95.03f), North = new(-51.83f, 102.88f);
        const float Thick = .25f, Low = 26.4f, High = 31f, Proud = .03f;

        BreakableBuilding building;
        Piece holder;
        static Material face;

        internal Piece Holder => holder;
        internal BreakableBuilding Building => building;
        static Vector3 Middle => new((South.x + North.x) / 2 - Thick / 2, (Low + High) / 2, (South.y + North.y) / 2);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneLoaded += Loaded;
            PutUp();
        }

        static void Loaded(Scene scene, LoadSceneMode mode) => PutUp();

        static void PutUp()
        {
            if (FindAnyObjectByType<Billboard>()) return;
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude))
            {
                var bounds = b.GetComponent<MeshRenderer>().bounds;
                bounds.Expand(.2f);
                if (!b.core || !bounds.Contains(Middle) || Corners(b.GetComponent<MeshFilter>().sharedMesh, b.transform) < 8) continue;
                var board = new GameObject("Billboard").AddComponent<Billboard>();
                board.building = b;
                board.Make();
                return;
            }
            Debug.LogWarning("BILLBOARD the board is not where it was");
        }

        // How many corners of this model are on the board
        static int Corners(Mesh mesh, Transform at)
        {
            if (!mesh || !mesh.isReadable) return 0;
            int count = 0;
            Vector3 along = new Vector3(North.x - South.x, 0, North.y - South.y).normalized, out_ = Vector3.Cross(Vector3.up, along);
            float half = Vector2.Distance(South, North) / 2 + .1f;
            foreach (var v in mesh.vertices)
            {
                Vector3 off = at.TransformPoint(v) - Middle;
                if (Mathf.Abs(off.y) < (High - Low) / 2 + .05f && off.y > -(High - Low) / 2 + .5f
                    && Mathf.Abs(Vector3.Dot(off, along)) < half && Mathf.Abs(Vector3.Dot(off, out_)) < Thick) count++;
            }
            return count;
        }

        void Make()
        {
            if (!face)
            {
                var picture = Resources.Load<Texture2D>("Billboards/urban-renewal");
                if (picture) picture.anisoLevel = 8;
                face = new Material(Shader.Find("Standard")) { mainTexture = picture };
                face.SetFloat("_Glossiness", .12f);
            }
            transform.position = Middle;
            Vector3 along = new Vector3(North.x - South.x, 0, North.y - South.y), way = Vector3.Cross(Vector3.up, along).normalized;
            foreach (int side in new[] { -1, 1 })
            {
                var o = GameObject.CreatePrimitive(PrimitiveType.Quad);
                DestroyImmediate(o.GetComponent<Collider>());
                o.name = side > 0 ? "East" : "West";
                o.transform.SetParent(transform, false);
                o.transform.SetPositionAndRotation(Middle + way * (side * (Thick / 2 + Proud)), Quaternion.LookRotation(-way * side));   // a quad shows its back to where it points
                o.transform.localScale = new Vector3(along.magnitude, High - Low, 1);
                var r = o.GetComponent<MeshRenderer>();
                r.sharedMaterial = face;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        void LateUpdate()
        {
            if (!holder)
            {
                if (!building || building.Collapsed) { Destroy(gameObject); return; }
                if (building.Ready && building.Graph) Hold();
                return;
            }
            // In one piece it takes the picture down with it, and keeps it in the rubble; in splinters there is nothing left to show it on.
            // Its own renderer says nothing: rubble at rest is drawn in one go with the rest.
            if (holder.Wall && holder.Wall.Shattered) Destroy(gameObject);
        }

        void Hold()
        {
            int most = 0;
            foreach (var p in building.Graph.pieces)
            {
                if (!p || !p.TryGetComponent(out MeshFilter filter) || Vector3.Distance(p.transform.position, Middle) > 30) continue;
                int corners = Corners(filter.sharedMesh, p.transform);
                if (corners > 0) Debug.Log($"BILLBOARD {corners} corners in {p.name} on floor {p.floor}");
                if (corners <= most) continue;
                most = corners;
                holder = p;
            }
            if (!holder) { Destroy(gameObject); return; }
            transform.SetParent(holder.transform, true);
        }
    }
}
