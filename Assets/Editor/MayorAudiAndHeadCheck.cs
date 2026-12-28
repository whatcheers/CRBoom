using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using AlliantTower;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace CedarRally.EditorTools
{
    /// <summary>
    /// Headless checks for (1) the Mayor's Audi Sport quattro S1 E2 on all three campaign routes, and
    /// (2) side-by-side visual verification of the enlarged wobbly heads across Player, Mayor, and Otto.
    /// </summary>
    public static class MayorAudiAndHeadCheck
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        const string ScenePath = "Assets/Generated/Reduced/DowntownWalk.unity";

        static readonly Vector3 MercyCar = new(1128.57f, 4.99f, 162.97f);
        static readonly Vector3 Roundabout = new(1188f, 4.72f, 120.6f);
        const float MercyCarYaw = 145.2f;
        const float RoundLaps = 25.8f, LapSpeed = 15f, ComesAt = 24f;
        const float RideSpeed = 36f, LeaveSpeed = 15f;
        const float HillSeen = 2700f;

        public static void BatchAudi()
        {
            try { RunAudi(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }

        public static void BatchHeads()
        {
            try { RunHeads(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }

        public static void RunAudi()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (var old in Object.FindObjectsByType<RallyCar>()) old.gameObject.SetActive(false);
            var controls = Resources.Load<RbrControlsConfig>("RbrControls");
            var car = AudiE2.Spawn(MercyCar, Quaternion.Euler(0, MercyCarYaw, 0), controls);
            if (!car) throw new Exception("AudiE2.Spawn returned null");

            var body = car.GetComponent<Rigidbody>();
            typeof(RallyCar).GetMethod("Start", Private).Invoke(car, null);
            var step = (Action)typeof(RallyCar).GetMethod("FixedUpdate", Private).CreateDelegate(typeof(Action), car);

            int failed = 0;
            var oldMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            var sw = Stopwatch.StartNew();
            try
            {
                failed += RunRoute("mayor_arrival", car, body, step, () =>
                {
                    var way = StoryRoute.LoadResource("Campaign/route_mayor_arrival")
                        .SkipWhile(p => p.x > 1352f).ToList();
                    if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, 5f);
                    SetOn(car, body, way, 16f);
                    var d = StoryDrive.Along(car, way, ComesAt);
                    d.Drift = (Roundabout, RoundLaps + 2.6f, 32f, LapSpeed);
                    d.SpinStop = (15f, -156f);
                    d.Rally = true;
                    return (d, way, 75f, MercyCar, 6f, false);
                });

                failed += RunRoute("mercy_to_trashmore", car, body, step, () =>
                {
                    var way = StoryRoute.LoadResource("Campaign/route_mercy_to_trashmore");
                    if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, 6.5f);
                    SetOn(car, body, way, 0f);
                    var d = StoryDrive.Along(car, way, RideSpeed);
                    d.Careful = new[]
                    {
                        (new Vector3(1702, 0, -1840), 60f, .45f),
                        (new Vector3(709, 0, -1291), 22f, .75f),
                        (new Vector3(1119, 0, -374), 30f, .6f),
                        (new Vector3(1021, 0, -590), 35f, .6f),
                        (new Vector3(657, 0, -1240), 30f, .65f),
                        (new Vector3(592, 0, -1464), 30f, .75f),
                        (new Vector3(863, 0, -1673), 30f, .8f),
                    };
                    d.KeepLeft = (HillSeen + 150f, HillSeen + 680f);
                    d.Rally = true;
                    return (d, way, 260f, way[^1], 12f, true);
                });

                failed += RunRoute("trashmore_leave_250m", car, body, step, () =>
                {
                    var full = StoryRoute.LoadResource("Campaign/route_trashmore_to_cityhall");
                    var way = new List<Vector3>();
                    float dist = 0f;
                    for (int i = 0; i < full.Count; i++)
                    {
                        way.Add(full[i]);
                        if (i > 0) dist += Flat(full[i] - full[i - 1]).magnitude;
                        if (dist >= 250f) break;
                    }
                    if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, 3.6f);
                    SetOn(car, body, way, 0f);
                    var d = StoryDrive.Along(car, way, LeaveSpeed);
                    return (d, way, 60f, way[^1], 8f, false);
                });
            }
            finally
            {
                Physics.simulationMode = oldMode;
                if (car) Object.DestroyImmediate(car.gameObject);
            }

            Debug.Log($"[MayorAudiCheck] DONE in {sw.Elapsed.TotalSeconds:F1}s, failed={failed}");
            if (failed > 0) throw new Exception($"MayorAudiCheck: {failed} route(s) failed");
        }

        static int RunRoute(string name, RallyCar car, Rigidbody body, Action step,
            Func<(StoryDrive d, List<Vector3> way, float maxT, Vector3 target, float endTol, bool checkSlip)> setup)
        {
            var (d, way, maxT, target, endTol, checkSlip) = setup();
            int impacts = 0, stuck = 0;
            var impactLog = new List<string>();
            d.OnImpact += col =>
            {
                impacts++;
                if (impactLog.Count < 8)
                {
                    string what = col != null && col.collider ? col.collider.name : "jolt";
                    impactLog.Add($"{what}@{car.transform.position:F0}({body.linearVelocity.magnitude:F1}m/s)");
                }
            };
            d.OnStuck += () => stuck++;

            float dt = Time.fixedDeltaTime, t = 0f, maxSpeed = 0f, sumSpeed = 0f, maxSlip = 0f, maxOff = 0f, maxTilt = 0f;
            Vector3 maxSlipAt = default, maxOffAt = default;
            int samples = 0;
            while (t < maxT && !d.Arrived && !d.Stuck)
            {
                step();
                Physics.Simulate(dt);
                t += dt;
                float spd = body.linearVelocity.magnitude;
                maxSpeed = Mathf.Max(maxSpeed, spd);
                sumSpeed += spd;
                samples++;
                Vector3 lv = car.transform.InverseTransformDirection(body.linearVelocity);
                float slip = lv.z > 4f || (lv.sqrMagnitude > 25f && Mathf.Abs(lv.x) > 1f)
                    ? Mathf.Abs(Mathf.Atan2(lv.x, Mathf.Max(0.1f, lv.z)) * Mathf.Rad2Deg) : 0f;
                if (slip > maxSlip) { maxSlip = slip; maxSlipAt = car.transform.position; }
                float off = Off(way, car.transform.position);
                if (off > maxOff) { maxOff = off; maxOffAt = car.transform.position; }
                maxTilt = Mathf.Max(maxTilt, Vector3.Angle(car.transform.up, Vector3.up));
            }
            float avgSpeed = samples > 0 ? sumSpeed / samples : 0f;
            float endGap = Flat(car.transform.position - target).magnitude;
            float progress = d.Progress;
            bool arrived = d.Arrived;
            string imp = impactLog.Count > 0 ? " impacts=[" + string.Join(", ", impactLog) + "]" : "";
            d.Release();
            car.ResetState();

            bool ok = (arrived || endGap <= endTol) && stuck == 0 && (!checkSlip || maxSlip < 75f);
            Debug.Log($"[MayorAudiCheck] {(ok ? "PASS" : "FAIL")} {name}: t={t:F1}s prog={progress:P0} arrived={arrived} endGap={endGap:F1}m " +
                      $"avg={avgSpeed:F1}m/s max={maxSpeed:F1}m/s maxSlip={maxSlip:F1}deg@{maxSlipAt:F0} " +
                      $"maxOff={maxOff:F1}m@{maxOffAt:F0} maxTilt={maxTilt:F0}deg impacts={impacts} stuck={stuck}{imp}");
            return ok ? 0 : 1;
        }

        static void SetOn(RallyCar car, Rigidbody rb, List<Vector3> way, float speed)
        {
            Vector3 at = way[0];
            Vector3 ahead = Flat(way[1] - way[0]).normalized;
            if (ahead == Vector3.zero) ahead = Vector3.forward;
            float y = at.y;
            if (Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out var hit, 8f, Player.World, QueryTriggerInteraction.Ignore))
                if (Mathf.Abs(hit.point.y - at.y) < 2.5f) y = hit.point.y;
            Vector3 pos = new(at.x, y + RallyCarSpawner.RideHeight + 0.2f, at.z);
            var rot = Quaternion.LookRotation(ahead);
            car.transform.SetPositionAndRotation(pos, rot);
            rb.position = pos;
            rb.rotation = rot;
            rb.linearVelocity = ahead * speed;
            rb.angularVelocity = Vector3.zero;
            car.ResetState();
            car.currentGear = 1;
            car.clutch = 1f;
            Physics.SyncTransforms();
        }

        static float Off(List<Vector3> way, Vector3 at)
        {
            float best = float.MaxValue;
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 leg = Flat(way[i] - way[i - 1]), off = Flat(at - way[i - 1]);
                float t = Mathf.Clamp01(Vector3.Dot(off, leg) / Mathf.Max(.001f, leg.sqrMagnitude));
                best = Mathf.Min(best, (off - leg * t).magnitude);
            }
            return best;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        public static void RunHeads()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var player = Object.FindAnyObjectByType<Player>();
            if (!player) throw new Exception("No Player in scene");
            var walk = player.GetComponent<PlayerWalk>();
            var rag = player.GetComponent<PlayerRagdoll>();
            // Trigger Awake in dependency order (Player before Walk/Ragdoll)
            player.GetType().GetMethod("Awake", Private).Invoke(player, null);
            walk.GetType().GetMethod("Awake", Private).Invoke(walk, null);
            rag.GetType().GetMethod("Awake", Private).Invoke(rag, null);
            walk.PoseStanding();

            // Check cyclist Helmet transform
            var cyclist = Resources.Load<GameObject>("Campaign/cyclist");
            if (cyclist)
            {
                var h = cyclist.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLower().Contains("helmet") || t.name.ToLower().Contains("head"));
                Debug.Log($"[HeadCheck] cyclist head/helmet transform: {(h ? $"{h.name} localPos={h.localPosition} parent={h.parent?.name}" : "none")}");
            }

            Vector3 spot = player.transform.position;
            float yaw = player.transform.eulerAngles.y;
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;

            var spType = typeof(StoryDrive).Assembly.GetType("CedarRally.StoryPerson");
            if (spType == null) throw new Exception("Could not find CedarRally.StoryPerson");
            var spawnMethod = spType.GetMethod("Spawn", BindingFlags.Public | BindingFlags.Static);
            var mayor = (Component)spawnMethod.Invoke(null, new object[] { "Mayor", "The Mayor", spot + right * 1.15f, yaw, 1f });
            var otto = (Component)spawnMethod.Invoke(null, new object[] { "Otto", "Otto", spot - right * 1.15f, yaw, 1f });
            spType.GetMethod("Awake", Private).Invoke(mayor, null);
            spType.GetMethod("Awake", Private).Invoke(otto, null);
            spType.GetMethod("LateUpdate", Private).Invoke(mayor, null);
            spType.GetMethod("LateUpdate", Private).Invoke(otto, null);

            float pHead = player.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head).localScale.y;
            float mHead = mayor.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head).localScale.y;
            float oHead = otto.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head).localScale.y;
            Debug.Log($"[HeadCheck] head localScale.y -> Player={pHead:F3} Mayor={mHead:F3} Otto={oHead:F3} expected={HeadBobble.HeadScale:F3}");

            const int w = 960, hgt = 540;
            var tex = new Texture2D(w * 2, hgt, TextureFormat.RGB24, false);
            var cam = new GameObject("HeadCheckCam").AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 36f;
            cam.nearClipPlane = .05f;
            var rt = RenderTexture.GetTemporary(w, hgt, 24);
            var prev = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                // Shot 0: front view of Otto, Player, Mayor side by side
                cam.transform.position = spot + fwd * 3.8f + Vector3.up * 1.45f;
                cam.transform.LookAt(spot + Vector3.up * 1.25f);
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, hgt), 0, 0);

                // Shot 1: close-up of Mayor head & hair seam (3/4 back-right view)
                Vector3 mPos = mayor.transform.position + Vector3.up * 1.52f;
                cam.transform.position = mPos - fwd * 0.95f + right * 0.65f + Vector3.up * 0.08f;
                cam.transform.LookAt(mPos);
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, hgt), w, 0);

                Directory.CreateDirectory("Logs");
                File.WriteAllBytes("Logs/HeadBobbleCompare.jpg", tex.EncodeToJPG(94));
            }
            finally
            {
                RenderTexture.active = prev;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(cam.gameObject);
                Object.DestroyImmediate(tex);
                if (mayor) Object.DestroyImmediate(mayor.gameObject);
                if (otto) Object.DestroyImmediate(otto.gameObject);
            }
            if (Mathf.Abs(pHead - HeadBobble.HeadScale) > 0.02f ||
                Mathf.Abs(mHead - HeadBobble.HeadScale) > 0.02f ||
                Mathf.Abs(oHead - HeadBobble.HeadScale) > 0.02f)
                throw new Exception($"Head scale mismatch: Player={pHead}, Mayor={mHead}, Otto={oHead}");
            Debug.Log("[HeadCheck] PASS -> Logs/HeadBobbleCompare.jpg");
        }
    }
}
