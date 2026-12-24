using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    public sealed class SummitBlast : MonoBehaviour
    {
        const float WaveDuration = 5, Radius = 1000, PhysicsRadius = 120;
        const float Damage = 950, Push = 31, Duration = 24;
        const int Cap = 64, Stem = 32;
        readonly ParticleSystem.Particle[] particles = new ParticleSystem.Particle[Cap + Stem];
        readonly Vector3[] seeds = new Vector3[Cap + Stem];
        ParticleSystem cloud;
        float age;
        float WaveRadius => Mathf.Min(Radius, age * Radius / WaveDuration);

        public static void Detonate(Vector3 point)
        {
            CedarRally.NetworkWeapons.Blast(point, Radius, true);
            CedarRally.Campaign.Shell(point);
            Debug.Log($"Summit detonation {point}");
            var go = new GameObject("Summit shell impact");
            go.transform.position = point;
            go.AddComponent<SummitBlast>().Begin(point);
        }

        void Begin(Vector3 point)
        {
            // GameAudio schedules the clip at the speed of sound and filters it for distance.
            if (GameAudio.Instance)
                GameAudio.Instance.Play(GameAudio.Clip("explosion"), point, 1, .62f, 2100);
            SummitDust.StartBlast(point);
            SummitAftermath.Begin(point);
            StartCoroutine(Thunder(point));
            CedarRally.CamBotFight.Blast(point, 40, 4500);                        // the shell itself, not the wave
            if (!CedarRally.SessionManager.IsReplica) StartCoroutine(Wave(point));
            if (!DustEmitter.Instance) return;
            cloud = gameObject.AddComponent<ParticleSystem>();
            cloud.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var emission = cloud.emission;
            emission.enabled = false;
            var renderer = GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = DustEmitter.Instance.material;
            renderer.maxParticleSize = 1;
            renderer.sortMode = ParticleSystemSortMode.Distance;
            for (int i = 0; i < particles.Length; i++)
            {
                seeds[i] = Random.insideUnitSphere;
                particles[i].startLifetime = particles[i].remainingLifetime = Duration + 1;
                particles[i].rotation = Random.value * 360;
            }
            gameObject.AddComponent<SummitFront>().Init(renderer.sharedMaterial);
            DrawCloud();
            cloud.Play();
        }

        IEnumerator Thunder(Vector3 point)
        {
            var shake = CameraShake.Instance;
            if (!shake) yield break;
            yield return new WaitForSecondsRealtime(Vector3.Distance(point, shake.transform.position) / 343f);
            if (shake) shake.Shake(1, shake.transform.position);
        }

        IEnumerator Wave(Vector3 point)
        {
            // Snapshot shells and already exposed structures separately.
            var distant = new List<(float distance, BreakableBuilding building)>();
            var buildings = new HashSet<BreakableBuilding>();
            var cars = new HashSet<Rigidbody>();
            var bridges = new HashSet<Skywalk>();
            var pieces = new List<Piece>();
            var exposed = new Dictionary<StructureGraph, Bounds>();
            foreach (var hit in Physics.OverlapSphere(point, Radius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.TryGetComponent(out BreakableBuilding building))
                {
                    if (building.Collapsed || !buildings.Add(building)) continue;
                    float distance = Vector3.Distance(point, hit.bounds.ClosestPoint(point));
                    distant.Add((distance, building));
                }
                else if (hit.TryGetComponent(out Skywalk bridge)) bridges.Add(bridge);
                else if (hit is not MeshCollider && hit.TryGetComponent(out Piece piece))
                {
                    if (!piece.IsBroken && !piece.Structure) continue;
                    pieces.Add(piece);
                    if (piece.IsBroken) continue;
                    var graph = piece.Structure;
                    if (exposed.TryGetValue(graph, out var extent)) extent.Encapsulate(hit.bounds);
                    else extent = hit.bounds;
                    exposed[graph] = extent;
                }
                else if (hit.attachedRigidbody && hit.attachedRigidbody.TryGetComponent<CedarRally.RallyCar>(out _))
                    cars.Add(hit.attachedRigidbody);
            }
            StartCoroutine(Sweep(point, pieces));
            foreach (var bounds in exposed.Values)
                StartCoroutine(DamageExposed(point, bounds));
            foreach (var bridge in bridges)
                StartCoroutine(DropBridge(bridge, point));
            // Spend the fracture budget on the nearest shell first.
            distant.Sort((a, b) => a.distance.CompareTo(b.distance));
            StartCoroutine(SweepDistrict(point, distant));
            foreach (var player in CedarRally.PlayerRegistry.ConnectedPlayers)
                if (player && CedarRally.SessionManager.AllowKnockback) player.Blast(point, PhysicsRadius, Push);
            if (RiverPhysics.Instance) RiverPhysics.Instance.OnExplosion(point, PhysicsRadius);
            foreach (var body in cars)
            {
                Vector3 away = body.worldCenterOfMass - point;
                float force = Mathf.Clamp01(1 - away.magnitude / PhysicsRadius);
                if (force <= 0) continue;
                away.y = 0;
                body.AddForce((away.normalized + Vector3.up * .86f) * (48 * force), ForceMode.VelocityChange);
                body.AddTorque(Random.onUnitSphere * (6 * force), ForceMode.VelocityChange);
            }
            yield return null;
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(point, PhysicsRadius / 1.45f, Push, true);
        }

        IEnumerator SweepDistrict(Vector3 point, List<(float distance, BreakableBuilding building)> targets)
        {
            int collapsed = 0;
            double until = Time.realtimeSinceStartupAsDouble + .0015;
            foreach (var target in targets)
            {

                while (WaveRadius < target.distance || Time.realtimeSinceStartupAsDouble >= until)
                {
                    yield return null;
                    until = Time.realtimeSinceStartupAsDouble + .0015;
                }
                var building = target.building;
                if (!building || building.Collapsed) continue;
                // Other weapons may have cut this building while the front travelled.
                var bounds = building.GetComponent<MeshRenderer>().bounds;
                float severity = 1 - target.distance / Radius;
                if (building.Started)
                    StartCoroutine(SweepBuilding(point, building));
                else if (DistantCollapse.Hit(building, point, severity))
                    collapsed++;
                else continue;
                SummitAftermath.Damage(bounds, building.streetY, severity, building.GetComponent<SummitFracture>());
            }
            Debug.Log($"Summit wave collapsed {collapsed} distant buildings");
        }

        IEnumerator DamageExposed(Vector3 point, Bounds bounds)
        {
            float distance = Vector3.Distance(point, bounds.ClosestPoint(point));
            while (WaveRadius < distance) yield return null;
            SummitAftermath.Damage(bounds, bounds.min.y, 1 - distance / Radius);
        }

        IEnumerator DropBridge(Skywalk bridge, Vector3 point)
        {
            float distance = Vector3.Distance(point, bridge.GetComponent<Collider>().bounds.ClosestPoint(point));
            while (WaveRadius < distance) yield return null;
            if (!bridge) yield break;
            if (distance <= PhysicsRadius) bridge.Fall(Vector3.zero);
            else bridge.FallDistant();
        }

        IEnumerator SweepBuilding(Vector3 point, BreakableBuilding building)
        {
            building.Prepare();
            while (building && !building.Collapsed && !building.Ready) yield return null;
            if (building && !building.Collapsed && building.Graph)
                yield return Sweep(point, building.Graph.pieces);
        }

        IEnumerator Sweep(Vector3 point, IEnumerable<Piece> pieces)
        {
            // Freeze distances before debris starts moving. A fragmented wall gets
            // one hit at its nearest attached fragment, regardless of overlap order.
            var targets = new List<(float distance, Piece piece, BreakableWall wall)>();
            var walls = new Dictionary<BreakableWall, float>();
            foreach (var piece in pieces)
            {
                if (!piece || !piece.Box || !piece.Box.enabled) continue;
                float distance = Vector3.Distance(point, piece.Box.ClosestPoint(point));
                if (distance >= Radius || (piece.IsBroken && distance >= PhysicsRadius)) continue;
                if (piece.Wall && !piece.IsBroken && (piece.Wall.Shattered || distance < 8))
                {
                    if (!walls.TryGetValue(piece.Wall, out float near) || distance < near)
                        walls[piece.Wall] = distance;
                }
                else targets.Add((distance, piece, null));
            }
            foreach (var wall in walls) targets.Add((wall.Value, null, wall.Key));
            targets.Sort((a, b) => a.distance.CompareTo(b.distance));
            int remaining = 8;
            foreach (var target in targets)
            {
                while (WaveRadius < target.distance || remaining <= 0)
                {
                    yield return null;
                    remaining = 8;
                }
                remaining--;
                if (target.wall)
                {
                    // Only shatter the immediate strike area. Other panels fly whole.
                    // Limit the launch of debris while preserving damage on exposed outer walls.
                    float reach = Mathf.Max(PhysicsRadius, target.distance * 1.6f);
                    target.wall.Hit(point, reach, Damage, Push, true);
                    continue;
                }
                var piece = target.piece;
                if (!piece || !piece.Box) continue;
                float f = Mathf.Max(piece.IsBroken ? 0 : .375f, 1 - target.distance / PhysicsRadius);
                Vector3 impulse = DestructionSettings.Current.Launch(piece, point, Push, f);
                if (piece.IsBroken) piece.Shove(impulse);
                else piece.TakeDamage(Damage * f, impulse);
            }
        }

        void Update()
        {
            age += Time.deltaTime;
            if (age >= Duration) Destroy(gameObject);
            else if (cloud) DrawCloud();
        }

        void OnGUI()
        {
            if (age >= 1.6f || Event.current.type != EventType.Repaint) return;
            var saved = GUI.color;
            float heat = Mathf.Exp(-3.8f * Mathf.Max(0, age - .13f));
            GUI.color = new Color(1, .72f + .28f * heat, .38f + .6f * heat, heat);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = saved;
        }

        void DrawCloud()
        {
            float bloom = 1 - Mathf.Exp(-age * 3);
            float rise = 1 - Mathf.Exp(-age * .31f);
            float height = 85 * bloom + 560 * rise + age * 4;
            int activeCount = particles.Length;
            float fade = Mathf.Clamp01((Duration - age) / 10);
            for (int i = 0; i < activeCount; i++)
            {
                Vector3 seed = seeds[i];
                float angle = i * 2.39996f;
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                ref var p = ref particles[i];
                float level = i < Cap ? 1 : (i - Cap) / (float)Stem;
                Vector3 drift = Vector3.right * (age * 2 * level);
                if (i < Cap)
                {
                    // A rolling rim spreads outward while the hot center rises.
                    float roll = age * .65f + seed.y * 4;
                    p.position = drift + Vector3.up * (height + 14 * Mathf.Sin(roll) * rise)
                        + radial * ((62 + 21 * Mathf.Cos(roll)) * rise) + seed * (29 * bloom);
                    p.startSize = 15 + (63 + seed.z * 30) * bloom + age;
                }
                else
                {
                    p.position = drift + Vector3.up * (height * level) + seed * (13 + 31 * Mathf.Exp(-level * 10)) * bloom;
                    p.startSize = 9 + (48 + seed.z * 12) * bloom;
                }
                // Keep the rising crown broad while opening sightlines at street level.
                float spread = Mathf.Lerp(1.05f, 3.6f, level);
                p.position = new Vector3(p.position.x * spread, p.position.y, p.position.z * spread);
                p.startSize *= Mathf.Lerp(1.25f, 3.1f, level);
                Color smoke = Color.Lerp(new Color(.12f, .10f, .09f), new Color(.57f, .51f, .45f), .42f + seed.y * .46f);
                Color flame = Color.Lerp(new Color(1, .28f, .035f), new Color(1, .95f, .65f), Mathf.Clamp01(1.65f - age + seed.z * 1.5f));
                Color tint = Color.Lerp(flame, smoke, Mathf.SmoothStep(0, 1, (age - level + seed.x) / 4.5f));
                tint.a = fade * .88f * Mathf.Clamp01(1 - (1 - level) * age / 10);
                p.startColor = tint;
            }
            cloud.SetParticles(particles, activeCount);
        }
    }
}



