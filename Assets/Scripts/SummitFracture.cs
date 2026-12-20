using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    // Oblique binary cuts preserve the original UVs. Only the nearby shell
    // receives concrete reveals, lighter glazing and extra roof fragments.
    public sealed class SummitFracture : MonoBehaviour
    {
        sealed class Chunk
        {
            public Piece piece;
            public Vector3 velocity, spin, surface;
            public float releaseAt;
            public bool trim, burns;
        }

        readonly List<Chunk> chunks = new List<Chunk>();
        Bounds site;
        float ground, power, age, trailTime;
        float priority;
        Vector3 away;
        bool close;
        Material[] palette;
        Material concrete;

        public Transform Anchor(Vector3 near, out Vector3 localPoint)
        {
            Chunk closest = null;
            float distance = float.PositiveInfinity;
            foreach (var chunk in chunks)
            {
                if (chunk.trim || !chunk.piece) continue;
                float d = (chunk.piece.transform.TransformPoint(chunk.surface) - near).sqrMagnitude;
                if (d >= distance) continue;
                distance = d;
                closest = chunk;
            }
            localPoint = closest == null ? Vector3.zero : closest.surface;
            return closest?.piece.transform;
        }

        public static void Burst(BreakableBuilding building, MeshRenderer skin, Vector3 origin, float severity)
        {
            var f = building.gameObject.AddComponent<SummitFracture>();
            f.site = skin.bounds;
            f.ground = building.streetY - .3f;
            f.power = severity;
            f.away = Vector3.ProjectOnPlane(f.site.center - origin, Vector3.up).normalized;
            if (f.away.sqrMagnitude < .01f)
                f.away = Vector3.ProjectOnPlane(Random.onUnitSphere, Vector3.up).normalized;
            float distance = Mathf.Sqrt(f.site.SqrDistance(origin));
            f.priority = 1 / (1 + distance / 120);
            var mesh = skin.GetComponent<MeshFilter>().sharedMesh;
            if (mesh && mesh.isReadable && mesh.vertexCount <= 60000)
            {
                f.close = distance < 145 && mesh.vertexCount < 4000;
                f.concrete = building.innerMaterial;
                int depth = f.close ? (f.site.size.y > 45 ? 5 : 4) : distance < 330 ? 3 : distance < 650 ? 2 : 1;
                // Large meshes still break up, with fewer runtime cuts.
                if (mesh.vertexCount > 12000) depth = Mathf.Min(depth, 2);
                f.CutRenderer(skin, depth, false);
            }
            if (f.chunks.Count == 0)
                f.AddShell(skin, f.away * Mathf.Lerp(1.5f, 8, severity) + Vector3.up * 1.5f,
                    Vector3.Cross(Vector3.up, f.away) * Mathf.Lerp(.35f, 1.2f, severity));
            else
                skin.enabled = false;

            if (f.close) f.Glass();
            if (building.details && building.details.enabled)
            {
                var trim = building.details.GetComponent<MeshFilter>().sharedMesh;
                if (f.close && trim && trim.isReadable && trim.vertexCount < 12000)
                    f.CutRenderer(building.details, 2, true);
                building.details.enabled = false;
            }
            foreach (var chunk in f.chunks) CedarRally.StructuralReplication.Section(building, chunk.piece);
            f.ReleaseReady();
        }

        public static void DropSpan(MeshRenderer skin)
        {
            var f = skin.gameObject.AddComponent<SummitFracture>();
            f.site = skin.bounds;
            f.priority = .45f;
            Vector3 axis = f.site.size.x > f.site.size.z ? Vector3.right : Vector3.forward;
            f.AddShell(skin, Vector3.zero, axis * .3f);
            foreach (var chunk in f.chunks) CedarRally.StructuralReplication.Section(skin.GetComponent<Skywalk>(), chunk.piece);
            f.ReleaseReady();
        }

        void AddShell(MeshRenderer skin, Vector3 velocity, Vector3 spin)
        {
            var mesh = skin.GetComponent<MeshFilter>().sharedMesh;
            if (!mesh) return;
            var go = new GameObject("Toppled shell");
            go.transform.SetParent(skin.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = skin.sharedMaterials;
            var piece = AddPiece(go, mesh.bounds, PieceKind.Slab);
            chunks.Add(new Chunk { piece = piece, velocity = velocity, spin = spin, surface = mesh.bounds.center });
            skin.enabled = false;
        }

        static Piece AddPiece(GameObject go, Bounds box, PieceKind kind)
        {
            var collider = go.AddComponent<BoxCollider>();
            collider.center = box.center;
            // Leave a gap between physical proxies where adjacent render meshes touch.
            collider.size = Vector3.Max(box.size * .9f, Vector3.one * .18f);
            collider.enabled = false;
            var piece = go.AddComponent<Piece>();
            piece.kind = kind;
            return piece;
        }

        void CutRenderer(MeshRenderer renderer, int depth, bool trim)
        {
            palette = renderer.sharedMaterials;
            if (palette.Length == 0) return;
            var src = new CutSource(renderer.GetComponent<MeshFilter>().sharedMesh, renderer.localToWorldMatrix);
            var faces = new List<CutPolygon>();
            for (int m = 0; m < src.submeshes.Length; m++)
                for (int i = 0; i < src.submeshes[m].Length; i += 3)
                {
                    var face = src.Triangle(m, i);
                    face.normal.Normalize();
                    if (face.normal != Vector3.zero) faces.Add(face);
                }
            Split(faces, depth, trim);
        }

        void Split(List<CutPolygon> faces, int depth, bool trim)
        {
            if (faces.Count == 0) return;
            var box = new Bounds(faces[0].v[0].p, Vector3.zero);
            foreach (var face in faces)
                foreach (var vertex in face.v) box.Encapsulate(vertex.p);
            if (depth > 0 && box.size.magnitude > 2)
            {
                var s = box.size;
                var axis = s.y > Mathf.Max(s.x, s.z) ? Vector3.up : s.x > s.z ? Vector3.right : Vector3.forward;
                axis += Random.insideUnitSphere * .12f;
                float plane = Vector3.Dot(axis, box.center + Vector3.Scale(box.extents, Random.insideUnitSphere) * .32f);
                var left = new List<CutPolygon>();
                var right = new List<CutPolygon>();
                foreach (var face in faces)
                {
                    bool lo = false, hi = false;
                    foreach (var v in face.v)
                    {
                        if (Vector3.Dot(v.p, axis) < plane) lo = true;
                        else hi = true;
                    }
                    if (!lo) right.Add(face);
                    else if (!hi) left.Add(face);
                    else
                    {
                        var a = face.Clip(axis, plane, true);
                        var b = face.Clip(axis, plane, false);
                        if (a != null) left.Add(a);
                        if (b != null) right.Add(b);
                    }
                }
                Split(left, depth - 1, trim);
                Split(right, depth - 1, trim);
                return;
            }

            var cut = new CutMesh();
            float roof = 0, area = 0, largest = -1;
            Vector3 surface = Vector3.zero;
            foreach (var face in faces)
            {
                float size = face.Area();
                area += size;
                // A convex clipped face contains the mean of its vertices.
                if (size > largest)
                {
                    largest = size;
                    surface = Vector3.zero;
                    foreach (var vertex in face.v) surface += vertex.p - box.center;
                    surface /= face.v.Count;
                }
                if (face.normal.y > .65f) roof += size;
                for (int i = 0; i < face.v.Count; i++)
                {
                    var v = face.v[i];
                    v.p -= box.center;
                    face.v[i] = v;
                }
                if (close && !trim && concrete) cut.Prism(face, -face.normal * .32f);
                else cut.Face(face.v, face.normal, face.material);
            }
            var materials = new List<Material>();
            foreach (int index in cut.tris.Keys)
                materials.Add(index < 0 ? concrete : palette[Mathf.Min(index, palette.Length - 1)]);
            bool roofing = roof > area * .6f;
            var go = new GameObject(trim ? "Window trim" : roofing ? "Roof fracture" : "Facade fracture");
            go.transform.position = box.center;
            go.transform.SetParent(transform, true);
            var mesh = cut.ToMesh(go.name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials.ToArray();
            var piece = AddPiece(go, new Bounds(Vector3.zero, box.size),
                roofing ? PieceKind.Slab : PieceKind.Facade);
            piece.ownsMesh = true;

            float speed = (trim ? 22 : roofing ? 13 : 12) * (.25f + power) * Random.Range(.8f, 1.2f)
                / (1 + Mathf.Sqrt(area) * .04f);
            var radial = Vector3.ProjectOnPlane(box.center - site.center, Vector3.up).normalized;
            float exposure = Mathf.Clamp01(.5f + Vector3.Dot(box.center - site.center, away)
                / Mathf.Max(1, site.extents.x + site.extents.z));
            float height = Mathf.InverseLerp(site.min.y, site.max.y, box.center.y);
            chunks.Add(new Chunk {
                piece = piece, trim = trim, surface = surface,
                velocity = (away * .82f + radial * .37f + Random.insideUnitSphere * .2f
                    + Vector3.up * Random.Range(.16f, .46f)) * speed,
                spin = Vector3.Cross(Vector3.up, away) * (speed * .13f)
                    + Random.insideUnitSphere * (speed * .12f),
                releaseAt = .24f * exposure + .14f * height,
                burns = close && !trim && Random.value < .12f
            });
        }

        static ParticleSystem glass;
        Material glassMaterial;

        void Glass()
        {
            if (!glass)
            {
                var go = new GameObject("Summit glazing");
                go.transform.SetParent(transform, false);
                glass = go.AddComponent<ParticleSystem>();
                var main = glass.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 1800;
                main.startSize3D = main.startRotation3D = true;
                main.gravityModifier = 1;
                var emission = glass.emission;
                emission.enabled = false;
                var shape = glass.shape;
                shape.enabled = false;
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                glassMaterial = new Material(Shader.Find("Alliant/VertexColor"));
                r.sharedMaterial = glassMaterial;
            }
            foreach (var chunk in chunks)
            {
                var at = chunk.piece.transform.position;
                var normal = Vector3.ProjectOnPlane(at - site.center, Vector3.up).normalized;
                for (int i = 0; i < 6; i++)
                {
                    var v = (normal + away * .4f + Random.insideUnitSphere * .6f) * Random.Range(12f, 36f);
                    v.y = Random.Range(2f, 10f);
                    float flight = (v.y + Mathf.Sqrt(v.y * v.y + 19.62f * Mathf.Max(0, at.y - ground))) / 9.81f;
                    glass.Emit(new ParticleSystem.EmitParams {
                        position = at, velocity = v, startLifetime = flight,
                        startSize3D = new Vector3(1, .07f, .52f) * Random.Range(.12f, .6f),
                        rotation3D = Random.insideUnitSphere * 180,
                        angularVelocity3D = Random.onUnitSphere * 850,
                        startColor = Color.Lerp(new Color(.32f, .64f, .82f), Color.white, Random.value)
                    }, 1);
                }
            }
        }

        void ReleaseReady()
        {
            if (CedarRally.SessionManager.IsReplica) return;
            foreach (var chunk in chunks)
            {
                var piece = chunk.piece;
                if (!piece || piece.SummitDebris || age < chunk.releaseAt) continue;
                piece.Box.enabled = true;
                piece.ReleaseSummit(chunk.velocity, chunk.spin, priority * (chunk.trim ? .25f : 1));
            }
        }

        void Update()
        {
            age += Time.deltaTime;
            if (age <= .4f || age - Time.deltaTime <= .4f) ReleaseReady();
            if (age < trailTime) return;
            trailTime = age + .1f;
            foreach (var chunk in chunks)
                if (chunk.burns && chunk.piece && chunk.piece.Body && !chunk.piece.Body.IsSleeping())
                    SummitAftermath.Trail(chunk.piece.transform.position);
            enabled = age < 4;
        }

        void OnDestroy()
        {
            if (glassMaterial) Destroy(glassMaterial);
        }
    }
}
