using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>A tracked machine the player can climb into. The soil works for one of them at a time: the one being driven, or the last one that was.</summary>
    public abstract class HeavyMachine : MonoBehaviour
    {
        static readonly List<HeavyMachine> all = new();
        public static IReadOnlyList<HeavyMachine> All => all;
        /// <summary>The machine whose blade or bucket the soil feels.</summary>
        public static HeavyMachine Working { get; private set; }
        const float Reach = 2.5f;

        protected DirtSite site;
        public Rigidbody Body { get; protected set; }
        public Player Driver { get; protected set; }
        /// <summary>A test holds the levers.</summary>
        public bool Remote;
        public bool Driven => Driver || Remote;
        public abstract string Label { get; }
        /// <summary>Where it digs.</summary>
        public virtual Vector3 WorkPoint => transform.position;
        internal abstract Collider Shell { get; }
        protected float usualView;
        protected readonly RaycastHit[] hits = new RaycastHit[64];

        protected virtual void OnEnable() { all.Add(this); if (!Working) Working = this; }
        protected virtual void OnDisable() { all.Remove(this); if (Working == this) Working = all.Count > 0 ? all[0] : null; }
        /// <summary>Call every frame: whoever is driven gets the soil.</summary>
        protected bool OwnsSoil() { if (Driven) Working = this; return Working == this; }

        public static HeavyMachine InReach(Player p)
        {
            if (!p || !p.IsLocal || !p.Aiming || p.Dead || SessionManager.Online) return null;
            var chest = p.transform.position + Vector3.up * .8f; HeavyMachine best = null; float near = Reach;
            foreach (var m in all) { if (m.Driver) continue; float d = Vector3.Distance(m.Shell.ClosestPoint(chest), chest); if (d < near) { near = d; best = m; } }
            return best;
        }
        public virtual void TakeSeat(Player p) { Driver = p; var lens = p.fly ? p.fly.GetComponentInChildren<Camera>() : null; if (lens) usualView = lens.fieldOfView; }
        public virtual void LeaveSeat() { var lens = Driver && Driver.fly ? Driver.fly.GetComponentInChildren<Camera>() : null; if (lens && usualView > 0) lens.fieldOfView = usualView; Driver = null; }

        static readonly Vector3[] Ways = { new(-2.3f, 0, -.6f), new(2.3f, 0, -.6f), new(0, 0, -3.4f), new(-2.6f, 0, 2.5f), new(2.6f, 0, 2.5f) };
        /// <summary>Where the driver climbs down: the first side with room.</summary>
        public Vector3 DoorStep()
        {
            Physics.SyncTransforms();
            foreach (var way in Ways)
            {
                var from = transform.position + Quaternion.Euler(0, transform.eulerAngles.y, 0) * way + Vector3.up * 2.6f;
                if (PlayableArea.Contains(from) && Player.Ground(from, 6, out var ground) && Player.Clear(ground)) return ground + Vector3.up * .05f;
            }
            return transform.position + Vector3.up * 3.2f;                          // hemmed in: onto the roof
        }

        public abstract void Put(Vector3 at, float heading);
        /// <summary>The tracks carry it, so its bodywork must not touch the ground as well.</summary>
        public abstract void PassThrough(Collider ground);
        public abstract void DrawHud(float sw, float sh);
        protected static string DriveKeys => Keys.Label(Bind.MachineForward, Bind.MachineLeft, Bind.MachineBack, Bind.MachineRight);

        protected virtual bool Mine(Rigidbody r) => r == Body;
        /// <summary>Height of the ground, and of what cannot be dug under it.</summary>
        protected float Under(Vector3 at, out float bed, out bool dirt)
        {
            dirt = false;
            if (site.Contains(at)) { bed = site.Soil.BedAt(at); float top = site.Soil.TopAt(at); dirt = top - bed > .06f; return top; }
            int n = Physics.RaycastNonAlloc(at + Vector3.up * 1.2f, Vector3.down, hits, 6, Player.World, QueryTriggerInteraction.Ignore); float best = float.MinValue;
            for (int i = 0; i < n; i++) if (!(hits[i].collider.attachedRigidbody is { } r && Mine(r)) && hits[i].normal.y > .3f && hits[i].point.y > best) best = hits[i].point.y;
            // Sunk below the road in one long frame, or the ray found only rubble: the map still knows where the ground is
            if (best < at.y - .3f && site.City.HeightAt(at.x, at.z) is { } map && map > best && map < at.y + 4) best = map;
            return bed = best;
        }

        float under, rolled;                                                        // s below the ground; s on its roof or side
        /// <summary>Rolled over or thrown through the ground: after a while it stands on top again, where it went down.</summary>
        protected void Surface(float h)
        {
            var at = Body.worldCenterOfMass; float? ground = site.Contains(at) ? site.Soil.BedAt(at) : site.City.HeightAt(at.x, at.z);
            bool lost = ground is { } g && at.y < g - .5f;
            // On a road that runs under something, the map's ground can be overhead: there it stands on something
            if (lost && !site.Contains(at)) { int n = Physics.RaycastNonAlloc(at, Vector3.down, hits, 6, Player.World, QueryTriggerInteraction.Ignore); for (int i = 0; i < n; i++) if (!(hits[i].collider.attachedRigidbody is { } r && Mine(r))) lost = false; }
            under = lost ? under + h : 0;
            rolled = !lost && Body.rotation * Vector3.up is { y: < .3f } && Body.linearVelocity.sqrMagnitude < 1 ? rolled + h : 0;
            if (rolled > 3) { Debug.Log($"DIRT {Label} was on its roof, stood up"); rolled = 0; Put(Body.worldCenterOfMass + Vector3.up * .3f, Body.rotation.eulerAngles.y); return; }
            if (under < .5f) return;
            under = 0; var spot = new Vector3(at.x, (site.Contains(at) ? Mathf.Max(ground.Value, site.Soil.TopAt(at)) : ground.Value) + .3f, at.z);
            Debug.Log($"DIRT {Label} was {ground.Value - at.y:0.0} m under the ground, put back at {spot}"); Put(spot, Body.rotation.eulerAngles.y);
        }
    }
}
