using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>Keeps loose pieces affordable: freezes the ones that came to rest, removes the oldest past the cap.</summary>
    public class DebrisManager : MonoBehaviour
    {
        public static DebrisManager Instance { get; private set; }

        public int maxDebris = 300;
        [Tooltip("Wall fragments are small and counted separately.")]
        public int maxFragments = 500;
        public int shattersPerFrame = 3;
        public float freezeInterval = .25f;

        readonly List<Piece> debris = new List<Piece>(), fragments = new List<Piece>();   // oldest first
        float nextFreeze;
        int shatters, shatterFrame, supportCursor;

        public int Count => debris.Count + fragments.Count;

        void Awake() { Instance = this; }

        public void Register(Piece p) { (p.IsFragment ? fragments : debris).Add(p); }

        public void Forget(Piece p) { debris.Remove(p); }

        /// <summary>Whether a wall may break up on landing: only while there is room, and a few per frame.</summary>
        public bool TakeShatter()
        {
            if (Time.frameCount != shatterFrame) { shatterFrame = Time.frameCount; shatters = 0; }
            return fragments.Count < maxFragments * .8f && shatters++ < shattersPerFrame;
        }

        void FixedUpdate()
        {
            Trim(debris, maxDebris);
            Trim(fragments, maxFragments);
            if (Time.time < nextFreeze) return;
            nextFreeze = Time.time + freezeInterval;
            FreezeResting(debris);
            FreezeResting(fragments);
            UnfreezeUnsupported(debris, 16);
            UnfreezeUnsupported(fragments, 16);
        }

        static bool HasSupportBelow(Piece p)
        {
            if (!p || !p.Box) return true;
            Bounds b = p.Box.bounds;
            // Probe a thin slab just beneath the piece's AABB (or overlapping its bottom half)
            Vector3 probeCenter = new Vector3(b.center.x, b.min.y - 0.15f, b.center.z);
            Vector3 probeHalf = new Vector3(Mathf.Max(0.15f, b.extents.x * 0.85f), 0.30f, Mathf.Max(0.15f, b.extents.z * 0.85f));
            foreach (var c in Physics.OverlapBox(probeCenter, probeHalf))
                if (c != p.Box && !c.isTrigger) return true;
            return false;
        }

        static void FreezeResting(List<Piece> list)
        {
            foreach (var p in list)
                if (p && p.Body && !p.Body.isKinematic && p.Body.IsSleeping() && HasSupportBelow(p)) p.Freeze();
        }

        void UnfreezeUnsupported(List<Piece> list, int budget)
        {
            int n = list.Count;
            if (n == 0) return;
            int checks = Mathf.Min(n, budget);
            for (int i = 0; i < checks; i++)
            {
                var p = list[(supportCursor++) % n];
                if (p && p.Body && p.Body.isKinematic && !HasSupportBelow(p))
                {
                    p.Thaw();
                    ThawAround(p.Box.bounds);
                }
            }
        }

        void Trim(List<Piece> list, int max)
        {
            int excess = list.Count - max;
            if (excess <= 0) return;
            for (int i = 0; i < excess; i++)
            {
                var p = list[i];
                if (!p) continue;
                Bounds b = p.Box.bounds;
                p.Remove();
                ThawAround(b);
                if (DustEmitter.Instance) DustEmitter.Instance.Burst(b, p.IsFragment ? 1 : 3);
            }
            list.RemoveRange(0, excess);
        }

        /// <summary>Frozen pieces do not notice when what they lie on goes away, so cascade-wake touching kinematic pieces.</summary>
        public void ThawAround(Bounds b)
        {
            var queue = new Queue<Bounds>();
            queue.Enqueue(b);
            int thawed = 0;
            while (queue.Count > 0 && thawed < 64)
            {
                Bounds cur = queue.Dequeue();
                foreach (var c in Physics.OverlapBox(cur.center, cur.extents + Vector3.one * .35f))
                {
                    if (c.TryGetComponent(out Piece p) && p.Body && p.Body.isKinematic)
                    {
                        p.Thaw();
                        thawed++;
                        if (p.Box) queue.Enqueue(p.Box.bounds);
                    }
                }
            }
        }
    }
}
