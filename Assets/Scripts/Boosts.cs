using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// A few point multipliers on downtown roofs. One that is taken, or whose roof breaks, comes back later on another roof.
    /// The host picks the roofs and sends them, so nothing has to match between machines.
    /// </summary>
    public sealed class Boosts : MonoBehaviour
    {
        public const int Count = 6;
        const float Hover = 1.2f, Reach = 2.4f, Apart = 90f, BackAfter = 30f;     // m above the roof; m from the hips; m; s
        const float Lowest = 8f, Highest = 60f;                                   // m above the street
        const float SearchMilliseconds = 3f;
        public static readonly Color Gold = new(1f, .78f, .16f);

        struct Spot : INetworkSerializeByMemcpy { public Vector3 at; public bool there; }
        struct Roof { public Vector3 at; public BreakableBuilding building; }

        readonly Spot[] spots = new Spot[Count];
        readonly BreakableBuilding[] under = new BreakableBuilding[Count];
        readonly float[] due = new float[Count];
        readonly int[] missed = new int[Count];
        readonly List<Roof> roofs = new();
        bool replica, dealt;
        float nextCheck;
        Transform[] shown;
        Material ink, glow;

        public bool Ready { get; private set; }
        public int Roofs => roofs.Count;
        public bool There(int i) => Match.Active && spots[i].there;
        public Vector3 At(int i) => spots[i].at;
        /// <summary>The nearest one that can be taken, or -1.</summary>
        public int Nearest(Vector3 from)
        {
            int best = -1;
            float least = float.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                if (!There(i) || (spots[i].at - from).sqrMagnitude >= least) continue;
                least = (spots[i].at - from).sqrMagnitude;
                best = i;
            }
            return best;
        }

        internal void Initialize(bool client)
        {
            replica = client;
            if (!replica) StartCoroutine(Find());
        }

        void OnDestroy()
        {
            if (ink) Destroy(ink);
            if (glow) Destroy(glow);
        }

        IEnumerator Find()
        {
            while (!Player.Instance) yield return null;
            Vector3 middle = Player.Instance.DowntownStart;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude))
            {
                if (!b) continue;
                var bounds = b.GetComponent<MeshRenderer>().bounds;
                Vector3 off = bounds.center - middle;
                off.y = 0;
                if (off.magnitude < Match.ArenaRadius && Rooftops.Top(b, bounds, out var roof)
                    && roof.y - b.streetY is >= Lowest and <= Highest) roofs.Add(new Roof { at = roof, building = b });
                if (clock.Elapsed.TotalMilliseconds < SearchMilliseconds) continue;
                yield return null;
                clock.Restart();
            }
            Ready = true;
            Debug.Log($"BOOSTS {roofs.Count} roofs to choose from");
            if (dealt) Deal();
        }

        /// <summary>Puts all of them out afresh. Host only.</summary>
        internal void Deal()
        {
            dealt = true;
            if (!Ready) return;
            for (int i = 0; i < Count; i++) spots[i].there = false;
            for (int i = 0; i < Count; i++) Put(i);
        }

        void Put(int i)
        {
            for (int tries = 0; tries < 80 && roofs.Count > 0; tries++)
            {
                var roof = roofs[Random.Range(0, roofs.Count)];
                if (!roof.building || roof.building.Collapsed || !Solid(roof.at)) continue;
                Vector3 at = roof.at + Vector3.up * Hover;
                bool crowded = (at - spots[i].at).sqrMagnitude < 1;               // not the same roof again
                for (int j = 0; j < Count; j++)
                    if (spots[j].there && (spots[j].at - at).sqrMagnitude < Apart * Apart * (tries < 40 ? 1 : .2f)) crowded = true;
                if (crowded) continue;
                spots[i] = new Spot { at = at, there = true };
                under[i] = roof.building;
                missed[i] = 0;
                return;
            }
            due[i] = SessionManager.Clock + 5;
        }

        static bool Solid(Vector3 roof) =>
            Physics.Raycast(roof + Vector3.up * .8f, Vector3.down, out var hit, 2f, Player.World, QueryTriggerInteraction.Ignore)
            && !(hit.collider.TryGetComponent(out Piece piece) && piece.IsBroken);

        /// <summary>Takes one within reach of these hips. Host only.</summary>
        internal bool Take(Vector3 hips)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!There(i) || (spots[i].at - hips).sqrMagnitude > Reach * Reach) continue;
                Remove(i);
                Chime(i);
                return true;
            }
            return false;
        }

        void Remove(int i)
        {
            spots[i].there = false;
            due[i] = SessionManager.Clock + BackAfter;
        }

        void Chime(int i)
        {
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), spots[i].at, .5f, 1.7f, 25);
        }

        void Update()
        {
            if (!replica && Match.Active && Ready && Time.time >= nextCheck)
            {
                nextCheck = Time.time + .25f;
                for (int i = 0; i < Count; i++)
                {
                    if (!spots[i].there) { if (SessionManager.Clock >= due[i]) Put(i); continue; }
                    bool gone = !under[i] || under[i].Collapsed || !Solid(spots[i].at - Vector3.up * Hover);
                    missed[i] = gone ? missed[i] + 1 : 0;                         // a building being split has no roof for a moment
                    if (missed[i] >= 4 && !(under[i] && under[i].Started && !under[i].Ready)) Remove(i);
                }
            }
            if (!Application.isBatchMode) Draw();
        }

        void Draw()
        {
            if (shown == null) MakeShown();
            var turn = Quaternion.Euler(0, Time.time * 90, 0) * Quaternion.Euler(45, 0, 35);
            for (int i = 0; i < Count; i++)
            {
                if (shown[i].gameObject.activeSelf != There(i)) shown[i].gameObject.SetActive(There(i));
                if (!There(i)) continue;
                shown[i].position = spots[i].at;
                shown[i].GetChild(0).localRotation = turn;
            }
        }

        void MakeShown()
        {
            shown = new Transform[Count];
            var shader = Shader.Find("Sprites/Default");                          // unlit and see-through, and always in the build
            ink = new Material(shader) { color = Gold };
            glow = new Material(shader) { color = new Color(Gold.r, Gold.g, Gold.b, .3f) };
            void Part(Transform parent, PrimitiveType shape, Vector3 at, Vector3 size, Material mat)
            {
                var o = GameObject.CreatePrimitive(shape);
                DestroyImmediate(o.GetComponent<Collider>());
                o.transform.SetParent(parent, false);
                o.transform.localPosition = at;
                o.transform.localScale = size;
                var r = o.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            for (int i = 0; i < Count; i++)
            {
                shown[i] = new GameObject("Multiplier").transform;
                shown[i].SetParent(transform, false);
                Part(shown[i], PrimitiveType.Cube, Vector3.zero, Vector3.one * 1.1f, ink);
                Part(shown[i], PrimitiveType.Cylinder, Vector3.up * 40, new Vector3(.7f, 40, .7f), glow);
                shown[i].gameObject.SetActive(false);
            }
        }

        internal void Write(FastBufferWriter w)
        {
            foreach (var s in spots) w.WriteValueSafe(s);
        }

        internal void Read(FastBufferReader r)
        {
            for (int i = 0; i < Count; i++)
            {
                r.ReadValueSafe(out Spot s);
                bool taken = spots[i].there && !s.there;
                spots[i] = s;
                if (taken && Match.Active) Chime(i);
            }
        }
    }
}
