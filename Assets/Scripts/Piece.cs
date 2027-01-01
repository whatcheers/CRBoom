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
        [HideInInspector] public bool ragged;                                     // much of what you see sticks out of its box

        const float MassPerCubicMetre = 300f, MinMass = 200f, MaxMass = 10000f;   // squeezed so PhysX never stacks extreme ratios
        const float FragmentMinMass = 40f;
        const float HardImpact = 7f, MinMomentum = 2400f, CrushPerMomentum = .016f;
        static int fractureFrame, fractures;

        // Shared by all physics substeps of a rendered frame. Reserve slots for cross-building hits.
        static bool AllowFracture(bool external)
        {
            if (fractureFrame != Time.frameCount) { fractureFrame = Time.frameCount; fractures = 0; }
            if (fractures >= (external ? 6 : 3)) return false;
            fractures++;
            return true;
        }

        float damage;
        int latchCount;

        public float Health => IsBroken ? 0 : maxHealth - damage;
        public bool IsBroken { get; private set; }
        public bool IsFragment { get; set; }
        public bool IsChunk { get; internal set; }                                // split off a greater lump, see PieceFracture
        public bool IsLatched => latchCount > 0;
        internal void AddLatch() => latchCount++;
        internal void RemoveLatch() => latchCount = Mathf.Max(0, latchCount - 1);
        public bool SummitDebris { get; private set; }
        public float SummitPriority { get; private set; }
        public bool Rammed { get; set; }                                          // knocked loose by the car: its landings raise no dust, which would blind the driver
        public Rigidbody Body { get; private set; }
        public BoxCollider Box { get; private set; }
        public BreakableWall Wall { get; set; }                                   // set on walls that chip, and on their fragments
        public StructureGraph Graph { get; set; }
        public StructureGraph Structure => IsFragment ? Wall.Graph : Graph;       // the building it belongs to
        public FloorMesh FloorMesh { get; set; }
        public int Index { get; set; }
        internal int FragmentIndex;
        internal ulong NetworkKey;

        internal void ApplyReplica(bool gone)
        {
            if (!IsBroken)
            {
                if (FloorMesh) FloorMesh.Unmerge();
                Skin(false);
                if (IsFragment) transform.SetParent(transform.parent.parent, true);
                IsBroken = true;
                if (IsFragment) Wall.ReplicaFragment(this);
                else if (Graph) Graph.CountReplica(this);
            }
            if (gone)
            {
                Box.enabled = false;
                if (IsFragment) transform.localScale = Vector3.zero;
                else gameObject.SetActive(false);
            }
        }

        void Awake() { Box = GetComponent<BoxCollider>(); }

        MeshCollider skin;
        bool passable;
        internal bool twoSided;                                                   // people can be on either side of it, and its glass only faces one way
        Mesh both, outside;

        /// <summary>
        /// Whether people walk through it: a bare part out of sight behind real rooms. Everything else still meets it.
        /// Panes of the outer walls can hang on it; those still stop people.
        /// </summary>
        internal void Pass(bool on, Mesh panes = null)
        {
            passable = on;
            if (outside) Destroy(outside);
            outside = panes;
            if (panes) ragged = true;
            if (skin)
            {
                skin.sharedMesh = Shape();
                skin.excludeLayers = on && !outside ? ~0 : CedarRally.Player.World;
            }
            Box.excludeLayers = on || skin && skin.enabled ? 1 << CedarRally.Player.Layer : 0;
        }

        /// <summary>
        /// A ragged piece that stands or lies still is as solid for people as it looks. While it moves it is only its box.
        /// Rubble and cars always meet the box, so nothing jams or bursts apart when this changes.
        /// </summary>
        internal void Skin(bool on)
        {
            if (!ragged || !on && !skin) return;
            if (!skin)
            {
                skin = gameObject.AddComponent<MeshCollider>();
                skin.sharedMesh = Shape();
                skin.excludeLayers = passable && !outside ? ~0 : CedarRally.Player.World;
            }
            skin.enabled = on;
            Box.excludeLayers = on || passable ? 1 << CedarRally.Player.Layer : 0;
            if (!on) CedarRally.PlayerRagdoll.OnColliderReplaced(skin);
        }

        Mesh Shape()
        {
            if (outside) return outside;
            var shape = GetComponent<MeshFilter>().sharedMesh;
            if (!twoSided) return shape;
            return both ? both : both = BothSides(shape, from: shape.triangles);
        }

        internal static Mesh BothSides(Mesh shape, int[] from)
        {
            var tris = (int[])from.Clone();
            int n = tris.Length;
            System.Array.Resize(ref tris, n * 2);
            for (int i = 0; i < n; i += 3) { tris[n + i] = tris[i]; tris[n + i + 1] = tris[i + 2]; tris[n + i + 2] = tris[i + 1]; }
            var mesh = new Mesh { name = "Both sides", indexFormat = shape.indexFormat };
            mesh.SetVertices(shape.vertices);
            mesh.SetTriangles(tris, 0);
            return mesh;
        }

        public void TakeDamage(float amount, Vector3 push)
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (IsBroken) return;
            damage += amount;
            if (damage >= maxHealth) Break(push);
        }

        /// <summary>Rubble that was laid where it lies, without a body: blasts do not move it, they can only take it away.</summary>
        internal void Dumped() => IsBroken = true;

        /// <summary>Broken and at rest over there at once, without a body or a flight that anybody could follow.</summary>
        internal void Lay(Vector3 at, Quaternion turn)
        {
            IsBroken = true;
            if (FloorMesh) FloorMesh.Unmerge();
            Skin(false);
            if (Graph) Graph.OnPieceBroken(this);
            transform.SetPositionAndRotation(at, turn);
            DebrisManager.Instance.Laid(this);
            CedarRally.PlayerRagdoll.OnColliderReplaced(Box);
        }

        /// <summary>Turns the piece into loose debris moving at roughly the given velocity.</summary>
        public void Break(Vector3 push)
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (IsBroken) return;
            IsBroken = true;
            if (FloorMesh) FloorMesh.Unmerge();
            bool holed = Wall && !IsFragment && Wall.Shattered;                   // already in fragments: they fall one by one
            if (holed) Wall.DropAll(push);
            else Loosen(push);
            if (Graph) Graph.OnPieceBroken(this);
        }

        public void ReleaseSummit(Vector3 velocity, Vector3 angularVelocity, float priority)
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (IsBroken) return;
            IsBroken = true;
            SummitDebris = true;
            SummitPriority = priority;
            Loosen(velocity, angularVelocity);
        }

        void Loosen(Vector3 push, Vector3? spin = null)
        {
            if (CedarRally.DirtSite.Active && CedarRally.DirtSite.Active.Ready && !SummitDebris)
            {
                if (IsFragment && !IsLatched)
                {
                    var bounds = Box.bounds;
                    float vol = bounds.size.x * bounds.size.y * bounds.size.z;
                    float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                    if (vol < 1.2f && maxDim < 2.6f)
                    {
                        if (CedarRally.DirtSite.TryEmitMasonry(bounds, push, Wall.Materials, 1.0f))
                        {
                            var at = transform.position;
                            int seed = unchecked(at.GetHashCode() * 31 + FragmentIndex);
                            CedarRally.StructuralReplication.Cosmetic(this, at, push, seed);
                            Box.enabled = false;
                            Wall.FragmentBroke(this, cosmetic: true);
                            Wall.RetireCosmetic(this);
                            if (DustEmitter.Instance) DustEmitter.Instance.Burst(bounds, 1);
                            return;
                        }
                    }
                    else
                    {
                        CedarRally.DirtSite.TryEmitMasonry(bounds, push, Wall.Materials, 0.30f);
                    }
                }
                else if (!IsFragment && (kind == PieceKind.Column || kind == PieceKind.Slab))
                {
                    var mr = GetComponent<MeshRenderer>();
                    CedarRally.DirtSite.TryEmitMasonry(Box.bounds, push, mr ? mr.sharedMaterials : null, 0.18f);
                }
            }
            if (IsFragment && Wall.Small(this) && !IsLatched)
            {
                var at = transform.position;
                int seed = unchecked(at.GetHashCode() * 31 + FragmentIndex);
                CedarRally.StructuralReplication.Cosmetic(this, at, push, seed);
                CosmeticDebris.Emit(this, at, push, seed);
                Box.enabled = false;
                Wall.FragmentBroke(this);
                Wall.RetireCosmetic(this);
                return;
            }
            CedarRally.StructuralReplication.Detached(this);
            if (IsFragment) Wall.FragmentBroke(this);
            var debris = DebrisManager.Instance;
            if (debris && !SummitDebris && !DebrisManager.HeavyCollapse) debris.ThawAround(Box.bounds);   // with the whole plant coming down the support checks find it

            CreateBody();
            Body.linearVelocity = push;
            Body.angularVelocity = spin ?? DestructionSettings.Current.Spin(this, push.magnitude);
            CedarRally.PlayerRagdoll.OnPieceBodyReady(this);

            if (debris)
            {
                if (SummitDebris) debris.RegisterSummitLaunch(this);
                else debris.Register(this);
            }
            if (DustEmitter.Instance && !SummitDebris) DustEmitter.Instance.Burst(Box.bounds, IsFragment ? 1 : 4);
        }

        public bool Resting { get; internal set; }

        // What holds it while it rests, kept by DebrisManager
        internal Collider[] Props;
        internal Vector3[] PropsAt;                                               // middle of a box; where it lies on anything else
        internal bool Wedged;                                                     // held from the sides or from within a heap, not from straight below
        internal float NextRestCheck;
        internal int RestTries;

        internal void ReleaseBody()
        {
            if (!Resting || !Body) return;
            Destroy(Body);
            Body = null;
        }

        void CreateBody()
        {
            Skin(false);
            Vector3 size = Box.size;
            Body = gameObject.AddComponent<Rigidbody>();
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.mass = Mathf.Clamp(size.x * size.y * size.z * MassPerCubicMetre, IsFragment ? FragmentMinMass : MinMass, MaxMass);
            Body.sleepThreshold = .05f;
            Body.maxDepenetrationVelocity = 4f;
            Body.maxAngularVelocity = Mathf.Max(7, DestructionSettings.Current.spin);
            if (SummitDebris)
            {
                Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                Body.angularDamping = .4f;
            }
        }

        /// <summary>Split off a lump, and held where it was until the break reaches it.</summary>
        internal void BecomeChunk()
        {
            IsBroken = true;
            CreateBody();
            Body.interpolation = RigidbodyInterpolation.None;
            Body.isKinematic = true;
        }

        internal void ReplicaChunk() => IsBroken = true;

        /// <summary>A chunk of a lump that lay still: it lies still too, without a body.</summary>
        internal void LieDown()
        {
            IsBroken = true;
            DebrisManager.Instance.Laid(this);
        }

        /// <summary>Its chunks lie in its place. What rested on it finds them by itself.</summary>
        internal void Replaced()
        {
            if (Resting && DebrisManager.Instance) DebrisManager.Instance.Unbatch(this);
            Box.enabled = false;
            if (Body) Destroy(Body);
            Body = null;
            CedarRally.StructuralReplication.Gone(this);
            CedarRally.PlayerRagdoll.OnColliderReplaced(Box);
        }

        internal void LetGo(Vector3 velocity, Vector3 spin)
        {
            Body.position = transform.position;
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.linearVelocity = velocity;
            Body.angularVelocity = spin;
            CedarRally.PlayerRagdoll.OnPieceBodyReady(this);
            if (DebrisManager.Instance) DebrisManager.Instance.Register(this);
        }

        /// <summary>Pushes a piece that is already loose.</summary>
        public void Shove(Vector3 push)
        {
            Thaw();
            if (!Body || Body.isKinematic) return;
            // Blast after blast does not make it faster and faster
            Body.linearVelocity = Vector3.ClampMagnitude(Body.linearVelocity + push, Mathf.Max(Body.linearVelocity.magnitude, push.magnitude));
            Body.angularVelocity += DestructionSettings.Current.Spin(this, push.magnitude);
        }

        public void Freeze() { if (Body) Body.isKinematic = true; }

        public void Thaw()
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (Resting && DebrisManager.Instance)
            {
                if (!Body) CreateBody();
                else Body.interpolation = RigidbodyInterpolation.Interpolate;
                DebrisManager.Instance.Unbatch(this);
                CedarRally.StructuralReplication.Detached(this);
            }
            else if (!Body || Body.isKinematic) return; // flight controlled by DebrisManager
            Skin(false);
            Body.isKinematic = false;
            Body.WakeUp();
            CedarRally.PlayerRagdoll.OnPieceBodyReady(this);
        }

        /// <summary>Burnt away: whatever rested on it falls, but it leaves no rubble. It is only a picture afterwards, which the caller destroys.</summary>
        public bool Vaporise()
        {
            if (CedarRally.SessionManager.IsReplica || !Box.enabled) return false;
            if (!IsBroken)
            {
                IsBroken = true;
                if (FloorMesh) FloorMesh.Unmerge();
                Skin(false);
                if (IsFragment) Wall.FragmentBroke(this);
                if (Graph) Graph.OnPieceBroken(this);
            }
            else if (Resting && DebrisManager.Instance) DebrisManager.Instance.Unbatch(this);
            Bounds b = Box.bounds;
            Box.enabled = false;
            if (Body) Destroy(Body);
            Body = null;                                                          // the debris lists drop it for that
            if (DebrisManager.Instance) DebrisManager.Instance.ThawAround(b);
            CedarRally.StructuralReplication.Gone(this);
            CedarRally.PlayerRagdoll.OnColliderReplaced(Box);
            return true;
        }

        /// <summary>Taken away by the debris cap.</summary>
        public void Remove()
        {
            CedarRally.StructuralReplication.Gone(this);
            Box.enabled = false;
            if (IsFragment && Wall)
            {
                Destroy(Body);
                Wall.FragmentGone(this);
            }
            else Destroy(gameObject);
        }

        const float RubbleShake = .3f;                                            // the most that falling pieces together may shake the camera

        void OnCollisionEnter(Collision hit)
        {
            if (!IsBroken || !Body || Body.isKinematic || hit.contactCount == 0) return;
            var contact = hit.GetContact(0);
            // In this Unity player the incoming relative velocity projects positively onto the contact normal.
            float speed = Vector3.Dot(hit.relativeVelocity, contact.normal);
            if (speed < HardImpact) return;
            Vector3 at = contact.point;
            float momentum = speed * Body.mass;
            if (CedarRally.CamBotCrush.Owns(hit.rigidbody)) CedarRally.CamBotFight.Rubble(this, momentum, at, Mathf.Abs(hit.relativeVelocity.y));
            bool ground = !hit.rigidbody && contact.normal.y > .65f
                && !hit.collider.TryGetComponent<Piece>(out _);
            if (DustEmitter.Instance && !Rammed)
                DustEmitter.Instance.Impact(at, speed, ground && momentum > 12000f ? momentum : 0f);
            if (CameraShake.Instance) CameraShake.Instance.Shake(Mathf.Clamp(momentum / 260000f, .002f, .22f), at, RubbleShake);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, momentum);
            if (momentum < MinMomentum) return;

            float damage = momentum * CrushPerMomentum * DestructionSettings.Current.intensity;
            Vector3 push = -contact.normal * Mathf.Clamp(speed * .4f, 2f, 16f);
            if (hit.collider.TryGetComponent(out Piece other))
            {
                if (!other.IsBroken && other.Structure && other.Structure.crushing
                    && (!other.Wall || other.Wall.Shattered || damage >= BreakableWall.FragmentHealth)
                    && !(CedarRally.PlantBlast.Going && CedarRally.Places.InPenford(at))   // it all goes anyway
                    && AllowFracture(other.Structure != Structure))
                {
                    if (other.Wall) other.Wall.Hit(at, 2.5f, damage, push.magnitude);
                    else other.TakeDamage(damage / other.Structure.crushResistance, push);
                }
            }
            else if (hit.collider.TryGetComponent(out BreakableBuilding building))
            {
                if (!building.Ready && damage >= BreakableWall.FragmentHealth && AllowFracture(true))
                    building.Struck(at, damage);
            }
            else if (hit.collider.TryGetComponent(out Skywalk skywalk))
            {
                if (AllowFracture(true)) skywalk.TakeDamage(damage, push);
            }
            else if (hit.rigidbody && hit.rigidbody.TryGetComponent(out CedarRally.RallyCar car))
                car.DebrisStrike(damage);

            if (Wall && !IsFragment && !Wall.Shattered && DebrisManager.Instance && DebrisManager.Instance.TakeShatter(this)) ShatterOnLanding();
            else PieceFracture.Landed(this, at);
        }

        void ShatterOnLanding()
        {
            Vector3 velocity = Body.linearVelocity;
            DebrisManager.Instance.Forget(this);
            Destroy(Body);
            Body = null;
            Wall.DropAll(velocity * .5f);
            CedarRally.PlayerRagdoll.OnColliderReplaced(Box);
        }

        void OnDestroy()
        {
            CedarRally.StructuralReplication.Gone(this);
            if (both) Destroy(both);
            if (outside) Destroy(outside);
            if (ownsMesh && TryGetComponent(out MeshFilter f)) Destroy(f.sharedMesh);
        }
    }
}
