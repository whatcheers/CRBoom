using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Real rooms for the detailed landmarks. Their skin stays as it is, since it is already open behind the glass; only the glass
    /// gets the clear material. The rooms and the frames' inner sides go in the interior, and the baked walls are open behind the glass.
    /// </summary>
    public static partial class RealRooms
    {
        class LandmarkStats { public string name; public int panes, hidden, rooms, shallow, noRoom; public float noRoomArea, windowArea; public long tris; public double seconds; }

        static List<BuildingInterior> ApplyLandmarks(WindowCompare.Entry[] entries, Material glass, Material inside, MeshStore store)
        {
            var made = new List<BuildingInterior>(); var done = new List<LandmarkStats>();
            why.Clear();
            int total = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Count(b => b.core);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var group in entries.GroupBy(e => e.building).Where(g => g.Key.core))
            {
                var st = new LandmarkStats { name = group.Key.name };
                var b = new Builder { b = group.Key, glass = glass, inside = inside, store = store };
                var t = System.Diagnostics.Stopwatch.StartNew();
                try { var i = b.RunLandmark(group.ToArray(), st); if (i) { made.Add(i); done.Add(st); st.tris = (i.roomStart.Last() + i.furnitureStart.Last()) / 3; } }
                catch (System.Exception x) { Debug.LogError($"Landmark rooms: {group.Key.name} failed: {x}"); }
                st.seconds = t.Elapsed.TotalSeconds;
            }
            AssetDatabase.SaveAssets();
            float window = done.Sum(d => d.windowArea), lost = done.Sum(d => d.noRoomArea);
            Debug.Log($"Landmark rooms: {done.Count} landmarks done, {total - done.Count} with no glass, {done.Sum(d => d.panes)} panes opened, {done.Sum(d => d.hidden)} hidden behind wall, {done.Sum(d => d.rooms)} rooms ({done.Sum(d => d.shallow)} shallow), "
                + $"{done.Sum(d => d.noRoom)} openings with no room ({(window > 0 ? lost / window : 0):P1} of the window area), {done.Sum(d => d.tris)} interior triangles, {clock.Elapsed.TotalSeconds:F1} s. "
                + $"Each: {string.Join(", ", done.Select(d => $"{d.name} {d.panes}/{d.rooms} ({d.seconds:F1} s)"))}. Shallow because: {string.Join(", ", why.OrderByDescending(w => w.Value).Select(w => w.Key + " " + w.Value))}");
            return made;
        }

        /// <summary>Cuts every landmark up without and with openings behind its glass: the pieces must be the same.</summary>
        static void CheckLandmarks(WindowCompare.Entry[] entries)
        {
            int n = 0, diffs = 0, plain = 0, opened = 0, badPlain = 0, badOpened = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var b in entries.Select(e => e.building).Distinct().Where(b => b.core && b.interior))
            {
                n++;
                int glass = b.GlassIndex();
                BuildingCutter Cutter(int g)
                {
                    var skin = new CutSource(b.GetComponent<MeshFilter>().sharedMesh, b.transform.localToWorldMatrix, true);
                    return new BuildingCutter(new CutSource(b.core, Matrix4x4.identity), skin, b.ground, b.coreBottom, new CutSource(b.footprint, Matrix4x4.identity), b.maxPieces, g);
                }
                try
                {
                    var t = System.Diagnostics.Stopwatch.StartNew();
                    var a = Cutter(-1); var c = Cutter(glass);
                    int Bad(BuildingCutter k) => k.Pieces.Count(p => p.restsOn.Any(j => j < 0));
                    plain += a.Pieces.Count; opened += c.Pieces.Count; badPlain += Bad(a); badOpened += Bad(c);
                    var diff = Differences(a, c);
                    if (Bad(c) > Bad(a)) diff.Add($"{Bad(c)} on nothing against {Bad(a)}");
                    if (diff.Count > 0) { diffs++; Debug.LogWarning($"Check landmarks: {b.name} differs: {string.Join("; ", diff.Take(5))}"); }
                    Debug.Log($"Check landmarks: {b.name} {a.Pieces.Count} pieces, glass material {glass}, {t.Elapsed.TotalSeconds:F1} s");
                }
                catch (System.Exception x) { diffs++; Debug.LogWarning($"Check landmarks: {b.name}: {x.Message}"); }
            }
            Debug.Log($"Check landmarks: {n} landmarks, {plain} pieces without openings, {opened} with, on nothing {badPlain} and {badOpened}, {diffs} landmarks differ, {clock.Elapsed.TotalSeconds:F1} s");
        }

        /// <summary>What differs between two cuts of the same building: number, place, size and supports of the pieces.</summary>
        public static List<string> Differences(BuildingCutter a, BuildingCutter b)
        {
            var diff = new List<string>();
            if (a.Pieces.Count != b.Pieces.Count) { diff.Add($"{a.Pieces.Count} pieces against {b.Pieces.Count}"); return diff; }
            for (int i = 0; i < a.Pieces.Count; i++)
            {
                CutPiece p = a.Pieces[i], q = b.Pieces[i];
                if (p.kind != q.kind || p.floor != q.floor || p.minSupport != q.minSupport || p.anchored != q.anchored || (p.center - q.center).sqrMagnitude > 1e-6f || (p.size - q.size).sqrMagnitude > 1e-6f || !p.restsOn.SequenceEqual(q.restsOn))
                    diff.Add($"piece {i} ({p.kind})");
            }
            return diff;
        }

        partial class Builder
        {
            // The part of a landmark that needs no scene: what is read, the panes, the rooms
            public bool Plan(CutSource skin, string[] names, string landmark)
            {
                for (int s = 0; s < skin.submeshes.Length; s++)
                {
                    bool glassy = names[s].StartsWith("Detailed_Glass");
                    for (int i = 0; i < skin.submeshes[s].Length; i += 3)
                    {
                        var t = skin.Triangle(s, i);
                        if (t.normal.magnitude < 1e-7f) continue;
                        t.normal.Normalize();
                        if (glassy) { panes.Add(t); continue; }
                        if (Mathf.Abs(t.normal.y) >= .1f) { rest.Add(t); if (t.normal.y > 0) roofs.Add(t); continue; }
                        PlaneOf(t.normal, Vector3.Dot(t.v[0].p, t.normal)).polys.Add(t);
                    }
                }
                Panes();
                if (planes.All(p => p.open.Count == 0)) return false;
                if (landmark.Contains("Parking") || landmark.Contains("Garage")) foreach (var p in planes) foreach (var o in p.open) o.deck = true;
                PlaceRooms();
                return true;
            }

            public BuildingInterior RunLandmark(WindowCompare.Entry[] entries, LandmarkStats st)
            {
                var main = b.GetComponent<MeshRenderer>();
                var own = entries.FirstOrDefault(e => e.renderer == main);
                var mesh = own != null ? own.oldMesh : main.GetComponent<MeshFilter>().sharedMesh;           // the real skin, not the one with fake rooms
                var mats = own != null ? own.oldMaterials : main.sharedMaterials;
                int m0 = modelled, h0 = hidden, r0 = roomCount, s0 = shallow;
                if (!Plan(new CutSource(mesh, main.transform.localToWorldMatrix), mats.Select(m => m.name).ToArray(), b.name)) return null;
                st.panes = modelled - m0; st.hidden = hidden - h0; st.rooms = roomCount - r0; st.shallow = shallow - s0;
                main.GetComponent<MeshFilter>().sharedMesh = mesh;
                main.sharedMaterials = mats.Select(m => m.name.StartsWith("Detailed_Glass") ? glass : m).ToArray();
                Compare(own, main, mesh);
                Furnish(out var shell, out var things, out var a, out var c, st);
                return Assemble(shell, things, a, c);
            }

            // Like Furnish, but the inner sides of every opening go with the rooms behind it
            public void Furnish(out Soft shell, out Soft things, out List<int> a, out List<int> c, LandmarkStats st)
            {
                shell = new Soft(); things = new Soft(); a = new List<int>(); c = new List<int>();
                var reveals = rooms.Select(_ => new List<(Opening o, int side, float from, float to)>()).ToList();
                foreach (var plane in planes)
                    foreach (var o in plane.open)
                    {
                        float area = (o.s1 - o.s0) * (o.y1 - o.y0), covered = 0;
                        var behind = new List<(int room, Rect face)>();
                        for (int i = 0; i < rooms.Count; i++)
                        {
                            if (!Behind(rooms[i], o, out var f)) continue;
                            float over = Mathf.Max(0, Mathf.Min(f.xMax, o.s1) - Mathf.Max(f.xMin, o.s0)) * Mathf.Max(0, Mathf.Min(f.yMax, o.y1) - Mathf.Max(f.yMin, o.y0));
                            if (over <= 0) continue;
                            behind.Add((i, f)); covered += over;
                        }
                        if (covered < area * .5f) { st.noRoom++; st.noRoomArea += area; }
                        st.windowArea += area;
                        if (behind.Count == 0)                                    // no room stands there: the nearest one gets it
                        {
                            Vector3 mid = plane.At((o.s0 + o.s1) / 2, (o.y0 + o.y1) / 2, 0);
                            int near = Enumerable.Range(0, rooms.Count).OrderBy(i => (rooms[i].At((rooms[i].s0 + rooms[i].s1) / 2, (rooms[i].y0 + rooms[i].y1) / 2, rooms[i].depth / 2) - mid).sqrMagnitude).First();
                            for (int side = 0; side < 4; side++) reveals[near].Add((o, side, side < 2 ? o.y0 : o.s0, side < 2 ? o.y1 : o.s1));
                            continue;
                        }
                        // Each side is cut where the rooms behind it end, and every piece goes with the room nearest to it
                        for (int side = 0; side < 4; side++)
                        {
                            bool vertical = side < 2;
                            float lo = vertical ? o.y0 : o.s0, hi = vertical ? o.y1 : o.s1, at = side == 0 ? o.s0 : side == 1 ? o.s1 : side == 2 ? o.y0 : o.y1;
                            var cuts = new List<float> { lo, hi };
                            foreach (var (_, f) in behind) foreach (float x in vertical ? new[] { f.yMin, f.yMax } : new[] { f.xMin, f.xMax }) if (x > lo + .05f && x < hi - .05f) cuts.Add(x);
                            cuts.Sort();
                            for (int k = 0; k + 1 < cuts.Count; k++)
                            {
                                if (cuts[k + 1] - cuts[k] < .02f) continue;
                                var pt = vertical ? new Vector2(at, (cuts[k] + cuts[k + 1]) / 2) : new Vector2((cuts[k] + cuts[k + 1]) / 2, at);
                                int owner = behind.OrderBy(r => new Vector2(Mathf.Max(r.face.xMin - pt.x, 0, pt.x - r.face.xMax), Mathf.Max(r.face.yMin - pt.y, 0, pt.y - r.face.yMax)).sqrMagnitude).First().room;
                                reveals[owner].Add((o, side, cuts[k], cuts[k + 1]));
                            }
                        }
                    }
                for (int i = 0; i < rooms.Count; i++)
                {
                    a.Add(shell.t.Count); c.Add(things.t.Count);
                    Build(rooms[i], shell, things);
                    foreach (var (o, side, from, to) in reveals[i]) Reveal(o, side, from, to, shell);
                }
                // Whatever an opening shows that is no room gets a plain wall, as downtown
                foreach (var plane in planes)
                    foreach (var o in plane.open)
                    {
                        float d = Front(o) + .01f;
                        CutVertex V(float s, float y) => new CutVertex { p = plane.At(s, y, d), a = new Vector2(.5f, 0) };
                        var wall = new CutPolygon { normal = plane.n, v = new List<CutVertex> { V(o.s0, o.y0), V(o.s1, o.y0), V(o.s1, o.y1), V(o.s0, o.y1) } };
                        var seen = new Plane { n = plane.n, along = plane.along, off = plane.off };
                        foreach (var r in rooms) if (Behind(r, o, out var f)) seen.open.Add(new Opening { s0 = f.xMin - .02f, s1 = f.xMax + .02f, y0 = f.yMin - .02f, y1 = f.yMax + .02f });
                        foreach (var p in Cut(wall, seen)) shell.Face(p.v, p.normal, new Color(.42f, .40f, .37f), 0, 1);
                    }
                a.Add(shell.t.Count); c.Add(things.t.Count);
            }

            // One inner side of an opening (0 left, 1 right, 2 bottom, 3 top) between two heights or two places along the wall, from the glass to the front of the room
            static void Reveal(Opening o, int side, float from, float to, Soft shell)
            {
                var p = o.plane;
                CutVertex V(float s, float y, float d) => new CutVertex { p = p.At(s, y, d), a = new Vector2(.5f, 0) };
                float d0 = Mathf.Max(0, o.glass), d1 = Front(o);
                float s = side == 0 ? o.s0 : o.s1, y = side == 2 ? o.y0 : o.y1;
                var quad = side < 2 ? new[] { V(s, from, d0), V(s, to, d0), V(s, to, d1), V(s, from, d1) } : new[] { V(from, y, d0), V(to, y, d0), V(to, y, d1), V(from, y, d1) };
                shell.Face(quad, side == 0 ? p.along : side == 1 ? -p.along : side == 2 ? Vector3.up : Vector3.down, new Color(.42f, .40f, .37f), 0, 1);
            }
        }
    }
}
