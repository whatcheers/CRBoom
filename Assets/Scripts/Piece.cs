using UnityEngine;

namespace AlliantTower
{
    /// <summary>One pre-cut part of the building. Only a BoxCollider until it breaks.</summary>
    [RequireComponent(typeof(BoxCollider))]
    public class Piece : MonoBehaviour
    {
        public PieceKind kind;
        public int floor;
        public float maxHealth = 100f;
        public Piece[] restsOn = new Piece[0];
        [Tooltip("How many of the pieces in Rests On must still be held for this one to stay up.")]
        public int minSupport = 1;
        public bool anchored;
        [HideInInspector] public bool ownsMesh;                                   // mesh made in play, to be freed with the piece

        const float MassPerCubicMetre = 300f, MinMass = 200f, MaxMass = 10000f;   // squeezed so PhysX never stacks extreme ratios
        const float FragmentMinMass = 40f;
        const float HardImpact = 8f, CrushPerMomentum = 1 / 100f;

        float damage;

        public float Health => IsBroken ? 0 : maxHealth - damage;
        public bool IsBroken { get; private set; }
        public bool IsFragment { get; set; }
        public bool Rammed { get; set; }                                          // knocked loose by the car: its landings raise no dust, which would blind the driver
        public Rigidbody Body { get; private set; }
        public BoxCollider Box { get; private set; }
        public BreakableWall Wall { get; set; }                                   // set on walls that chip, and on their fragments
        public StructureGraph Graph { get; set; }
        public StructureGraph Structure => IsFragment ? Wall.Graph : Graph;       // the building it belongs to
        public FloorMesh FloorMesh { get; set; }
        public int Index { get; set; }

        void Awake() { Box = GetComponent<BoxCollider>(); }

        public void TakeDamage(float amount, Vector3 push)
        {
            if (IsBroken) return;
            damage += amount;
            if (damage >= maxHealth) Break(push);
        }

        /// <summary>Turns the piece into loose debris moving at roughly the given velocity.</summary>
        public void Break(Vector3 push)
        {
            if (IsBroken) return;
            IsBroken = true;
            if (FloorMesh) FloorMesh.Unmerge();
            bool holed = Wall && !IsFragment && Wall.Shattered;                   // already in fragments: they fall one by one
            if (holed) Wall.DropAll(push);
            else Loosen(push);
            if (Graph) Graph.OnPieceBroken(this);
        }

        void Loosen(Vector3 push)
        {
            if (IsFragment) Wall.FragmentBroke(this);
            var debris = DebrisManager.Instance;
            if (debris) debris.ThawAround(Box.bounds);                            // debris lying on this piece has to fall too

            Vector3 size = Box.size;
            Body = gameObject.AddComponent<Rigidbody>();
            Body.mass = Mathf.Clamp(size.x * size.y * size.z * MassPerCubicMetre, IsFragment ? FragmentMinMass : MinMass, MaxMass);
            Body.sleepThreshold = .05f;
            Body.maxDepenetrationVelocity = 4f;
            Body.AddForce(push, ForceMode.VelocityChange);
            Body.AddTorque(Random.insideUnitSphere * Mathf.Min(IsFragment ? 5f : 1.5f, push.magnitude * .2f), ForceMode.VelocityChange);

            if (debris) debris.Register(this);
            if (DustEmitter.Instance) DustEmitter.Instance.Burst(Box.bounds, IsFragment ? 1 : 4);
        }

        /// <summary>Pushes a piece that is already loose.</summary>
        public void Shove(Vector3 push)
        {
            if (!Body) return;
            Thaw();
            Body.AddForce(push, ForceMode.VelocityChange);
        }

        public void Freeze() { if (Body) Body.isKinematic = true; }

        public void Thaw()
        {
            if (!Body) return;
            Body.isKinematic = false;
            Body.WakeUp();
        }

        /// <summary>Taken away by the debris cap.</summary>
        public void Remove()
        {
            Box.enabled = false;
            if (IsFragment && Wall)
            {
                Destroy(Body);
                Wall.FragmentGone(this);
            }
            else Destroy(gameObject);
        }

        void OnCollisionEnter(Collision hit)
        {
            if (!IsBroken || !Body || hit.contactCount == 0) return;
            float speed = hit.relativeVelocity.magnitude;
            if (speed < HardImpact) return;
            Vector3 at = hit.GetContact(0).point;
            if (DustEmitter.Instance && !Rammed) DustEmitter.Instance.Impact(at, speed);
            if (CameraShake.Instance) CameraShake.Instance.Shake(speed * (IsFragment ? .0005f : .004f), at);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, speed * Body.mass);
            if (hit.collider.TryGetComponent(out Piece other)) Crush(other, at, speed);
            else if (hit.collider.TryGetComponent(out BreakableBuilding building)) building.Struck(at, speed * Body.mass * CrushPerMomentum);
            else if (hit.collider.TryGetComponent(out Skywalk skywalk)) skywalk.TakeDamage(speed * Body.mass * CrushPerMomentum, Vector3.zero);
            if (Wall && !IsFragment && !Wall.Shattered && DebrisManager.Instance && DebrisManager.Instance.TakeShatter()) ShatterOnLanding();
        }

        // Falling debris breaks what it lands on
        void Crush(Piece other, Vector3 at, float speed)
        {
            if (other.IsBroken) return;
            if (!other.Structure || !other.Structure.crushing) return;
            float force = speed * Body.mass * CrushPerMomentum;
            if (other.Wall) other.Wall.Hit(at, 2f, force, 2f);
            else other.TakeDamage(force / other.Structure.crushResistance, Vector3.down * 2f);
        }

        void ShatterOnLanding()
        {
            Vector3 velocity = Body.linearVelocity;
            DebrisManager.Instance.Forget(this);
            Destroy(Body);
            Body = null;
            Wall.DropAll(velocity * .5f);
        }

        void OnDestroy()
        {
            if (ownsMesh && TryGetComponent(out MeshFilter f)) Destroy(f.sharedMesh);
        }
    }
}
