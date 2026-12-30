using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Lets the car smash through walls. RallyCar adds it to itself. What stands in the way is broken just before the car touches it,
    /// so the car keeps its speed, less what the wall costs. A building has to be split into pieces first, so that is started as the car heads for it.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class CarRam : MonoBehaviour
    {
        const float WallSpeed = 6f;                                               // m/s straight into a wall needed to go through it
        const float HoleRadius = 1.3f, Reach = 3f;                                // fragments this close to the bumper come out; farther ones are weakened
        const float LostPerFragment = .3f, LostPerColumn = 6f;                    // m/s
        const float ColumnDamage = 18f;                                           // per m/s; a column has 260 health, so one hit at about 52 km/h breaks it
        const float SecondsAhead = 2f, RestBetweenHits = .25f;
        const float PloughSeconds = .8f;                                          // how long after a crash loose pieces cannot jam the car

        static readonly Vector3 BodyCentre = new Vector3(0, .85f, 0), BodyHalf = new Vector3(.95f, .5f, 2.25f);

        readonly Collider[] near = new Collider[128];
        readonly Dictionary<Piece, float> nextHit = new Dictionary<Piece, float>();
        Rigidbody body;
        Collider[] own;
        Vector3 bodyCentre = BodyCentre, bodyHalf = BodyHalf;
        float massLossScale = 1f;
        float ploughUntil;

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            own = GetComponentsInChildren<Collider>();
            if (TryGetComponent(out RallyCar rc) && rc.parkedCarIndex >= 0)
            {
                Vector3 vb = rc.vehicleBounds;
                bodyCentre = new Vector3(0f, vb.y * 0.52f, 0f);
                bodyHalf = new Vector3(vb.x * 0.5f + 0.06f, Mathf.Max(0.5f, vb.y * 0.36f), vb.z * 0.5f + 0.06f);
            }
            massLossScale = Mathf.Clamp(Mathf.Sqrt(1431f / Mathf.Max(body.mass, 500f)), 0.55f, 1.25f);
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.CarRam);
#endif
            if (NetworkVehicle.IsClientReplica) return;
            Vector3 v = body.linearVelocity;
            v.y = 0;
            float speed = v.magnitude;
            if (speed < WallSpeed) return;
            LookAhead(v / speed, speed);

            // The space the body takes up over the next two steps
            Vector3 centre = body.position + body.rotation * bodyCentre + v * Time.fixedDeltaTime;
            Vector3 half = bodyHalf + Vector3.one * .05f + new Vector3(0, 0, speed * Time.fixedDeltaTime);
            int count = Physics.OverlapBoxNonAlloc(centre, half, near, body.rotation);
            float lost = 0;
            for (int i = 0; i < count; i++)
                if (near[i] && near[i].enabled && near[i] is not MeshCollider && near[i].TryGetComponent(out Piece piece)) lost += Meet(piece, centre, v);
            if (lost > 0) body.linearVelocity -= v / speed * Mathf.Min(lost * massLossScale, speed * .6f);
        }

        void LookAhead(Vector3 direction, float speed)
        {
            if (Physics.SphereCast(body.position + Vector3.up * 1.2f, .8f, direction, out var hit, speed * SecondsAhead + 5)
                && Vector3.Dot(-hit.normal, direction) * speed > WallSpeed && hit.collider.TryGetComponent(out BreakableBuilding building)) building.Prepare();
        }

        // Returns the speed it costs
        float Meet(Piece piece, Vector3 centre, Vector3 v)
        {
            if (piece.IsBroken)
            {
                if (piece.Resting) piece.Thaw();
                if (!piece.Body || piece.Body.isKinematic) return 0;
                if (Time.time < ploughUntil) Plough(piece, v);
                return 0;
            }
            if (!piece.Structure || piece.kind == PieceKind.Slab) return 0;
            Vector3 at = piece.Box.ClosestPoint(centre);
            if (piece.Wall)
            {
                var wall = piece.Wall;
                float into = Mathf.Abs(Vector3.Dot(v, Facing(piece)));
                if (into < WallSpeed) return 0;                                   // only scraping along it
                int before = wall.Holding;
                Vector3 bumper = at - v.normalized * .4f;                         // from a little behind, so the fragments fly forward
                wall.Hit(bumper, Reach, BreakableWall.FragmentHealth / (1 - (HoleRadius + .4f) / Reach) + 1, into * .9f);
                int broke = before - wall.Holding;
                if (broke > 0) Crash(at, into, broke);
                return broke * LostPerFragment;
            }

            if (nextHit.TryGetValue(piece, out float ready) && Time.time < ready) return 0;
            Vector3 toward = piece.Box.bounds.center - centre;
            toward.y = 0;
            float closing = Vector3.Dot(v, toward.normalized);
            if (closing < WallSpeed) return 0;
            nextHit[piece] = Time.time + RestBetweenHits;
            piece.TakeDamage(closing * ColumnDamage, v * .4f);
            if (!piece.IsBroken) return 0;                                        // it holds, and the car runs into it
            nextHit.Remove(piece);
            Crash(at, closing, 8);
            return LostPerColumn;
        }

        // Pieces of a wall caught between the car and the next column would stop it, so they pass through it, carried along
        void Plough(Piece piece, Vector3 v)
        {
            foreach (var c in own) if (c && c.enabled) Physics.IgnoreCollision(c, piece.Box);
            piece.Rammed = true;
            Vector3 slow = v * .6f - piece.Body.linearVelocity;
            slow.y = 0;
            if (Vector3.Dot(slow, v) > 0) piece.Shove(slow);
        }

        // A wall is thinnest from front to back
        static Vector3 Facing(Piece piece)
        {
            Transform t = piece.Wall.transform;
            Vector3 size = piece.Wall.GetComponent<BoxCollider>().size;
            return size.x < size.z ? t.right : t.forward;
        }

        void Crash(Vector3 at, float speed, int pieces)
        {
            ploughUntil = Time.time + PloughSeconds;
            if (CameraShake.Instance) CameraShake.Instance.Shake(Mathf.Min(.5f, speed * .02f), at);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, pieces * 250 * speed);
            if (TryGetComponent(out CarAudio sound)) sound.Bump(at, speed * .7f);
        }

        // The building was not split in time: remember the blow, so the wall opens as soon as it is
        void OnCollisionEnter(Collision hit)
        {
            if (NetworkVehicle.IsClientReplica) return;
            if (hit.contactCount == 0 || !hit.collider.TryGetComponent(out BreakableBuilding building) || building.Ready) return;
            var contact = hit.GetContact(0);
            float into = Mathf.Abs(Vector3.Dot(hit.relativeVelocity, contact.normal));
            if (into < WallSpeed || contact.normal.y > .7f) return;
            building.Hit(contact.point, Reach, BreakableWall.FragmentHealth / (1 - HoleRadius / Reach) + 1, into * .5f);
        }
    }
}
