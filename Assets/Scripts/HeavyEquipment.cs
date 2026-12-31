using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Low-speed structural failure under a powered blade. PhysX supplies the reaction force.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class HeavyEquipment : MonoBehaviour
    {
        public int BrokenFragments { get; private set; }
        public BreakableBuilding LastBreach { get; private set; }
        public int BrokenColumns { get; private set; }

        // One load per wall even after it has split into many separate colliders.
        struct Load
        {
            public Piece target;
            public Vector3 point;
            public float impulse, accumulated;
        }

        readonly List<Load> loads = new(8);
        readonly Collider[] nearby = new Collider[64];
        BoxCollider plate;

        public void Drive(BoxCollider blade, float forwardForceNewtons)
        {
            plate = blade;
            if (!blade || !blade.enabled || SessionManager.IsReplica || forwardForceNewtons <= 0)
            {
                loads.Clear();
                return;
            }

            // Prepare the shell before touching it. An overlap still finds a building
            // when the blade is already stopped against its unsplit mesh.
            var centre = blade.transform.TransformPoint(blade.center);
            var ahead = transform.forward;
            var half = Vector3.Scale(blade.size, blade.transform.lossyScale) * .5f;
            half.z += 2f;
            int count = Physics.OverlapBoxNonAlloc(centre + ahead * 2, half, nearby,
                transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (nearby[i] && nearby[i].TryGetComponent(out BreakableBuilding shell) && !shell.sturdy)
                    shell.Prepare();

            // Spend at most the traction available this step, even in a corner or
            // on the first impact. Never apply a second impulse to the machine.
            float total = 0, dt = Time.fixedDeltaTime;
            foreach (var load in loads) total += load.impulse;
            float share = total > 0 ? Mathf.Min(1, forwardForceNewtons * dt / total) : 0;
            for (int i = loads.Count - 1; i >= 0; i--)
            {
                var load = loads[i];
                var p = load.target;
                if (!p || p.IsBroken || !p.Structure || load.impulse <= 0)
                {
                    loads.RemoveAt(i);
                    continue;
                }
                float force = load.impulse * share / dt;
                float resistance = Mathf.Max(.5f, p.Structure.crushResistance);
                if (p.Wall)
                {
                    // Hit ignores sub-threshold damage on an intact panel. Store the
                    // excess above yield until a local fracture can actually form.
                    load.accumulated += Mathf.Max(0, force / resistance - 8000f) * dt;
                    if (load.accumulated >= 32000f)
                    {
                        var wall = p.Wall;
                        int before = wall.Holding;
                        // Release the crushed material ahead of the blade instead of
                        // leaving interlocked boxes at rest in the original wall.
                        float release = Mathf.Min(2.5f, load.accumulated / 16000f);
                        wall.Hit(load.point - ahead * .4f, 3.6f, 2.6f * BreakableWall.FragmentHealth, release);
                        if (before > wall.Holding)
                        {
                            LastBreach = p.Structure.Building;
                            BrokenFragments += before - wall.Holding;
                        }
                        load.accumulated = 0;
                    }
                }
                else
                {
                    // At ~140 kN total grip, two ordinary 260 HP posts take
                    // about three seconds together. Reinforced frames can still stall it.
                    float excess = force / resistance - 32000f;
                    if (excess > 0)
                    {
                        p.TakeDamage(excess * dt * .0025f, Vector3.zero);
                        if (p.IsBroken) BrokenColumns++;
                    }
                }
                load.impulse = 0;
                loads[i] = load;
            }
        }

        void OnCollisionEnter(Collision hit) => Record(hit);
        void OnCollisionStay(Collision hit) => Record(hit);

        void Record(Collision hit)
        {
            if (!plate || SessionManager.IsReplica || !hit.collider.TryGetComponent(out Piece p)) return;
            var ahead = transform.forward;
            for (int i = 0; i < hit.contactCount; i++)
            {
                var contact = hit.GetContact(i);
                if (contact.thisCollider != plate || Vector3.Dot(contact.normal, ahead) > -.35f) continue;
                if (p.IsBroken)
                {
                    if (p.Resting) p.Thaw();
                    return;
                }
                if (p.kind == PieceKind.Slab || (!p.Wall && p.kind != PieceKind.Column)) return;
                if (!p.Structure || (p.Structure.Building && p.Structure.Building.sturdy)) return;
                var target = p.Wall ? p.Wall.ParentPiece : p;
                float impulse = Mathf.Abs(Vector3.Dot(hit.impulse, ahead));
                if (impulse <= 0) return;
                int index = 0;
                while (index < loads.Count && loads[index].target != target) index++;
                if (index == loads.Count) loads.Add(new Load { target = target });
                var load = loads[index];
                var point = p.Box.ClosestPoint(plate.bounds.center);
                load.point = Vector3.Lerp(load.point, point, impulse / (load.impulse + impulse));
                load.impulse += impulse;
                loads[index] = load;
                return; // Collision.impulse is already summed over all contact points.
            }
        }
    }
}
