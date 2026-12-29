using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Penford is a starch factory, and starch dust explodes: the one that stood here before it went up in May 1919.
    /// Charges on enough of its tanks, set off together, light the dust, and the whole plant goes. Played alone only.</summary>
    public sealed class PlantBlast : MonoBehaviour
    {
        public const int Needed = 6;                                              // tanks that must be rigged at once
        const float Lit = .7f, Front = 65;                                        // s from the last charge to the dust; m/s through the plant
        const float Beyond = 25, Hurt = 140, Push = 24;                           // m past the walls that it still kills; health; m/s
        const float Strength = 950, Flash = .9f;                                  // damage to pieces; s
        const double Milliseconds = 4;                                            // of breaking a frame, all buildings together
        const int FallsAFrame = 80, Puffs = 3000, Early = 3;                      // Early: rigged tanks from which the plant is split into pieces, so that it is ready

        /// <summary>The round vessels, by their numbers on the map.</summary>
        static readonly string[] Tanks =
        {
            "1019614100", "1019614101", "1019614102", "1019614103", "1019614104", "1019614105", "1019614106",   // the silos in the yard
            "1019614096", "1019614097", "1019614098", "1019604066", "1019604080", "1019604065", "1019604089",
        };

        const float Small = 27, DustSmall = .7f, DustNear = .4f, DustFar = .6f;   // m along a side; the share of its pieces that is blown to dust
        const float NearBy = 100, FarOff = 250;                                   // m from the camera
        const int InTheAir = 700;                                                 // with this many moving at once the rest is laid down as rubble straight away, behind the fire
        const float Spill = 6, Heap = 9, Clear = 14, Sunk = .25f;                 // m past the walls; how high it is heaped; from the player; into what is under it

        static PlantBlast going;
        public static bool Going => going;

        Player by;
        ParticleSystem fire;
        RallyCar[] cars;                                                          // looked up once: it takes longer than the rest of a burst together
        float flashed = -10;
        int brokenFrame;
        readonly System.Diagnostics.Stopwatch breaking = new();

        static Bounds Box(BreakableBuilding b) => b.GetComponent<MeshRenderer>().bounds;
        // Asked for every frame of the mission, so looked up once for each time the city is loaded
        static List<BreakableBuilding> plant = new(), tanks = new();
        static List<BreakableBuilding> Plant()
        {
            if (plant.Count > 0 && plant.TrueForAll(b => b)) return plant;
            plant = FindObjectsByType<BreakableBuilding>().Where(b => Places.InPenford(Box(b).center)).ToList();
            tanks = plant.Where(b => Tanks.Any(b.name.Contains)).ToList();
            return plant;
        }
        internal static List<BreakableBuilding> AllTanks() { Plant(); return tanks.ToList(); }

        static bool On(Vector3 charge, Bounds tank)
        {
            Vector3 off = charge - tank.center;
            return new Vector2(off.x, off.z).magnitude < Mathf.Max(tank.extents.x, tank.extents.z) + .9f && charge.y > tank.min.y && charge.y < tank.max.y + 1.5f;
        }

        /// <summary>The standing tanks that carry one of these charges.</summary>
        internal static List<BreakableBuilding> Rigged(IReadOnlyCollection<Explosive> charges)
        {
            if (!charges.Any(c => c && Places.InPenford(c.transform.position))) return new();
            return AllTanks().Where(t => !Rubble.Fallen(t) && charges.Any(c => c && On(c.transform.position, Box(t)))).ToList();
        }

        /// <summary>One more charge was placed.</summary>
        internal static void Ready(IReadOnlyCollection<Explosive> charges)
        {
            if (going || SessionManager.Online || charges.Count < Early || Rigged(charges).Count < Early) return;
            foreach (var b in Plant()) b.Prepare();
        }

        /// <summary>These charges are about to go off, one after another over this long.</summary>
        internal static void Watch(IReadOnlyCollection<Explosive> charges, float over)
        {
            if (going || SessionManager.Online) return;
            var rigged = Rigged(charges);
            if (rigged.Count < Needed) return;
            Ready(charges);
            Vector3 middle = Vector3.zero;
            foreach (var t in rigged) middle += Box(t).center / rigged.Count;
            going = new GameObject("Plant blast").AddComponent<PlantBlast>();
            going.by = charges.First(c => c).By;
            Debug.Log($"PLANT BLAST {rigged.Count} tanks rigged, middle {middle}");
            going.StartCoroutine(going.Go(middle, over + Lit));
        }

        IEnumerator Go(Vector3 from, float wait)
        {
            MakeFire();
            cars = FindObjectsByType<RallyCar>();
            yield return new WaitForSeconds(wait);
            SummitAftermath.Begin(from, false);
            flashed = Time.time;
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("explosion"), from, 1, .62f, 900);
            if (CameraShake.Instance) CameraShake.Instance.Shake(1, CameraShake.Instance.transform.position);
            Column(from);
            Strike(from, 60);

            var row = Plant().Where(b => !Rubble.Fallen(b)).Select(b => (b, far: Mathf.Sqrt(Box(b).SqrDistance(from)))).OrderBy(x => x.far).ToList();
            float start = Time.time;
            foreach (var (b, far) in row)
            {
                do yield return null; while (Time.time - start < far / Front);    // one building a frame at most
                if (b && !Rubble.Fallen(b)) Burst(b);
            }
            yield return new WaitForSeconds(6);
            // Whatever was still being split when the front went through
            foreach (var (b, _) in row) if (b && !Rubble.Fallen(b)) StartCoroutine(Shatter(b, Box(b).center));
            yield return new WaitForSeconds(24);
            Destroy(gameObject);
        }

        // It blows out from the inside
        void Burst(BreakableBuilding b)
        {
            var box = Box(b);
            var heart = new Vector3(box.center.x, Mathf.Lerp(b.streetY, box.max.y, .35f), box.center.z);
            Ball(box, Mathf.Clamp((int)(box.size.x * box.size.z / 32), 16, 110));
            if (DustEmitter.Instance) DustEmitter.Instance.Burst(box, 25);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.9f, heart);
            if (GameAudio.Instance) GameAudio.Instance.Explosion(heart, Mathf.Max(box.extents.x, box.extents.z) + Beyond);
            Strike(heart, Mathf.Max(box.extents.x, box.extents.z) + Beyond);
            StartCoroutine(Shatter(b, heart));
            SummitAftermath.Damage(box, b.streetY, 1);
        }

        // People, cars and what stands in the yard
        void Strike(Vector3 at, float reach)
        {
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p.IsLocal && Campaign.Immune || (Match.Middle(p) - at).sqrMagnitude > reach * reach) continue;
                if (Match.Splash(p, by, at, reach, Hurt, true, false)) p.Blast(at, reach, Push, by);
                else p.Shove(at, reach, Push);
            }
            foreach (var car in cars)
            {
                if (!car || !car.TryGetComponent(out Rigidbody body)) continue;
                Vector3 away = body.worldCenterOfMass - at;
                float force = 1 - away.magnitude / reach;
                if (force <= 0) continue;
                away.y = 0;
                body.AddForce((away.normalized + Vector3.up * .7f) * (Push * force), ForceMode.VelocityChange);
                body.AddTorque(Random.onUnitSphere * (3 * force), ForceMode.VelocityChange);
            }
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(at, reach * .7f, Push);
        }

        // A building that is already in pieces, or about to be
        IEnumerator Shatter(BreakableBuilding b, Vector3 heart)
        {
            b.Prepare();
            while (b && !b.Collapsed && !b.Ready) yield return null;
            if (!b || b.Collapsed || !b.Graph) yield break;
            var walls = new HashSet<BreakableWall>();
            foreach (var p in b.Graph.pieces) DebrisManager.Shade(p, true);       // drawn once less for every cascade
            var eye = Camera.main;
            var box = Box(b);
            float dust = Mathf.Max(box.size.x, box.size.z) < Small || !eye ? DustSmall
                : Mathf.Lerp(DustNear, DustFar, Mathf.InverseLerp(NearBy, FarOff, Mathf.Sqrt(box.SqrDistance(eye.transform.position))));
            foreach (var p in b.Graph.pieces.Where(p => p && !p.IsBroken).OrderBy(p => (p.transform.position - heart).sqrMagnitude).ToList())
            {
                while (true)
                {
                    if (Time.frameCount != brokenFrame) { brokenFrame = Time.frameCount; breaking.Reset(); }
                    if (breaking.Elapsed.TotalMilliseconds < Milliseconds) break;
                    yield return null;
                }
                if (!p || p.IsBroken || !p.Box) continue;
                breaking.Start();
                if (p.Wall && p.Wall.Shattered) { if (walls.Add(p.Wall)) p.Wall.Hit(heart, 60, Strength, Push, true); }
                else if (Random.value < dust || Crowded && !Lay(p, box, b.streetY)) Explosive.Crumble(p);
                else if (p.IsBroken) { }                                          // laid
                else p.TakeDamage(Strength, DestructionSettings.Current.Launch(p, heart, Push, .7f));
                breaking.Stop();
            }
        }

        static int fallFrame, fell;

        /// <summary>Whole buildings let go at once here: so many pieces a frame, the others in the next ones. Always yes when the plant is not going up.</summary>
        internal static bool MayFall()
        {
            if (!going) return true;
            if (fallFrame != Time.frameCount) { fallFrame = Time.frameCount; fell = 0; }
            return fell++ < FallsAFrame;
        }

        static bool Crowded => DebrisManager.Instance && DebrisManager.Instance.Moving > InTheAir;

        /// <summary>A piece that has lost its support while the plant goes up. False: let it fall.</summary>
        internal static bool Lay(Piece p)
        {
            var b = going && Crowded && p.Graph ? p.Graph.Building : null;
            return b && Places.InPenford(Box(b).center) && Lay(p, Box(b), b.streetY);
        }

        static readonly RaycastHit[] under = new RaycastHit[64];

        // The highest thing there that will still be there in a minute, or MinValue
        static float Ground(Vector3 at)
        {
            float ground = float.MinValue;
            int count = Physics.RaycastNonAlloc(new Vector3(at.x, at.y + 60, at.z), Vector3.down, under, 160, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (under[i].rigidbody && !under[i].rigidbody.isKinematic && !under[i].collider.TryGetComponent(out Piece _)) return float.MinValue;   // a car
                if (under[i].collider.TryGetComponent(out Piece other) && !other.Resting || under[i].normal.y < .45f) continue;
                ground = Mathf.Max(ground, under[i].point.y);
            }
            return ground;
        }

        // Flat or leaning on the lowest of three places round the building, so that the heap spreads
        static bool Lay(Piece p, Bounds box, float street)
        {
            Vector3 best = default;
            float ground = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                Vector3 at = box.center + Vector3.Scale(box.extents + new Vector3(Spill, 0, Spill), new Vector3(Random.Range(-1f, 1f), 0, Random.Range(-1f, 1f)));
                at = Vector3.Lerp(p.transform.position, at, Random.Range(.3f, .8f));
                at.y = street;
                if (Player.Instance && (Player.Instance.Position - at).sqrMagnitude < Clear * Clear) continue;
                float y = Ground(at);
                if (y == float.MinValue || y >= ground) continue;
                ground = y;
                best = at;
            }
            if (ground > street + Mathf.Clamp(box.size.y * .45f, 1.5f, Heap)) return false;
            var size = p.Box.size;
            Vector3 thin = size.x < size.y && size.x < size.z ? Vector3.right : size.y < size.z ? Vector3.up : Vector3.forward;
            var turn = Quaternion.Euler(Random.Range(-28f, 28f), Random.value * 360, Random.Range(-28f, 28f)) * Quaternion.FromToRotation(thin, Vector3.up);
            Vector3 up = Quaternion.Inverse(turn) * Vector3.up;
            float height = Vector3.Dot(size * .5f, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
            p.Lay(new Vector3(best.x, ground + height - Sunk, best.z) - turn * p.Box.center, turn);
            return true;
        }

        // ---------------------------------------------------------------- Fire
        void MakeFire()
        {
            if (!DustEmitter.Instance) return;
            fire = gameObject.AddComponent<ParticleSystem>();
            fire.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = fire.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Puffs;
            main.gravityModifier = -.05f;                                         // hot: it goes on rising
            var emission = fire.emission; emission.enabled = false;
            var shape = fire.shape; shape.enabled = false;
            var size = fire.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, .25f, 0, 6), new Keyframe(.2f, .75f), new Keyframe(1, 1.5f)));
            var drag = fire.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 9;
            drag.dampen = .05f;
            var turn = fire.rotationOverLifetime;
            turn.enabled = true;
            turn.z = new ParticleSystem.MinMaxCurve(-.4f, .4f);
            var color = fire.colorOverLifetime;
            color.enabled = true;
            var burn = new Gradient();
            burn.SetKeys(
                new[] { new GradientColorKey(new Color(1, .95f, .7f), 0), new GradientColorKey(new Color(1, .6f, .16f), .09f), new GradientColorKey(new Color(.85f, .27f, .05f), .2f),
                        new GradientColorKey(new Color(.2f, .16f, .14f), .38f), new GradientColorKey(new Color(.48f, .44f, .4f), 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.95f, .3f), new GradientAlphaKey(.55f, .65f), new GradientAlphaKey(0, 1) });
            color.color = burn;
            var r = GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = DustEmitter.Instance.material;
            r.maxParticleSize = 1;
            r.sortMode = ParticleSystemSortMode.Distance;
            fire.Play();
        }

        void Ball(Bounds box, int count)
        {
            if (!fire) return;
            float big = Mathf.Clamp(box.size.magnitude * .42f, 13, 42);
            for (int i = 0; i < count; i++)
            {
                Vector3 way = Random.onUnitSphere;
                way.y = Mathf.Abs(way.y);
                fire.Emit(new ParticleSystem.EmitParams
                {
                    position = box.center + Vector3.Scale(box.extents, Random.insideUnitSphere) * .8f,
                    velocity = way * Random.Range(8f, 14 + big) + Vector3.up * Random.Range(4f, 10 + big),
                    startSize = big * Random.Range(.6f, 1.25f),
                    startLifetime = Random.Range(7f, 15f),
                    rotation = Random.value * 360,
                    startColor = Color.white * Random.Range(.85f, 1f) + new Color(0, 0, 0, 1),
                }, 1);
            }
        }

        // The middle of it: a stem and a rolling head some 200 m up
        void Column(Vector3 at)
        {
            Ball(new Bounds(at, new Vector3(70, 40, 70)), 130);
            if (!fire) return;
            for (int i = 0; i < 260; i++)
            {
                float up = Mathf.Sqrt(Random.value);
                Vector2 side = Random.insideUnitCircle * (up > .7f ? 34 : 9);
                fire.Emit(new ParticleSystem.EmitParams
                {
                    position = at + Random.insideUnitSphere * 14,
                    velocity = new Vector3(side.x, up * 95, side.y),
                    startSize = Mathf.Lerp(24, 58, up) * Random.Range(.8f, 1.2f),
                    startLifetime = Random.Range(12f, 20f),
                    rotation = Random.value * 360,
                    startColor = Color.white,
                }, 1);
            }
        }

        void OnGUI()
        {
            float age = Time.time - flashed;
            if (age >= Flash || Event.current.type != EventType.Repaint) return;
            var saved = GUI.color;
            GUI.color = new Color(1, .88f, .62f, .85f * (1 - age / Flash) * (1 - age / Flash));
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = saved;
        }
    }
}
