using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    public static partial class I380Builder
    {
        // Reconstruct station coordinates from the original inputs. Always test the saved
        // colliders, including the cut bridge decks and lowered terrain, never the sources.
        static List<Chain> AuditChains()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            root = scene.GetRootGameObjects().Single(g => g.name == RootName).transform;
            FindFootprint();
            var built = OldDecks(scene).Concat(OldGroundFilters(scene))
                .Select(f => (f, mesh: f.sharedMesh)).ToList();
            try
            {
                RestoreOldDecks(scene);
                RestoreOldGround(scene);
                Physics.SyncTransforms();
                var chains = MakeChains(JsonUtility.FromJson<JWays>(File.ReadAllText(WaysPath)).ways);
                foreach (var c in chains) Heights(c);
                Junctions(chains);
                if (Environment.GetEnvironmentVariable("I380_PROFILE") is string profile)
                {
                    using var file = new StreamWriter(profile);
                    file.WriteLine("chain,k,x,z,y,raw,bridge,tied,valid,hits");
                    foreach (var c in chains)
                        for (int k = 0; k < c.n; k++)
                        {
                            var p = c.P[k];
                            var hits = Physics.RaycastAll(new Vector3(p.x, 200, p.z), Vector3.down, 300)
                                .Where(h => !Mine(h.collider) && h.normal.y > .3f).OrderBy(h => h.distance)
                                .Select(h => FormattableString.Invariant($"{h.collider.name}:{h.point.y:F2}"));
                            file.WriteLine(FormattableString.Invariant($"{c.name},{k},{p.x:F1},{p.z:F1},{p.y:F2},{c.raw[k]:F2},{c.bridge[k]},{c.tied[k]},{c.valid[k]},\"{string.Join("|", hits)}\""));
                        }
                }
                MarkBarriers(chains);
                Suppress(chains);
                return chains;
            }
            finally
            {
                foreach (var (f, mesh) in built) if (f.sharedMesh != mesh) Swap(f, mesh);
                Physics.SyncTransforms();
            }
        }

        public static void RebuildScenes()
        {
            Run();
            ReducedSceneBuilder.Generate();
        }

        // Batchmode. Each row is a suspect station for inspection, not a unique incident.
        public static void AuditRoads()
        {
            var chains = AuditChains();
            var path = Environment.GetEnvironmentVariable("I380_AUDIT") ?? "Logs/I380-audit.csv";
            var counts = new Dictionary<string, int>();
            int samples = 0;
            using var csv = new StreamWriter(path);
            csv.WriteLine("road,sample,metres,x,y,z,issue,object,group,bridge");
            foreach (var c in chains)
            {
                int start = samples;
                for (int k = 0; k < c.n - 1; ++k)
                {
                    if (!c.segOk[k]) continue;
                    samples++;
                    float s = (k + .5f) * c.step;
                    var e = Eval(c, s);
                    var p = e.p + Vector3.up * (c.mainline ? .12f : .10f);
                    void Flag(string issue, Vector3 at, Collider hit = null)
                    {
                        counts.TryGetValue(issue, out int n);
                        counts[issue] = n + 1;
                        csv.WriteLine(FormattableString.Invariant($"{c.name},{k},{s:F1},{at.x:F2},{at.y:F2},{at.z:F2},{issue},\"{hit?.name}\",\"{hit?.transform.parent?.name}\",{SegBridge(c,k)}"));
                    }
                    var delta = c.P[k + 1] - c.P[k];
                    if (Mathf.Abs(delta.y) > .105f * c.step) Flag("grade", p);
                    var rotation = Quaternion.LookRotation(delta, Vector3.up);
                    // Sweep the entire travelled width, including the space between lane centres.
                    foreach (var hit in Physics.OverlapBox(p + Vector3.up * 1.05f,
                        new Vector3(e.w / 2 - .08f, .80f, delta.magnitude / 2 + .02f),
                        rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore))
                        Flag("blocked", p, hit);
                    for (int lane = 0; lane < e.lanes; lane++)
                    {
                        var middle = p + e.r * (e.w * ((lane + .5f) / e.lanes - .5f));
                        for (int side = -1; side <= 1; side += 2)
                        {
                            var tyre = middle + e.r * (side * .8f);
                            if (!Physics.RaycastAll(tyre + Vector3.up * .2f, Vector3.down, .4f,
                                Physics.AllLayers, QueryTriggerInteraction.Ignore)
                                .Any(h => h.collider.name == RootName + " Asphalt" && h.normal.y > .8f))
                                Flag("surface", tyre);
                        }
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var dir = e.r * side;
                        var edge = p + dir * (e.w / 2 + (side < 0 ? ShL : ShR));
                        var outside = edge + dir * 1.5f;
                        if (Physics.RaycastAll(outside + Vector3.up * 2.5f, Vector3.down, 4f,
                            Physics.AllLayers, QueryTriggerInteraction.Ignore).Any(h => h.normal.y > .3f)) continue;
                        var from = edge - dir * .95f + Vector3.up * .68f;
                        if (!Physics.RaycastAll(from, dir, 2.4f, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                            .Any(h => h.collider.name == RootName + " Concrete" || h.collider.name == RootName + " Steel"))
                            Flag(side < 0 ? "dropL" : "dropR", edge);
                    }
                }
                Debug.Log($"I380 coverage {c.name} {samples-start}/{c.n-1} segments, {c.P[0]} to {c.P[c.n-1]}");
            }
            if (samples == 0) throw new InvalidOperationException("No highway segments tested");
            Debug.Log($"I380 scan {samples} segments: {string.Join(", ", counts.Select(x => x.Key + "=" + x.Value))} -> {path}");
        }
    }
}
