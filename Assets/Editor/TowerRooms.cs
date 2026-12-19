using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Real windows for the Alliant Tower: panels with open windows and clear glass, and a furnished room behind each window.
    /// The rooms hang on the slabs, so they fall with them. While a floor is whole, one merged mesh draws all its rooms.
    /// </summary>
    public static partial class RealRooms
    {
        const string TowerName = "Alliant Tower (breakable)";
        const float CornerWish = 4.7f, LongDepth = 4.4f, LobbyDepth = 6f, EndDepth = 4.8f, MaxRoomWidth = 16;
        const int FurnitureTries = 20;

        class Panel { public Piece piece; public PieceMeshes shape; public Vector3 n; public float off, d, w, h, s0, bottom; public int floor; }

        class Corner { public Run end; public float cut, depth, shift, at; }

        class Run
        {
            public Face face; public List<Panel> panels = new List<Panel>(); public List<float> bounds = new List<float>();
            public float s0, s1, lo, hi;                                          // lo, hi: what the corner rooms leave to rooms on an end face
            public Corner[] corners = new Corner[2];
        }

        class Face { public int floor; public Plane plane; public float d; public bool end; public List<Panel> panels = new List<Panel>(); public List<Run> runs = new List<Run>(); }

        static bool Opens(PieceStyle s) => s == PieceStyle.Fins || s == PieceStyle.FinsTop || s == PieceStyle.Collar || s == PieceStyle.Storefront;

        /// <summary>Opens the windows of the tower's facade panels and puts a furnished room behind each. Run after Apply, which makes the glass and the mesh store.</summary>
        public static void ApplyTower(Transform root)
        {
            var graph = Object.FindObjectsByType<StructureGraph>(FindObjectsInactive.Include).FirstOrDefault(g => g.name == TowerName);
            if (!graph) { Debug.LogError($"Tower rooms: no \"{TowerName}\" in the scene"); return; }
            if (!graph.gameObject.activeInHierarchy) Debug.LogWarning("Tower rooms: the tower is disabled, its rooms are made anyway");
            var pieces = graph.pieces.Where(p => p).ToArray();
            if (pieces.Length < graph.pieces.Length) Debug.LogWarning($"Tower rooms: the tower is incomplete, {graph.pieces.Length - pieces.Length} of its pieces are missing");
            if (!pieces.Any(p => p.kind == PieceKind.Facade) || !pieces.Any(p => p.kind == PieceKind.Slab)) { Debug.LogError("Tower rooms: the tower has no facade or no slabs, nothing done"); return; }
            if (!glassMat) glassMat = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Glass.mat");
            if (!insideMat) insideMat = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Interior.mat");
            if (!meshStore) meshStore = AssetDatabase.LoadAssetAtPath<MeshStore>(Folder + "/Rooms.asset");
            if (!glassMat || !insideMat || !meshStore) { Debug.LogError("Tower rooms: the glass, interior material or mesh store from Apply is missing"); return; }
            if (Mathf.Abs(graph.transform.lossyScale.x - 1) > .01f || Mathf.Abs(graph.transform.lossyScale.y - 1) > .01f) { Debug.LogError("Tower rooms: the tower is scaled, which this does not handle"); return; }

            // ---- open windows in the panels
            var cache = new Dictionary<string, (Mesh mesh, PieceMeshes shape)>();
            var panels = new List<Panel>();
            int panes = 0, clipped = 0;
            foreach (var p in pieces)
            {
                if (p.kind != PieceKind.Facade || !p.TryGetComponent(out MeshFilter mf) || !p.TryGetComponent(out MeshRenderer mr) || !mf.sharedMesh) continue;
                var old = mf.sharedMesh;
                var bits = old.name.Split(' ');
                if (old.subMeshCount > 1 || bits.Length != 2 || !System.Enum.TryParse(bits[0], out PieceStyle style) || !Opens(style)) continue;
                var dims = bits[1].Split('x');
                Vector3 size = old.bounds.size, named = new Vector3(-1, -1, -1);
                if (dims.Length == 3)
                {
                    float.TryParse(dims[0], NumberStyles.Float, CultureInfo.InvariantCulture, out named.x);
                    float.TryParse(dims[1], NumberStyles.Float, CultureInfo.InvariantCulture, out named.y);
                    float.TryParse(dims[2], NumberStyles.Float, CultureInfo.InvariantCulture, out named.z);
                }
                if (Mathf.Abs(named.x - size.x) > .02f || Mathf.Abs(named.y - size.y) > .02f || Mathf.Abs(named.z - size.z) > .02f)
                {
                    clipped++;
                    Debug.Log($"Tower rooms: {p.name} on floor {p.floor} was clipped ({old.name} is {size.x:0.00}x{size.y:0.00}x{size.z:0.00}), left as it is");
                    continue;
                }
                if (!cache.TryGetValue(old.name, out var made))
                {
                    var shape = new PieceMeshes(style, size, true);
                    var mesh = shape.ToMesh(old.name + " open");
                    AssetDatabase.AddObjectToAsset(mesh, meshStore);
                    cache[old.name] = made = (mesh, shape);
                }
                mf.sharedMesh = made.mesh;
                mr.sharedMaterials = new[] { mr.sharedMaterial, glassMat };
                Vector3 n = p.transform.forward; n.y = 0; n.Normalize();
                Vector3 along = new Vector3(n.z, 0, -n.x), pos = p.transform.position;
                if (Vector3.Dot(along, p.transform.right) < .99f) Debug.LogWarning($"Tower rooms: {p.name} on floor {p.floor} is not upright");
                panels.Add(new Panel { piece = p, shape = made.shape, n = n, d = size.z, w = size.x, h = size.y, off = Vector3.Dot(pos, n) + size.z / 2, s0 = Vector3.Dot(pos, along) - size.x / 2, bottom = pos.y - size.y / 2, floor = p.floor });
                panes += made.shape.windows.Count;
            }

            var rooms = PlanRooms(panels, out var windows, out var builders, out var slack, out int uncovered, out int overlaps);
            int inCores = 0;
            foreach (var core in pieces.Where(p => p.kind == PieceKind.Core && p.TryGetComponent(out MeshFilter _)))
            {
                var local = core.GetComponent<MeshFilter>().sharedMesh.bounds;
                local.Expand(-.1f);
                foreach (var r in rooms)
                {
                    var c = Corners(r).Select(core.transform.InverseTransformPoint).ToArray();
                    var span = new Bounds(c[0], Vector3.zero);
                    foreach (var q in c) span.Encapsulate(q);
                    if (span.Intersects(local)) inCores++;
                }
            }

            // ---- furniture, kept clear of the columns
            var columns = pieces.Where(p => p.kind == PieceKind.Column && p.GetComponent<MeshRenderer>()).GroupBy(p => p.floor)
                .ToDictionary(g => g.Key, g => g.Select(p => p.GetComponent<MeshRenderer>().bounds).ToList());
            var made2 = new List<(Room room, Builder.Soft shell, Builder.Soft things)>();
            int clashing = 0;
            foreach (var r in rooms)
            {
                var shell = new Builder.Soft(); var things = new Builder.Soft();
                if (Furnish(r, builders[r.floor], columns.TryGetValue(r.floor, out var all) ? all : null, shell, things)) clashing++;
                made2.Add((r, shell, things));
            }

            // ---- hang the rooms on the slabs, and one merged interior on each floor's group
            var slabs = pieces.Where(p => p.kind == PieceKind.Slab && p.GetComponent<BoxCollider>()).GroupBy(p => p.floor).ToDictionary(g => g.Key, g => g.ToList());
            var onSlab = new Dictionary<Piece, (Builder.Soft shell, Builder.Soft things)>();
            var groups = new Dictionary<FloorMesh, Group>();
            int noSlab = 0, noFloor = 0;
            foreach (var (room, shell, things) in made2)
            {
                int owner = room.floor == 1 ? 1 : room.floor - 1;
                Vector3 mid = room.At((room.s0 + room.s1) / 2, room.y0, room.depth / 2);
                Piece slab = null; float near = float.MaxValue;
                foreach (var s in slabs.TryGetValue(owner, out var list) ? list : new List<Piece>())
                {
                    var box = s.GetComponent<BoxCollider>();
                    Vector3 l = s.transform.InverseTransformPoint(mid) - box.center;
                    float dx = Mathf.Max(0, Mathf.Abs(l.x) - box.size.x / 2), dz = Mathf.Max(0, Mathf.Abs(l.z) - box.size.z / 2), score = (dx * dx + dz * dz) * 1000 + l.x * l.x + l.z * l.z;
                    if (score < near) { near = score; slab = s; }
                }
                if (!slab) { noSlab++; continue; }
                if (!onSlab.TryGetValue(slab, out var own)) onSlab[slab] = own = (new Builder.Soft(), new Builder.Soft());
                Append(own.shell, shell); Append(own.things, things);
                var fm = slab.GetComponentInParent<FloorMesh>();
                if (!fm) continue;
                if (!groups.TryGetValue(fm, out var g)) groups[fm] = g = new Group();
                g.starts.Add(g.shell.t.Count); g.thingStarts.Add(g.things.t.Count);
                g.at.Add(mid);
                Append(g.shell, shell); Append(g.things, things);
            }
            var hung = new Dictionary<Piece, GameObject[]>();
            foreach (var pair in onSlab)
            {
                var slab = pair.Key;
                var parts = new[] { Part(pair.Value.shell, "Rooms", slab.transform, slab.transform, false), Part(pair.Value.things, "Furniture", slab.transform, slab.transform, false) };
                hung[slab] = parts.Select(r => r.gameObject).ToArray();
                if (!slab.GetComponentInParent<FloorMesh>()) { noFloor++; foreach (var r in parts) r.gameObject.SetActive(true); }   // nothing would ever show them otherwise
            }
            var interiors = new List<BuildingInterior>();
            long tris = 0;
            foreach (var pair in groups)
            {
                var fm = pair.Key; var g = pair.Value;
                var go = new GameObject("Interior");
                go.transform.SetParent(fm.transform, false);
                var interior = go.AddComponent<BuildingInterior>();
                g.starts.Add(g.shell.t.Count); g.thingStarts.Add(g.things.t.Count);
                interior.rooms = Part(g.shell, "Rooms", go.transform, go.transform, true);
                interior.furniture = Part(g.things, "Furniture", go.transform, go.transform, true);
                interior.roomStart = g.starts.ToArray(); interior.furnitureStart = g.thingStarts.ToArray(); interior.at = g.at.ToArray();
                interior.baked = hung.Where(h => h.Key.GetComponentInParent<FloorMesh>() == fm).SelectMany(h => h.Value).ToArray();
                fm.interior = interior;
                interiors.Add(interior);
                tris += (g.shell.t.Count + g.things.t.Count) / 3;
            }
            var view = root.GetComponent<RoomView>();
            if (!view) view = root.gameObject.AddComponent<RoomView>();
            view.all = (view.all ?? new BuildingInterior[0]).Concat(interiors).ToArray();
            AssetDatabase.SaveAssets();

            Debug.Log($"Tower rooms: {panels.Count} panels swapped ({clipped} clipped ones left), {panes} panes, {rooms.Count} rooms ({clashing} with furniture still touching a column), {tris} interior triangles, {uncovered} window openings with no room, {overlaps} room pairs that overlap, {noFloor} slabs with rooms but no FloorMesh, {inCores} rooms in a core, {noSlab} rooms with no slab");
            if (uncovered > 0) Debug.LogError($"Tower rooms: {uncovered} window openings are not covered by any room");
            if (overlaps > 0) Debug.LogError($"Tower rooms: {overlaps} pairs of rooms overlap");
            if (noFloor > 0) Debug.LogError($"Tower rooms: {noFloor} slabs with rooms are not under a FloorMesh, so their rooms show from the start");
            if (inCores > 0) Debug.LogError($"Tower rooms: {inCores} rooms reach into a core");
            if (noSlab > 0) Debug.LogError($"Tower rooms: {noSlab} rooms have no slab to hang on and were dropped");
        }

        /// <summary>Faces, runs of touching panels, window openings and the rooms behind them. Plain geometry, nothing from the scene.</summary>
        static List<Room> PlanRooms(List<Panel> panels, out List<Opening> windows, out Dictionary<int, Builder> builders, out Dictionary<Room, Vector2> slack, out int uncovered, out int overlaps)
        {
            // ---- faces, runs of touching panels, and window openings
            var faces = new List<Face>();
            foreach (var pn in panels)
            {
                var face = faces.Find(q => q.floor == pn.floor && Vector3.Dot(q.plane.n, pn.n) > .9995f && Mathf.Abs(q.plane.off - pn.off) < .03f);
                if (face == null) faces.Add(face = new Face { floor = pn.floor, d = pn.d, plane = new Plane { n = pn.n, off = pn.off, along = new Vector3(pn.n.z, 0, -pn.n.x).normalized } });
                face.panels.Add(pn);
            }
            windows = new List<Opening>();
            foreach (var floorFaces in faces.GroupBy(f => f.floor))
            {
                var longest = floorFaces.OrderByDescending(f => f.panels.Sum(q => q.w)).First();
                foreach (var f in floorFaces)
                {
                    f.end = Mathf.Abs(Vector3.Dot(f.plane.along, longest.plane.along)) < .5f;
                    Run run = null;
                    foreach (var q in f.panels.OrderBy(q => q.s0))
                    {
                        if (run == null || q.s0 - run.s1 > .05f) f.runs.Add(run = new Run { face = f, s0 = q.s0 });
                        run.panels.Add(q);
                        run.s1 = q.s0 + q.w;
                        foreach (var v in q.shape.windows)
                        {
                            var o = new Opening { plane = f.plane, s0 = q.s0 + v.x, s1 = q.s0 + v.y, y0 = q.bottom + v.z, y1 = q.bottom + v.w, glass = q.d + .01f - Inset };
                            f.plane.open.Add(o); windows.Add(o);
                        }
                    }
                    foreach (var r in f.runs)
                    {
                        r.lo = r.s0; r.hi = r.s1;
                        foreach (float x in r.panels.SelectMany(q => q.shape.bays.Select(b => q.s0 + b)).OrderBy(x => x))
                            if (r.bounds.Count == 0 || x > r.bounds[r.bounds.Count - 1] + .03f) r.bounds.Add(x);
                    }
                }
                // Rooms on the long faces own the corners
                foreach (var f in floorFaces.Where(f => !f.end))
                    foreach (var r in f.runs)
                        for (int side = 0; side < 2; side++)
                        {
                            var c = FindCorner(f, r, side == 1, floorFaces);
                            if (c == null) continue;
                            r.corners[side] = c;
                            if (c.at < (c.end.s0 + c.end.s1) / 2) c.end.lo = Mathf.Max(c.end.lo, c.cut); else c.end.hi = Mathf.Min(c.end.hi, c.cut);
                        }
            }

            // ---- rooms
            var rooms = new List<Room>();
            var hiddenBy = slack = new Dictionary<Room, Vector2>();                          // a corner room starts inside the end wall, which hides the window's last bit
            builders = new Dictionary<int, Builder>();
            var bottoms = panels.GroupBy(q => q.floor).ToDictionary(g => g.Key, g => g.Min(q => q.bottom));
            foreach (var f in faces)
            {
                if (!builders.TryGetValue(f.floor, out var fb)) builders[f.floor] = fb = new Builder();
                fb.planes.Add(f.plane);
                float y0 = bottoms[f.floor] + (f.floor == 1 ? .05f : .01f);
                float y1 = bottoms[f.floor] + TowerLayout.BaseY(f.floor + 1) - TowerLayout.BaseY(f.floor) - TowerLayout.SlabThickness - .01f;
                foreach (var r in f.runs)
                {
                    var rnd = new System.Random(f.floor * 7919 + Mathf.RoundToInt(f.plane.off * 10) * 31 + Mathf.RoundToInt(r.s0 * 10));
                    List<float> b = r.bounds;
                    if (f.end) { b = b.Where(x => x >= r.lo - .02f && x <= r.hi + .02f).ToList(); if (b.Count < 2) continue; }
                    for (int i = 0; i < b.Count - 1;)
                    {
                        int k = Mathf.Min(f.floor == 1 ? 1 : rnd.Next(1, 4), b.Count - 1 - i);
                        while (k > 1 && b[i + k] - b[i] > MaxRoomWidth) k--;
                        var room = new Room { plane = f.plane, s0 = b[i], s1 = b[i + k], y0 = y0, y1 = y1, front = f.d + .01f, floor = f.floor, lobby = f.floor == 1, depth = f.end ? EndDepth : f.floor == 1 ? LobbyDepth : LongDepth };
                        var hidden = Vector2.zero;
                        if (!f.end)
                        {
                            if (i == 0 && r.corners[0] != null) { room.s0 += hidden.x = r.corners[0].shift; room.depth = Mathf.Max(room.depth, r.corners[0].depth); }
                            if (i + k == b.Count - 1 && r.corners[1] != null) { room.s1 -= hidden.y = r.corners[1].shift; room.depth = Mathf.Max(room.depth, r.corners[1].depth); }
                        }
                        hiddenBy[room] = hidden;
                        room.seed = Mathf.Abs((Mathf.RoundToInt(room.s0 * 10) * 73856 ^ Mathf.RoundToInt(room.y0 * 10) * 19349 ^ Mathf.RoundToInt(room.plane.off * 10) * 8349) % 100003);
                        rooms.Add(room);
                        i += k;
                    }
                }
            }

            // ---- checks that the rooms and windows fit together
            uncovered = 0; overlaps = 0;
            foreach (var o in windows)
            {
                bool covered = true;
                for (int i = 0; i < 4 && covered; i++)
                    for (int k = 0; k < 2 && covered; k++)
                    {
                        float s = Mathf.Lerp(o.s0 + .15f, o.s1 - .15f, i / 3f), y = Mathf.Lerp(o.y0 + .05f, o.y1 - .05f, k);
                        var inside = o.plane.At(s, y, o.glass + Inset + .05f);       // just behind the window: in a room of its own face, or in a corner room of another
                        covered = rooms.Any(r => r.Holds(inside) || r.plane == o.plane && s > r.s0 - hiddenBy[r].x - .02f && s < r.s1 + hiddenBy[r].y + .02f && y > r.y0 - .03f && y < r.y1 + .03f);
                    }
                if (!covered) uncovered++;
            }
            for (int i = 0; i < rooms.Count; i++)
                for (int k = 0; k < i; k++)
                {
                    Room a = rooms[i], b = rooms[k];
                    if (a.floor == b.floor && !Builder.Apart(a, b, a.plane) && !Builder.Apart(a, b, b.plane)) overlaps++;
                }
            return rooms;
        }

        // Up to FurnitureTries layouts of the furniture, the first one that keeps clear of the columns wins, else the one with fewest hits. True if some still touch.
        static bool Furnish(Room r, Builder fb, List<Bounds> columns, Builder.Soft shell, Builder.Soft things)
        {
            var here = new Bounds(Corners(r)[0], Vector3.zero);
            foreach (var q in Corners(r)) here.Encapsulate(q);
            fb.columns = columns == null ? null : columns.Where(c => c.Intersects(here)).ToList();
            if (fb.columns != null && fb.columns.Count == 0) fb.columns = null;
            int first = r.seed, best = first, fewest = int.MaxValue;
            for (int k = 0; k < (fb.columns == null ? 1 : FurnitureTries); k++)
            {
                r.seed = (first + k * 977) % 100003; fb.clash = 0;
                fb.Build(r, new Builder.Soft(), new Builder.Soft());
                if (fb.clash < fewest) { fewest = fb.clash; best = r.seed; }
                if (fb.clash == 0) break;
            }
            r.seed = best; fb.clash = 0;
            fb.Build(r, shell, things);
            bool touching = fb.clash > 0;
            fb.columns = null;
            return touching;
        }

        class Group { public Builder.Soft shell = new Builder.Soft(), things = new Builder.Soft(); public List<int> starts = new List<int>(), thingStarts = new List<int>(); public List<Vector3> at = new List<Vector3>(); }

        // Where a room on a long face has to end so that the end face's windows look into it, or null when no end face meets this corner
        static Corner FindCorner(Face lf, Run run, bool atEnd, IEnumerable<Face> floorFaces)
        {
            var P = lf.plane;
            Vector3 outer = P.along * (atEnd ? run.s1 : run.s0) + P.n * P.off;
            foreach (var ef in floorFaces.Where(f => f.end))
            {
                var E = ef.plane;
                if (Mathf.Abs(Vector3.Dot(outer, E.n) - E.off) > .06f) continue;
                float s = Vector3.Dot(outer - P.n * lf.d, E.along);              // the inner face of this wall, on the end face
                foreach (var er in ef.runs)
                {
                    if (s < er.s0 - .15f || s > er.s1 + .15f) continue;
                    float front = P.off - (lf.d + .01f), sign = Vector3.Dot(E.along, P.n) > 0 ? 1 : -1, best = float.MaxValue;
                    var c = new Corner { end = er, shift = ef.d + .01f, at = s };
                    foreach (float x in er.bounds)
                    {
                        float depth = front - sign * x;                          // how far in from the long face's room front
                        if (depth > 3 && Mathf.Abs(depth - CornerWish) < best) { best = Mathf.Abs(depth - CornerWish); c.cut = x; c.depth = depth; }
                    }
                    if (best < float.MaxValue) return c;
                }
            }
            return null;
        }

        static Vector3[] Corners(Room r)
        {
            var c = new Vector3[8];
            for (int i = 0; i < 8; i++) c[i] = r.At((i & 1) == 0 ? r.s0 : r.s1, (i & 2) == 0 ? r.y0 : r.y1, (i & 4) == 0 ? 0 : r.depth);
            return c;
        }

        static void Append(Builder.Soft to, Builder.Soft from)
        {
            int at = to.v.Count;
            to.v.AddRange(from.v); to.n.AddRange(from.n); to.c.AddRange(from.c); to.u.AddRange(from.u);
            foreach (int i in from.t) to.t.Add(i + at);
        }

        // A mesh renderer on its own object, in the same state as the downtown interiors
        static MeshRenderer Part(Builder.Soft s, string name, Transform parent, Transform frame, bool active)
        {
            var mesh = s.ToMesh(parent.parent ? parent.parent.name + " " + parent.name + " " + name : parent.name + " " + name, frame);
            AssetDatabase.AddObjectToAsset(mesh, meshStore);
            var child = new GameObject(name);
            child.SetActive(active);
            child.transform.SetParent(parent, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = child.AddComponent<MeshRenderer>();
            r.sharedMaterial = insideMat; r.shadowCastingMode = ShadowCastingMode.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off; r.lightProbeUsage = LightProbeUsage.Off;
            return r;
        }
    }
}
