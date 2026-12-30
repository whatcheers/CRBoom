using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed partial class Campaign
    {
        // ---------------------------------------------------------------- Buildings
        readonly List<BreakableBuilding> penford = new();

        void FindBuildings()
        {
            penford.Clear();
            foreach (var x in FindObjectsByType<BreakableBuilding>())
                if (Places.InPenford(x.GetComponent<MeshRenderer>().bounds.center)) penford.Add(x);
            Debug.Log($"CAMPAIGN Penford {penford.Count} buildings");
        }

        static Vector3 Top(BreakableBuilding b) { var x = b.GetComponent<MeshRenderer>().bounds; return new Vector3(x.center.x, x.max.y, x.center.z); }
        static string Key(BreakableBuilding b) { var x = b.GetComponent<MeshRenderer>().bounds.center; return $"{b.name}|{x.x:0}|{x.z:0}"; }

        static Material blockMaterial(Color ink) { var m = new Material(Shader.Find("Standard")) { color = ink }; m.SetFloat("_Glossiness", .1f); return m; }
        static GameObject Block(Transform root, string name, Vector3 at, Quaternion turn, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, true);
            go.transform.SetPositionAndRotation(at, turn);
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        void Pick()
        {
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), you.Position, .5f, 1.3f, 10);
        }

        RallyCar Rally() => you.AllCars.FirstOrDefault(c => c && c.name == "Rally Car Blue");

        // A whole floor that came to rest on its edge would stand there like a wall
        readonly Dictionary<Piece, float> upright = new();
        void Settle()
        {
            foreach (var b in penford)
            {
                if (!b || !b.Graph || !Rubble.Fallen(b)) continue;
                foreach (var p in b.Graph.pieces)
                {
                    if (!p || !p.IsBroken || p.kind != PieceKind.Slab || !p.Box.enabled || p.Box.bounds.size.y < 9) continue;
                    if (!upright.TryGetValue(p, out float since)) upright[p] = Time.time;
                    else if (Time.time > since + 2.5f) { upright.Remove(p); Explosive.Crumble(p); }
                }
            }
        }

        IEnumerator Restarting(string why)
        {
            Say(why);
            yield return new WaitForSeconds(2.5f);
            Restart(mission);
            yield return null;
        }

        // ---------------------------------------------------------------- 02
        const int Tries = 3;
        /// <summary>Packages lost since the briefing.</summary>
        public static int Failures { get; private set; }

        static List<Vector3> Way(string file)
        {
            var way = new List<Vector3>();
            var text = Resources.Load<TextAsset>("Campaign/" + file);
            if (text) foreach (var line in text.text.Split('\n'))
                {
                    var p = line.Split(' ');
                    if (p.Length >= 3) way.Add(new Vector3(F(p[0]), F(p[1]), F(p[2])));
                }
            return way;
        }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        // The package goes off, takes the block with it and sends him over the rooftops, all the way back to the loading bay
        IEnumerator Launch(bool over)
        {
            Aim(null);
            Marks.Clear();
            Vector3 at = jeep.transform.position + Vector3.up;
            Immune = true;
            while (you.Dead) yield return null;
            var limp = you.GetComponent<PlayerRagdoll>();
            Vector3 up = Vector3.up * 20;
            if (you.Now == Player.State.InCar) you.Eject(up);
            else
            {
                if (you.Now == Player.State.Splatted || you.Latched) you.Respawn(you.Position, you.transform.eulerAngles.y);   // neither can be thrown
                if (!you.Flying) you.Knock(up);
            }
            Destroy(jeep.GetComponent<TallLoad>());
            Load = null;
            RallyCar.RamExempt(jeep, false);
            LostVehicle();
            CampaignCars.Explode(at, 26, 2400, null);
            StartCoroutine(Block(at, 60));
            SweepPickup();
            Vector3 land = Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.6f)) + Vector3.up * .1f;

            // Seen from behind him on the way. It starts from his own camera and goes back to it, so that there is no cut
            var flight = you.Now == Player.State.Down ? Thrown.Off(you, limp, land + Vector3.up) : null;
            if (flight)
            {
                Transform lens = you.fly.transform, hips = limp.Pelvis;           // the lens is where his own camera put it when this asks
                Vector3 way = Flat(land - at).normalized;
                float began = Time.time, down = -1;
                float Share() => Mathf.SmoothStep(0, 1, (Time.time - began) / .6f) * (down < 0 ? 1 : 1 - Mathf.SmoothStep(0, 1, Time.time - down));
                scene.Look(() => Vector3.Lerp(lens.position, hips.position - way * 9 + Vector3.up * 3.5f, Share()),
                           () => Vector3.Lerp(lens.position + lens.forward * 9, hips.position, Share()));
                bool ready = false;
                while (flight && flight.Part < 1)
                {
                    if (!ready && flight.Part > .5f)                              // out of his sight: the bay is got ready
                    {
                        ready = true;
                        SweepPickup();
                        if (!over) Loaded();
                    }
                    yield return null;
                }
                for (float until = Time.time + 12; Time.time < until && (you.Now != Player.State.OnFoot || limp.Rising);) yield return null;
                if (you.Now != Player.State.OnFoot || Off(land) > 10) you.Respawn(land, Places.PickupYaw);
                down = Time.time;
                yield return new WaitForSeconds(1);
                scene.Stop();
            }
            else { SweepPickup(); if (!over) Loaded(); }                          // a developer flying
            if (over) yield break;                                                // still immune: the block is still coming down
            StoryTalk.Play($"lost_{Failures}");
            Immune = false;
        }

        // A package that went off beside the plant must not leave its loading spot under rubble
        static void SweepPickup()
        {
            Vector3 ahead = Quaternion.Euler(0, Places.PickupYaw, 0) * Vector3.forward;
            foreach (var hit in Physics.OverlapBox(Places.Pickup - ahead * 5 + Vector3.up * 5, new Vector3(6, 8, 16), Quaternion.Euler(0, Places.PickupYaw, 0), Player.World, QueryTriggerInteraction.Ignore))
                if (hit is not MeshCollider && hit.TryGetComponent(out Piece p) && p.IsBroken && !p.IsLatched) Explosive.Crumble(p);
            Physics.SyncTransforms();
        }

        // A whole city block, from the middle out
        const float BlockSettles = 120;                                           // s
        static bool easeOff;                                                      // for the test that compares

        IEnumerator Block(Vector3 at, float reach)
        {
            var near = new List<(float d, BreakableBuilding b, Bounds box)>();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                if (b.Collapsed) continue;
                var box = b.GetComponent<MeshRenderer>().bounds;
                float d = Mathf.Sqrt(box.SqrDistance(at));
                if (d < reach) near.Add((d, b, box));
            }
            near.Sort((x, y) => x.d.CompareTo(y.d));
            if (!easeOff) DebrisManager.Ease(BlockSettles);
            float start = Time.time;
            foreach (var (d, b, box) in near.Take(14))
            {
                while (Time.time < start + d / 90) yield return null;
                if (!b || b.Collapsed) continue;
                Vector3 foot = new(box.center.x, b.streetY + 4, box.center.z);
                b.Hit(foot, Mathf.Clamp(Flat(box.extents).magnitude + 5, 14, 48), 2400, 16);
                if (DustEmitter.Instance) DustEmitter.Instance.Explosion(box.ClosestPoint(at), 14);
                if (GameAudio.Instance && d > 0) GameAudio.Instance.Explosion(foot, 14);
            }
        }

        // ---------------------------------------------------------------- 03
        const float LaneSweep = 9, AmbulanceRear = 4.6f;                          // m
        static readonly float[] Offsets = { 0, 1, -1, 2, -2, 3, -3 };
        readonly List<Blockage> blockages = new();
        static readonly Collider[] inTheWay = new Collider[256];

        void ClearBlockages()
        {
            foreach (var x in blockages) if (x) Destroy(x.gameObject);
            blockages.Clear();
        }

        static bool Clear(List<Vector3> lane, int i, float offset, out Vector3 at)
        {
            Vector3 side = Blockage.Side(lane, i);
            at = Places.Floor(lane[i] + side * offset);
            int n = Physics.OverlapBoxNonAlloc(at + Vector3.up * 1.55f, new Vector3(1.25f, .95f, 1.2f), inTheWay, Quaternion.LookRotation(Vector3.Cross(side, Vector3.up)), Player.World, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
                if (inTheWay[k].GetComponent<Piece>() || inTheWay[k].GetComponent<BreakableBuilding>()) return false;
            return true;
        }

        // Is there a way through: every station of the lane clear somewhere, each next to the last. open holds the way
        static bool Survey(List<Vector3> lane, List<Vector3> open)
        {
            var from = new int[lane.Count, Offsets.Length];
            var spots = new Vector3[lane.Count, Offsets.Length];
            open.Clear();
            for (int i = 0; i < lane.Count; i++)
            {
                bool joined = false;
                for (int k = 0; k < Offsets.Length; k++)
                {
                    from[i, k] = -1;
                    if (!Clear(lane, i, Offsets[k], out spots[i, k])) continue;
                    if (i == 0) { from[0, k] = k; joined = true; continue; }
                    for (int j = 0; j < Offsets.Length; j++)
                        if (from[i - 1, j] >= 0 && Mathf.Abs(Offsets[j] - Offsets[k]) <= 1.01f) { from[i, k] = j; joined = true; break; }
                }
                if (!joined) return false;
            }
            int at = 0;
            while (from[lane.Count - 1, at] < 0) at++;
            for (int i = lane.Count - 1; i >= 0; i--) { open.Insert(0, spots[i, at]); at = from[i, at]; }
            return true;
        }

        // A blast in a lane turns the loose rubble round it to dust, so that it can be cleared
        void Sweep(Vector3 at, float radius)
        {
            if (blockages.Count == 0) return;
            foreach (var x in blockages) if (x && x.Off(at) < radius + 6) x.touched = Time.time;
            var loose = new List<(Piece piece, Blockage on)>();
            foreach (var hit in Physics.OverlapSphere(at, radius, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit is MeshCollider || !hit.TryGetComponent(out Piece p) || !p.IsBroken || p.IsLatched) continue;
                if (p.transform.parent && p.transform.parent.TryGetComponent(out Blockage own)) { own.Fling(p, at); continue; }   // laid there: it has no body yet
                Vector3 where = Flat(hit.bounds.center);
                Blockage on = null;
                float off = LaneSweep;
                foreach (var x in blockages) if (x && x.Off(where) is var d && d < off) { off = d; on = x; }
                if (!on) continue;
                {
                    Vector3 aside = on.Across * (Vector3.Dot(where - Flat(on.At), on.Across) < 0 ? -1 : 1);
                    p.Shove(aside * Random.Range(6f, 11) + Vector3.up * Random.Range(4f, 8));
                    loose.Add((p, on));
                }
            }
            if (loose.Count > 0) StartCoroutine(Swept(loose));
        }

        // What a blast threw and yet still lies in the lane is crushed small, or he would be shooting at the same slab all day
        IEnumerator Swept(List<(Piece piece, Blockage on)> loose)
        {
            yield return new WaitForSeconds(3.2f);
            foreach (var (p, on) in loose)
            {
                if (!p || !on || !p.Box || on.Off(p.Box.bounds.center) - Mathf.Min(3, p.Box.bounds.extents.magnitude * .6f) > 4.3f) continue;
                on.touched = Time.time;
                Explosive.Crumble(p);
                yield return null;
            }
        }

        // The route, but through the gaps he has made
        List<Vector3> Through(List<Vector3> way)
        {
            var path = new List<Vector3>();
            foreach (var p in way)
            {
                var x = blockages.FirstOrDefault(b => b && b.Off(p) < 1.5f);
                if (!x) path.Add(p);
                else if (!x.passed) { path.AddRange(x.open); x.passed = true; }
            }
            return path;
        }

        internal static void LostVehicle() { PlayerPrefs.SetInt(CarsKey, PlayerPrefs.GetInt(CarsKey, 0) + 1); }
    }

    /// <summary>Sends him along a planned arc, through whatever is in the way: his own physics would not carry him two kilometres.
    /// The ragdoll's own rules are off until he is down, and it gives him back however the story was left.</summary>
    [DefaultExecutionOrder(20)]
    sealed class Thrown : MonoBehaviour
    {
        Player who;
        PlayerRagdoll limp;
        Rigidbody[] parts;
        Rigidbody hips;
        Vector3 from, to, spin;
        float[] caps;                                                             // the limbs' own top speeds, too low for this
        float high, lasts, gone;

        /// <summary>0 to 1 of the way.</summary>
        public float Part => gone / lasts;

        public static Thrown Off(Player who, PlayerRagdoll limp, Vector3 to)
        {
            var f = who.gameObject.AddComponent<Thrown>();
            f.who = who;
            f.limp = limp;
            f.hips = limp.Pelvis.GetComponent<Rigidbody>();
            f.parts = limp.Pelvis.GetComponentsInChildren<Rigidbody>();
            f.from = f.hips.position;
            f.to = to;
            float far = new Vector2(to.x - f.from.x, to.z - f.from.z).magnitude;
            f.lasts = Mathf.Lerp(4, 9, far / 2000);                               // s
            f.high = Mathf.Max(40, far * .05f);
            // Over the roofs under the way
            for (float s = .1f; s < .95f; s += .05f)
            {
                Vector3 p = Vector3.Lerp(f.from, to, s);
                if (Physics.Raycast(new Vector3(p.x, 400, p.z), Vector3.down, out var roof, 500, Player.World, QueryTriggerInteraction.Ignore))
                    f.high = Mathf.Max(f.high, (roof.point.y + 8 - p.y) / (4 * s * (1 - s)));
            }
            f.high = Mathf.Min(f.high, 220);
            f.spin = Random.onUnitSphere * 4;
            limp.enabled = false;                                                 // no splat, river or getting up on the way
            f.caps = System.Array.ConvertAll(f.parts, r => r.maxLinearVelocity);
            foreach (var r in f.parts) { r.detectCollisions = false; r.maxLinearVelocity = 1000; }
            return f;
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.Thrown);
#endif
            gone += Time.fixedDeltaTime;
            float k = Mathf.Min(1, Part);
            if (k >= 1 || !Campaign.Active || who.Now != Player.State.Down) { Land(); return; }
            float s = Mathf.Lerp(k, Mathf.SmoothStep(0, 1, k), .85f);
            Vector3 next = Vector3.Lerp(from, to, s) + Vector3.up * (high * 4 * s * (1 - s)), speed = (next - hips.position) / Time.fixedDeltaTime;
            foreach (var r in parts) { r.linearVelocity = speed; r.angularVelocity = spin; }
        }

        void Land()
        {
            Vector3 off = to - hips.position;
            bool astray = Campaign.Active && new Vector2(off.x, off.z).magnitude > 10;
            for (int i = 0; i < parts.Length; i++)
            {
                var r = parts[i];
                if (astray) r.position += off;
                r.detectCollisions = true;
                r.linearVelocity = Vector3.down * 2;
                r.angularVelocity = Vector3.zero;
                r.maxLinearVelocity = caps[i];
            }
            limp.enabled = true;
            if (who.Now == Player.State.Down) who.Knock(Vector3.down);            // he lies still for a moment from now, not from the bang
            gone = lasts;
            enabled = false;
            Destroy(this);
        }
    }
}
