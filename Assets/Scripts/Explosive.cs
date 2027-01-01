using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    public class Explosive : MonoBehaviour
    {
        public float radius = 8f;
        public float damage = 500f;
        public float pushSpeed = 14f;
        public float hurt = 120f;                                                 // health lost right beside it
        /// <summary>Who set it off, for the score.</summary>
        public CedarRally.Player By { get; set; }

        /// <summary>The way it was flying, or zero for a charge. The building goes over towards where it came from.</summary>
        public Vector3 Way { get; set; }

        /// <summary>Where the shooter stood when he fired a rocket. Null for a charge. Inside a building, or shut in by rubble, it gets him out instead of burying him.</summary>
        public Vector3? From { get; set; }

        /// <summary>Stuck to a parked car or a street thing that has no body yet. It rides along once that is thrown.</summary>
        public bool Loose { get; set; }
        static readonly List<Explosive> live = new List<Explosive>();
        void OnEnable() => live.Add(this);
        void OnDisable() => live.Remove(this);

        /// <summary>This has just been thrown: the charges on it go with it.</summary>
        public static void Ride(BoxCollider thrown)
        {
            var box = new Bounds(thrown.center, thrown.size + Vector3.one * .8f);
            foreach (var e in live)
                if (e.Loose && box.Contains(thrown.transform.InverseTransformPoint(e.transform.position)))
                {
                    e.Loose = false;
                    e.transform.SetParent(thrown.transform, true);
                }
        }

        public static bool SafeInside = true;                                     // off: rockets from inside do what any other blast does
        public static float ClearReach = 3.5f;                                    // m from his own blast that loose rubble turns to dust, when he is inside or shut in
        public static float ClearWithin = 12f;                                    // m from him: what he shoots farther off is not in his way, and breaks up like any other
        public static float ShutReach = 5f;                                       // m each way at chest height that is looked at to see whether he is shut in
        public static int ShutSides = 6;                                          // of 8 ways: this many blocked, one by rubble at least, is shut in

        const float RoofLook = 60f;                                               // m straight up for a floor or roof over him
        static readonly RaycastHit[] above = new RaycastHit[32];

        const float CarReach = 1.3f, CarPush = .9f;                              // cars are thrown from farther off, but slower than rubble

        public void Detonate() => Detonate(null);

        public void Detonate(CedarRally.PlayerWalk rocketOwner)
        {
            if (CedarRally.SessionManager.IsReplica) { Destroy(gameObject); return; }
            Vector3 center = transform.position;
            CedarRally.Match.Remember(center, By);
            // Cover counts as it stood before this blast took it away
            var exposed = new HashSet<CedarRally.Player>();
            foreach (var player in CedarRally.PlayerRegistry.ConnectedPlayers)
                if (player && (CedarRally.Match.Middle(player) - center).sqrMagnitude < radius * radius * 2 && Exposed(player, center)) exposed.Add(player);
            foreach (var hit in Physics.OverlapSphere(center, radius))
                if (hit.enabled && hit.TryGetComponent(out BreakableBuilding building))
                {
                    building.Prepare();
                    // Baked colliders participate in Damage below. Only queued splits need a replay.
                    if (!building.Ready) building.Hit(center, radius, damage, pushSpeed, Way, From);
                }
            foreach (var hit in Physics.OverlapSphere(center, radius * .5f))
                if (hit.TryGetComponent(out Skywalk skywalk)) skywalk.Fall(Vector3.zero);
            Damage(center, radius, damage, pushSpeed, null, Way, From);
            CedarRally.CamBotFight.Blast(center, radius, damage);
            ThrowCars(center);
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(center, radius, pushSpeed);
            if (RiverPhysics.Instance) RiverPhysics.Instance.OnExplosion(center, radius);
            var shooter = rocketOwner ? rocketOwner.GetComponent<CedarRally.Player>() : null;
            var jumper = shooter && shooter.Aiming ? shooter : null;
            foreach (var player in CedarRally.PlayerRegistry.ConnectedPlayers)
            {
                // The story keeps him from harm, but his own C5 and rockets still throw him while he has the controls
                if (!player || CedarRally.Campaign.Immune && player.IsLocal && (player != By && player != jumper || CedarRally.Campaign.Watching)) continue;
                if (player == jumper)
                {
                    CedarRally.Match.Splash(player, By, center, radius, hurt, exposed.Contains(player), true);
                    if (player.Dead) player.Blast(center, radius, pushSpeed, By);
                    else rocketOwner.RocketJump(center, radius, pushSpeed);
                }
                else if (CedarRally.SessionManager.AllowKnockback && (player == By || CedarRally.Match.SafeLeft(player.PlayerId) <= 0))
                {
                    if (CedarRally.Match.Splash(player, By, center, radius, hurt, exposed.Contains(player), From.HasValue)) player.Blast(center, radius, pushSpeed, By);
                    else player.Shove(center, radius, pushSpeed);
                }
            }
            CedarRally.Campaign.Blast(center, radius);
            CedarRally.NetworkWeapons.Blast(center, radius, false, jumper, pushSpeed);
            Effects(center, radius);
            Destroy(gameObject);
        }

        static bool Exposed(CedarRally.Player player, Vector3 center) =>
            !Physics.Linecast(center, CedarRally.Match.Middle(player), out var hit, CedarRally.Player.World, QueryTriggerInteraction.Ignore)
            || player.Car && hit.collider.transform.IsChildOf(player.Car.transform);

        internal static void Effects(Vector3 center, float radius)
        {
            CedarRally.MatchOverview.Note(center);
            CedarRally.FlockCameras.Blast(center, radius, 14);                    // a client only hears of a blast here
            if (DustEmitter.Instance) DustEmitter.Instance.Explosion(center, radius);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.9f, center);
            if (GameAudio.Instance) GameAudio.Instance.Explosion(center, radius);
        }

        void ThrowCars(Vector3 center)
        {
            float reach = radius * CarReach;
            var cars = new HashSet<Rigidbody>();
            foreach (var hit in Physics.OverlapSphere(center, reach))
            {
                var body = hit.attachedRigidbody;
                if (!body || !body.GetComponent<CedarRally.RallyCar>() || !cars.Add(body)) continue;
                Vector3 near = hit is WheelCollider ? body.worldCenterOfMass : hit.ClosestPoint(center);
                float force = 1 - Vector3.Distance(center, near) / reach;
                if (force <= 0) continue;
                Vector3 away = body.worldCenterOfMass - center;
                away.y = 0;
                Vector3 push = (away.normalized + Vector3.up * .7f) * (pushSpeed * CarPush * force);
                body.AddForce(push, ForceMode.VelocityChange);
                body.AddTorque(Vector3.Cross(Vector3.up, away.normalized) * (2.2f * force) + Random.insideUnitSphere * force, ForceMode.VelocityChange);
            }
        }

        /// <param name="only">Limits the damage to one building, for blasts that had to wait for it. Null for everything.</param>
        public static void Damage(Vector3 center, float radius, float damage, float pushSpeed, StructureGraph only, Vector3 way = default, Vector3? from = null)
        {
            // His own building keeps its columns and floors, and the walls he opens do not count towards a storey giving way
            StructureGraph home = SafeInside && from.HasValue ? Under(from.Value) : null;
            bool clears = SafeInside && from.HasValue && (from.Value - center).sqrMagnitude < ClearWithin * ClearWithin && (home || Shut(from.Value));
            StructureGraph.Spared = home;
            var struck = new HashSet<StructureGraph>();
            var chunks = new List<(Piece piece, float falloff, Vector3 push)>();
            var again = new List<(Piece piece, float falloff, Vector3 push)>();
            // What the rocket ran into comes before everything else that lies against it
            Piece struckPiece = way != Vector3.zero && Physics.Raycast(center - way * .5f, way, out var face, 1.5f, CedarRally.Player.World, QueryTriggerInteraction.Ignore)
                && face.collider.TryGetComponent(out Piece ahead) ? ahead : null;
            var walls = new HashSet<BreakableWall>();                             // a wall takes the blast once, however many fragments it has
            foreach (var hit in Physics.OverlapSphere(center, radius))
            {
                if (hit is MeshCollider || !hit.TryGetComponent(out Piece piece)) continue;   // each piece once, by its box
                var graph = piece.Structure;
                if (!graph && !piece.IsBroken || only && graph != only) continue;   // whole but no graph: still being split
                if (clears && piece.IsBroken && !piece.IsLatched && !piece.SummitDebris
                    && (center - hit.ClosestPoint(center)).sqrMagnitude <= ClearReach * ClearReach) { PieceFracture.Pulverise(piece, center, pushSpeed, Vector3.zero, false); continue; }
                if (home && graph == home && !piece.IsBroken && (piece.kind == PieceKind.Column || piece.kind == PieceKind.Slab)) continue;
                if (graph && graph != home && graph.topples && !piece.IsBroken && struck.Add(graph)) graph.Struck(center, radius, way);
                if (piece.Wall && !piece.IsBroken)
                {
                    walls.Add(piece.Wall);
                    continue;
                }
                float falloff = 1f - Mathf.Clamp01(Vector3.Distance(center, hit.ClosestPoint(center)) / radius);
                Vector3 push = DestructionSettings.Current.Launch(piece, center, pushSpeed, falloff);
                // A rocket knocks the frame and the rubble out from under it, not farther in: it goes over towards where it was hit
                if (way != Vector3.zero && (piece.IsBroken || piece.kind != PieceKind.Facade)) push -= way * Mathf.Max(0, Vector3.Dot(push, way));
                if (piece.IsBroken && !only && piece.IsChunk && !piece.IsLatched && falloff > BurstShare) again.Add((piece, piece == struckPiece ? 2 : falloff, push));
                else if (piece.IsBroken && !only && falloff > ChunkShare && Chunk(piece)) chunks.Add((piece, piece == struckPiece ? 2 : falloff, push));
                else if (piece.IsBroken) piece.Shove(push);
                else piece.TakeDamage(damage * falloff, push);
            }
            // The nearest great lumps split into chunks, and the nearest chunks go to shards and grains. The rest are only pushed: a blast in a heap must not turn all of it to gravel at once
            again.Sort((a, b) => b.falloff.CompareTo(a.falloff));
            for (int i = 0; i < again.Count; i++)
                if (i < BurstsPerBlast) PieceFracture.Pulverise(again[i].piece, center, pushSpeed, again[i].push, true);
                else again[i].piece.Shove(again[i].push);
            // With very much on the move already only the nearest one splits, and while whole blocks come down it goes straight to shards
            int most = DebrisManager.Instance && DebrisManager.Instance.ActiveStructural > Crowd ? 1 : ChunksPerBlast;
            for (int i = 0; i < chunks.Count; i++)
            {
                var (piece, _, push) = chunks[i];
                if (i >= most) piece.Shove(push);
                else if (DebrisManager.HeavyCollapse) PieceFracture.Pulverise(piece, center, pushSpeed, push, true);
                else PieceFracture.Break(piece, center, radius, pushSpeed, way, i == 0);
            }
            // Finish shoving existing rubble before any attached fragments become loose.
            foreach (var wall in walls) wall.Hit(center, radius, damage, pushSpeed, true);
            StructureGraph.Spared = null;
            if (clears && DebrisManager.Instance) DebrisManager.Instance.ThawAround(new Bounds(center, Vector3.one * (2 * ClearReach)));   // what lay on it
        }

        const float ChunkSize = 2.6f, ChunkShare = .45f;                          // m; how near the middle of the blast, 0 to 1
        const int ChunksPerBlast = 3, BurstsPerBlast = 4;
        const float BurstShare = .6f;
        const int Crowd = 850;                                                    // lumps and chunks with a body, out of 1000

        // A floor, roof, column or whole wall that has come down in one lump
        static bool Chunk(Piece p)
        {
            if (p.IsFragment || p.IsChunk || p.IsLatched || p.SummitDebris || p.GetComponentInParent<CedarRally.Blockage>()) return false;
            var size = Vector3.Scale(p.Box.size, p.transform.lossyScale);
            return Mathf.Max(size.x, Mathf.Max(size.y, size.z)) >= ChunkSize;
        }

        /// <summary>The building whose standing floor or roof is over his head, or null out in the open.</summary>
        static StructureGraph Under(Vector3 feet)
        {
            int count = Physics.RaycastNonAlloc(feet + Vector3.up, Vector3.up, above, RoofLook, CedarRally.Player.World, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            StructureGraph found = null;
            for (int i = 0; i < count; i++)
                if (above[i].distance < nearest && above[i].collider.TryGetComponent(out Piece p) && p.kind == PieceKind.Slab && !p.IsBroken && p.Graph)
                {
                    nearest = above[i].distance;
                    found = p.Graph;
                }
            return found;
        }

        // Walled in most ways round, and not only by things that stand
        static bool Shut(Vector3 feet)
        {
            int blocked = 0;
            bool rubble = false;
            for (int i = 0; i < 8; i++)
            {
                if (!Physics.Raycast(feet + Vector3.up, Quaternion.Euler(0, i * 45, 0) * Vector3.forward, out var hit, ShutReach,
                    CedarRally.Player.World, QueryTriggerInteraction.Ignore)) continue;
                blocked++;
                rubble |= hit.collider.TryGetComponent(out Piece p) && p.IsBroken;
            }
            return rubble && blocked >= ShutSides;
        }

        // Loose rubble gone to dust, so that there is a way through where it lay
        internal static void Crumble(Piece p)
        {
            var bounds = p.Box.bounds;
            bool small = p.IsFragment;
            if (!p.Vaporise()) return;
            if (DustEmitter.Instance) DustEmitter.Instance.Burst(bounds, small ? 1 : 4);
            Destroy(p.gameObject);
        }
    }
}
