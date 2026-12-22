using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// One Season on top of every building, in five colours for the City of Five Seasons.
    /// Gone once taken, once the water covers it, or once the roof under it breaks.
    /// The host decides. Every machine works out the same spots from the untouched city, so only changes are sent.
    /// </summary>
    public sealed class Rooftops : MonoBehaviour
    {
        public const int Seasons = 5;
        public static readonly string[] Names = { "SPRING", "SUMMER", "FALL", "WINTER", "FIFTH SEASON" };
        public static readonly Color[] Colors =
        {
            new(.36f, .92f, .42f), new(1f, .82f, .16f), new(1f, .42f, .12f), new(.45f, .82f, 1f), new(.80f, .45f, 1f)
        };

        enum State : byte { There, Taken, Broken }
        struct Spot { public Vector3 roof; public BreakableBuilding building; public State state; public bool missed; }

        const float Hover = 1.2f, Reach = 2.2f, Cell = 16f;                       // m above the roof; m from the hips; m
        const float SearchMilliseconds = 4f;
        const int Shown = 48, ChecksPerFrame = 150;
        const float ShownWithin = 320f;

        readonly List<Spot> spots = new();
        readonly Dictionary<Vector2Int, List<int>> cells = new();
        readonly List<int> close = new();
        NetworkManager net;
        string channel;
        int check;
        float nextLook, nextAsk;
        bool replica, caughtUp;
        Transform[] shown;
        MeshRenderer[] gems, beams;
        Material[] gemInk, beamInk;

        /// <summary>The spots have all been found.</summary>
        public bool Ready { get; private set; }
        public int Count => spots.Count;
        /// <summary>How many can still be taken.</summary>
        public int Left { get; private set; }
        /// <summary>The nearest one to the local player, or -1.</summary>
        public int Nearest { get; private set; } = -1;
        public Vector3 At(int i) => spots[i].roof + Vector3.up * Hover;
        public static int Season(int i) => i % Seasons;
        public bool Available(int i) => spots[i].state == State.There && !(HighWater.Active && spots[i].roof.y + .5f < HighWater.Height);

        internal void Initialize(NetworkManager manager)
        {
            net = manager;
            replica = net && !net.IsServer;
            channel = SessionManager.Channel("cr.roofs");
            if (net) net.CustomMessagingManager.RegisterNamedMessageHandler(channel, Receive);
            StartCoroutine(Find());
        }

        void OnDisable()
        {
            if (net && net.CustomMessagingManager != null) net.CustomMessagingManager.UnregisterNamedMessageHandler(channel);
        }

        void OnDestroy()
        {
            if (gemInk == null) return;
            foreach (var m in gemInk) Destroy(m);
            foreach (var m in beamInk) Destroy(m);
        }

        // ---------------------------------------------------------------- Finding the roofs
        IEnumerator Find()
        {
            var all = new List<(Vector3 key, BreakableBuilding building, Bounds bounds)>();
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude))
            {
                var bounds = b.GetComponent<MeshRenderer>().bounds;
                all.Add((bounds.center, b, bounds));
            }
            all.Sort((a, b) => a.key.x != b.key.x ? a.key.x.CompareTo(b.key.x) : a.key.z != b.key.z ? a.key.z.CompareTo(b.key.z) : a.key.y.CompareTo(b.key.y));
            var tower = GameObject.Find("Alliant Tower (breakable)");
            if (tower && TowerTop(tower, out var peak)) Add(null, peak);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            float began = Time.realtimeSinceStartup;
            foreach (var (_, b, bounds) in all)
            {
                if (b && Top(b, bounds, out var roof)) Add(b, roof);
                if (clock.Elapsed.TotalMilliseconds < SearchMilliseconds) continue;
                yield return null;
                clock.Restart();
            }
            Left = spots.Count;
            Ready = true;
            Debug.Log($"ROOFTOPS {spots.Count} of {all.Count} buildings in {Time.realtimeSinceStartup - began:F1} s");
        }

        static bool TowerTop(GameObject tower, out Vector3 roof)
        {
            roof = default;
            var graph = tower.GetComponent<StructureGraph>();
            if (!graph) return false;
            Vector3 middle = Vector3.zero;
            int slabs = 0;
            foreach (var p in graph.pieces) if (p) { middle += p.transform.position; slabs++; }
            if (slabs == 0) return false;
            middle /= slabs;
            for (int ring = 0; ring < 4; ring++)
            for (int a = 0; a < 8; a++)
            {
                Vector3 from = middle + Quaternion.Euler(0, a * 45, 0) * Vector3.forward * (ring * 3f);
                from.y = 200;
                if (Physics.Raycast(from, Vector3.down, out var hit, 200, Player.World, QueryTriggerInteraction.Ignore)
                    && hit.normal.y > .9f && hit.point.y > middle.y && Player.Clear(hit.point + Vector3.up * .1f)) { roof = hit.point; return true; }
            }
            return false;
        }

        // The highest level spot with room to stand, or the highest slope if nothing is level.
        internal static bool Top(BreakableBuilding b, Bounds bounds, out Vector3 roof)
        {
            roof = default;
            if (!PlayableArea.Contains(bounds.center)) return false;
            var shell = b.GetComponent<MeshCollider>();
            if (!shell.enabled) return false;
            int side = Mathf.Max(bounds.size.x, bounds.size.z) > 25 ? 5 : 3;      // the middle of an L-shaped building can be open ground
            float best = float.MinValue;
            for (int i = 0; i < side; i++)
            for (int j = 0; j < side; j++)
            {
                Vector3 from = bounds.min + new Vector3(bounds.size.x * (i + .7f) / (side + .4f), bounds.size.y + 1, bounds.size.z * (j + .7f) / (side + .4f));
                if (!shell.Raycast(new Ray(from, Vector3.down), out var hit, bounds.size.y + 1) || hit.normal.y < .5f) continue;
                float worth = hit.point.y + (hit.normal.y > .94f ? 1000 : 0);
                if (worth <= best || !Player.Clear(hit.point + Vector3.up * (hit.normal.y > .94f ? .1f : .5f))) continue;
                best = worth;
                roof = hit.point;
            }
            return best > float.MinValue && roof.y > b.streetY + 1.5f;
        }

        static Vector2Int CellOf(Vector3 at) => new(Mathf.FloorToInt(at.x / Cell), Mathf.FloorToInt(at.z / Cell));

        void Add(BreakableBuilding b, Vector3 roof)
        {
            var cell = CellOf(roof);
            if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = new List<int>();
            list.Add(spots.Count);
            spots.Add(new Spot { building = b, roof = roof });
        }

        // ---------------------------------------------------------------- Host
        /// <summary>Takes the one within reach of this person, if any. Host only.</summary>
        internal bool Take(Vector3 hips, out int taken)
        {
            taken = -1;
            if (!Ready || replica) return false;
            var middle = CellOf(hips);
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                if (!cells.TryGetValue(middle + new Vector2Int(x, z), out var list)) continue;
                foreach (int i in list)
                {
                    if (!Available(i) || (At(i) - hips).sqrMagnitude > Reach * Reach) continue;
                    taken = i;
                    Change(i, State.Taken);
                    return true;
                }
            }
            return false;
        }

        void Change(int i, State to)
        {
            if (i < 0 || i >= spots.Count || spots[i].state != State.There) return;
            var s = spots[i];
            s.state = to;
            spots[i] = s;
            nextLook = 0;
            if (to == State.Taken && GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), At(i), .5f, 1.7f, 25);
            if (net && !replica) Tell(i);
        }

        // A roof has gone when there is nothing solid just under the Season, twice running.
        void CheckRoofs()
        {
            for (int n = Mathf.Min(ChecksPerFrame, spots.Count); n > 0; n--)
            {
                check = (check + 1) % spots.Count;
                var s = spots[check];
                if (s.state != State.There) continue;
                bool gone = s.building ? s.building.Collapsed : check != 0;
                if (!gone && (check == 0 || s.building.Ready))
                    gone = !Physics.Raycast(s.roof + Vector3.up * .8f, Vector3.down, out var hit, 2f, Player.World, QueryTriggerInteraction.Ignore)
                        || hit.collider.TryGetComponent(out Piece piece) && piece.IsBroken;
                if (gone && s.missed) { Change(check, State.Broken); continue; }
                if (s.missed == gone) continue;
                s.missed = gone;
                spots[check] = s;
            }
        }

        void Tell(int i)
        {
            using var w = new FastBufferWriter(16, Allocator.Temp);
            w.WriteValueSafe(1);
            w.WriteValueSafe((ushort)i);
            w.WriteValueSafe((byte)spots[i].state);
            foreach (var id in net.ConnectedClientsIds)
                if (id != 0) net.CustomMessagingManager.SendNamedMessage(channel, id, w, NetworkDelivery.ReliableFragmentedSequenced);
        }

        // A client asks until it gets the list of everything that has changed. The host answers whoever asks.
        void Receive(ulong sender, FastBufferReader r)
        {
            if (!replica)
            {
                if (!Ready) return;
                var changed = new List<int>();
                for (int i = 0; i < spots.Count; i++) if (spots[i].state != State.There) changed.Add(i);
                using var w = new FastBufferWriter(8 + changed.Count * 3, Allocator.Temp);
                w.WriteValueSafe(-changed.Count);
                foreach (int i in changed) { w.WriteValueSafe((ushort)i); w.WriteValueSafe((byte)spots[i].state); }
                net.CustomMessagingManager.SendNamedMessage(channel, sender, w, NetworkDelivery.ReliableFragmentedSequenced);
                return;
            }
            if (sender != NetworkManager.ServerClientId || !Ready) return;        // what is missed before Ready comes with the list
            r.ReadValueSafe(out int count);
            if (count <= 0) caughtUp = true;
            for (int n = Mathf.Min(Mathf.Abs(count), spots.Count); n > 0; n--)
            {
                r.ReadValueSafe(out ushort i);
                r.ReadValueSafe(out byte state);
                Change(i, (State)state);
            }
        }

        void Ask()
        {
            nextAsk = Time.unscaledTime + 1;
            using var w = new FastBufferWriter(4, Allocator.Temp);
            w.WriteValueSafe(0);
            net.CustomMessagingManager.SendNamedMessage(channel, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
        }

        // ---------------------------------------------------------------- What is seen
        void Update()
        {
            if (!Ready || spots.Count == 0 || net && !net.IsListening) return;
            if (!replica) CheckRoofs();
            else if (!caughtUp && Time.unscaledTime >= nextAsk) Ask();
            if (Time.unscaledTime >= nextLook) Look();
            if (shown == null) return;
            var turn = Quaternion.Euler(0, Time.time * 90, 0) * Quaternion.Euler(45, 0, 35);
            float bob = .15f * Mathf.Sin(Time.time * 2.5f);
            foreach (var t in shown)
                if (t.gameObject.activeSelf) { var gem = t.GetChild(0); gem.localRotation = turn; gem.localPosition = Vector3.up * bob; }
        }

        void Look()
        {
            nextLook = Time.unscaledTime + .4f;
            var me = Player.Instance;
            if (!me) return;
            Vector3 from = me.Flying ? me.FlightPosition : me.Position;
            close.Clear();
            int left = 0;
            float best = float.MaxValue;
            Nearest = -1;
            for (int i = 0; i < spots.Count; i++)
            {
                if (!Available(i)) continue;
                left++;
                float far = (spots[i].roof - from).sqrMagnitude;
                if (far < best) { best = far; Nearest = i; }
                if (far < ShownWithin * ShownWithin) close.Add(i);
            }
            Left = left;
            if (Application.isBatchMode) return;
            if (shown == null) MakeShown();
            close.Sort((a, b) => (spots[a].roof - from).sqrMagnitude.CompareTo((spots[b].roof - from).sqrMagnitude));
            for (int n = 0; n < Shown; n++)
            {
                bool on = n < close.Count;
                shown[n].gameObject.SetActive(on);
                if (!on) continue;
                shown[n].position = At(close[n]);
                gems[n].sharedMaterial = gemInk[Season(close[n])];
                beams[n].sharedMaterial = beamInk[Season(close[n])];
            }
        }

        void MakeShown()
        {
            shown = new Transform[Shown];
            gems = new MeshRenderer[Shown];
            beams = new MeshRenderer[Shown];
            gemInk = new Material[Seasons];
            beamInk = new Material[Seasons];
            var shader = Shader.Find("Sprites/Default");                          // unlit and see-through, and always in the build
            for (int i = 0; i < Seasons; i++)
            {
                var c = Colors[i];
                gemInk[i] = new Material(shader) { color = c };
                beamInk[i] = new Material(shader) { color = new Color(c.r, c.g, c.b, .28f) };
            }
            MeshRenderer Part(Transform parent, PrimitiveType shape, Vector3 at, Vector3 size)
            {
                var o = GameObject.CreatePrimitive(shape);
                DestroyImmediate(o.GetComponent<Collider>());
                o.transform.SetParent(parent, false);
                o.transform.localPosition = at;
                o.transform.localScale = size;
                var r = o.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                return r;
            }
            for (int n = 0; n < Shown; n++)
            {
                shown[n] = new GameObject("Season").transform;
                shown[n].SetParent(transform, false);
                gems[n] = Part(shown[n], PrimitiveType.Cube, Vector3.zero, Vector3.one * .75f);
                beams[n] = Part(shown[n], PrimitiveType.Cylinder, Vector3.up * 9, new Vector3(.35f, 9, .35f));
            }
        }

        internal bool WasTaken(int i) => Ready && spots[i].state == State.Taken;

        /// <summary>For the map: every one within this many metres that can still be taken.</summary>
        public IEnumerable<int> Close(int most)
        {
            for (int n = 0; n < close.Count && n < most; n++) yield return close[n];
        }
    }
}
