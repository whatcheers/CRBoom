using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The campaign's models and vehicles.</summary>
    static class CampaignCars
    {
        /// <summary>A loose copy of a model in Resources/Campaign, or null.</summary>
        public static GameObject Model(string name)
        {
            var prefab = Resources.Load<GameObject>("Campaign/" + name);
            if (!prefab) { Debug.LogWarning("CAMPAIGN no model " + name); return null; }
            var go = Object.Instantiate(prefab);
            go.name = prefab.name;
            return go;
        }

        /// <summary>One named part of a model.</summary>
        public static GameObject Part(string model, string part, Vector3 at, Quaternion turn)
        {
            var whole = Model(model);
            var found = whole ? whole.transform.Find(part) : null;
            GameObject go;
            if (found) { found.SetParent(null, true); go = found.gameObject; }
            else go = new GameObject(part);
            if (whole) Object.Destroy(whole);
            go.transform.SetPositionAndRotation(at, turn);
            return go;
        }

        public static RallyCar Jeep(Vector3 at, float yaw) => Make("jeep", "Old Jeep", at, yaw, .42f, 11, CarAudio.EngineVoice.OldJeep);
        public static RallyCar Bomb(Vector3 at, float yaw) => Make("bomb_jeep", "Bomb Jeep", at, yaw, .6f, 16, CarAudio.EngineVoice.OldJeep);

        /// <summary>The city's own pickup on Mount Trashmore: longer and taller than the Jeep, so its shapes are its own.</summary>
        public static RallyCar Pickup(Vector3 at, float yaw)
        {
            var car = Make("city_pickup", "City Pickup", at, yaw, .42f, 11, CarAudio.EngineVoice.TruckV8);
            var box = car.GetComponent<BoxCollider>();
            box.center = new Vector3(0, .5f, 0);
            box.size = new Vector3(1.8f, .34f, 4.7f);
            car.vehicleBounds = new Vector3(1.96f, 2.1f, 5.1f);                   // its doors and the cameras go by this, m
            return car;
        }

        // Unity reads these files facing back: turn every part round, so that the front wheels lead
        internal static GameObject Forward(GameObject model)
        {
            var front = model.transform.Find("Wheel_FL");
            if (!front || front.localPosition.z > 0) return model;
            var round = Quaternion.Euler(0, 180, 0);
            foreach (Transform t in model.transform) { t.localPosition = round * t.localPosition; t.localRotation = round * t.localRotation; }
            return model;
        }

        static RallyCar Make(string model, string name, Vector3 at, float yaw, float power, float top,
                             CarAudio.EngineVoice voice = CarAudio.EngineVoice.OldJeep)
        {
            var like = Player.Instance.AllCars is { Length: > 0 } all ? all[0] : null;
            var data = like ? like.physics : null;
            var go = RallyCarSpawner.BuildFromModel(data, Forward(Model(model)));
            go.name = name;
            var box = go.GetComponent<BoxCollider>();
            box.center = new Vector3(0, .42f, 0);
            box.size = new Vector3(1.5f, .34f, 3.4f);
            var car = go.GetComponent<RallyCar>();
            car.label = name;
            car.power = power;
            car.topSpeed = top;
            if (like) car.controls = like.controls;
            car.occupied = car.playerControl = false;
            var sound = go.GetComponent<CarAudio>();
            if (!sound) sound = go.AddComponent<CarAudio>();
            if (voice == CarAudio.EngineVoice.OldJeep || !FiringOrderNative.Available)
                sound.OneEngine(GameAudio.Clip("campaign-jeep-idle"));
            else
                sound.ConfigureVoice(voice);
            if (like && like.GetComponent<CarRam>() && !go.GetComponent<CarRam>()) go.AddComponent<CarRam>();
            Put(car, at, yaw);
            Player.Instance.AddCar(car);
            return car;
        }

        public static void Put(RallyCar car, Vector3 at, float yaw)
        {
            var body = car.GetComponent<Rigidbody>();
            Vector3 to = Places.Floor(at) + Vector3.up * (RallyCarSpawner.RideHeight + .3f);
            var turn = Quaternion.Euler(0, yaw, 0);
            car.transform.SetPositionAndRotation(to, turn);
            body.position = to;
            body.rotation = turn;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            car.ResetState();
        }

        /// <summary>A big explosion with no charge to show for it.</summary>
        public static void Explode(Vector3 at, float radius, float damage, Player by)
        {
            var e = new GameObject("Bomb").AddComponent<Explosive>();
            e.transform.position = at;
            e.radius = radius;
            e.damage = damage;
            e.pushSpeed = 24;
            e.hurt = 260;
            e.By = by;
            e.Detonate();
        }
    }

    /// <summary>The ridiculously tall package on the Jeep. It leans away from the turn, and can be saved until it leans too far.</summary>
    public sealed class TallLoad : MonoBehaviour
    {
        const float Height = 3.5f, Hold = 6.06f, Damp = 1.8f, Tips = 20;          // m, how slowly it swings: like a taller one; 1/s^2; 1/s; degrees
        const float Crash = 6, Gone = 1.7f, RollRate = 2.4f;                      // m/s lost in one step; s from tipping to the bang; rad/s

        /// <summary>-1 to 1, right to left. At either end it goes over.</summary>
        public float Lean => angle * Mathf.Rad2Deg / Tips;
        public bool Tipped { get; private set; }
        /// <summary>It is time for it to go off.</summary>
        public bool Lost { get; private set; }

        Rigidbody body;
        RallyCar car;
        Transform package;
        Vector3 was;
        float angle, rate, side, tippedAt, usualPower, usualSpin, since, creakAt;
        static readonly Vector3 Middle = new Vector3(0, 2.95f, 0), Half = new Vector3(.55f, 2, .5f);   // m: the package, but for its foot
        static readonly Collider[] touched = new Collider[16];
        const float Creaks = .4f, CreakEvery = 2.6f;                              // share of the lean it can take; s

        public static TallLoad On(RallyCar car)
        {
            var load = car.gameObject.AddComponent<TallLoad>();
            load.car = car;
            load.body = car.GetComponent<Rigidbody>();
            load.usualPower = car.power;
            load.usualSpin = load.body.angularDamping;
            var mount = car.transform.Find("Model/LoadMount");
            var go = CampaignCars.Model("quaker_package");
            if (go)
            {
                var hull = go.transform.Find("COL_Package");
                if (hull) Destroy(hull.gameObject);
                load.package = go.transform;
                go.transform.SetParent(mount ? mount : car.transform, false);
                go.transform.localPosition = mount ? Vector3.zero : new Vector3(0, .4f, -1);
            }
            load.was = load.body.linearVelocity;
            return load;
        }

        public void Spill() => Lost = true;

        /// <summary>It ran into something here: over it goes, and the Jeep does not get past.</summary>
        public void Knock(Vector3 at)
        {
            if (Tipped || Lost) return;
            float side = Vector3.Dot(at - transform.position, transform.right) >= 0 ? 1 : -1;   // it falls away from there
            angle = side * (Tips + 1) * Mathf.Deg2Rad;
            rate = side;
            Vector3 v = body.linearVelocity;
            body.linearVelocity = was = new Vector3(v.x * -.2f, Mathf.Min(v.y, 0), v.z * -.2f);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.4f, at);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, 6000);
            Debug.Log($"CAMPAIGN the package hit something at {at}");
        }

        // Skywalks, walls, street lights and the arms of traffic signals
        void Touch()
        {
            if (!package || Tipped || Lost) return;
            Vector3 middle = package.TransformPoint(Middle);
            int count = Physics.OverlapBoxNonAlloc(middle, Half, touched, package.rotation, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (touched[i].transform.IsChildOf(car.transform)) continue;
                Vector3 at = touched[i] is MeshCollider ? middle + transform.forward : touched[i].ClosestPoint(middle);
                Debug.Log($"CAMPAIGN package against {touched[i].name}");
                Knock(at);
                return;
            }
            if (CityLifeManager.Instance && CityLifeManager.Instance.Touches(middle, package.rotation, Half, out Vector3 pole)) Knock(pole);
        }

        /// <summary>Where the load stands now.</summary>
        public Vector3 At => package ? package.position : transform.position;

        /// <summary>Takes it off the Jeep and stands it here.</summary>
        public Transform Deliver(Vector3 at)
        {
            var stands = package;
            if (package)
            {
                package.SetParent(null, true);
                package.SetPositionAndRotation(at, Quaternion.Euler(0, car.transform.eulerAngles.y, 0));
                package = null;
            }
            Destroy(this);
            return stands;
        }

        void OnDestroy()
        {
            if (package) Destroy(package.gameObject);
            if (car) car.power = usualPower;
            if (body) body.angularDamping = usualSpin;
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.TallLoad);
#endif
            float dt = Time.fixedDeltaTime;
            Vector3 v = body.linearVelocity, change = v - was;
            was = v;
            since += dt;
            if (since < .5f) return;                                              // it settles first
            Touch();
            if (change.magnitude > Crash) Lost = true;
            if (transform.up.y < .45f || transform.position.y < Places.Lowest) Lost = true;
            Vector3 right = transform.right;
            // What pushes it over: the turn, and the street's own slope
            float push = Vector3.Dot(change / dt, right) + Vector3.Dot(right, Vector3.up) * 9.81f;
            side = Mathf.Lerp(side, Mathf.Clamp(push, -12, 12), 1 - Mathf.Exp(-dt / .12f));
            rate += (side / Height + 9.81f / Height * angle - Hold * angle - Damp * rate) * dt;
            angle += rate * dt;
            if (!Tipped && Mathf.Abs(angle) * Mathf.Rad2Deg > Tips)
            {
                Tipped = true;
                tippedAt = Time.time;
                car.power = 0;
                body.linearVelocity += Vector3.up * 2.2f;
                body.angularDamping = 0;
            }
            if (Tipped)
            {
                angle = Mathf.MoveTowards(angle, Mathf.Sign(angle) * 1.2f, dt * 1.5f);
                Vector3 spin = body.angularVelocity;
                float roll = Vector3.Dot(spin, transform.forward), want = Mathf.Sign(angle) * RollRate;
                body.angularVelocity = spin + transform.forward * (Mathf.MoveTowards(roll, want, dt * 14) - roll);
                if (Time.time > tippedAt + Gone) Lost = true;
            }
            if (Mathf.Abs(Lean) > Creaks && Time.time > creakAt && GameAudio.Instance)
            {
                creakAt = Time.time + CreakEvery;
                GameAudio.Instance.Play(GameAudio.Clip("campaign-package-creak"), transform.position + Vector3.up * 2, Mathf.Lerp(.5f, 1, Mathf.Abs(Lean)), Random.Range(.85f, 1), 14);
            }
            if (package) package.localRotation = Quaternion.Euler(0, 0, angle * Mathf.Rad2Deg);
        }
    }

    /// <summary>A Jeep that is a bomb. F sets it off, and so do a blast beside it or rolling it over.</summary>
    public sealed class BombJeep : MonoBehaviour
    {
        const float Radius = 26, Damage = 2400, RollsAt = 7.5f, RollsAfter = .4f, After = 1.5f;   // m; m/s^2; s; s on its side
        const float Every = 8, Away = 22;                                         // s; m from the stand before the next one comes
        const int Most = 4;
        static readonly List<BombJeep> all = new();
        public static IReadOnlyList<BombJeep> All => all;
        static bool supply;
        static float nextAt;

        RallyCar car;
        Rigidbody body;
        Vector3 was;
        float side, over, downSince = -1;
        bool rolling, gone;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { all.Clear(); supply = false; }

        public static Vector3 Stand => Campaign.Now == Campaign.Mission.Renewal ? Places.AmbulanceBomb
            : Places.Beside(Places.Pickup, Places.PickupYaw, 0) + Quaternion.Euler(0, Places.PickupYaw, 0) * Vector3.back * 8;
        static float StandYaw => Campaign.Now == Campaign.Mission.Renewal ? Places.AmbulanceYaw : Places.PickupYaw;

        public static void Supply(bool on) { supply = on; nextAt = 0; }

        /// <summary>Brings the next one once the last has left. Campaign calls it every frame.</summary>
        internal static void Tick()
        {
            all.RemoveAll(b => !b);
            if (!supply || Time.time < nextAt || all.Count >= Most) return;
            foreach (var b in all)
                if ((b.transform.position - Stand).sqrMagnitude < Away * Away) { nextAt = Time.time + Every; return; }
            foreach (var hit in Physics.OverlapSphere(Places.Floor(Stand) + Vector3.up * 1.4f, 1.1f, Player.World, QueryTriggerInteraction.Ignore))
                if (hit.GetComponentInParent<RallyCar>()) return;
            Spawn(Stand, StandYaw);
            nextAt = Time.time + Every;
        }

        public static BombJeep Spawn(Vector3 at, float yaw)
        {
            var car = CampaignCars.Bomb(at, yaw);
            var b = car.gameObject.AddComponent<BombJeep>();
            b.car = car;
            b.body = car.GetComponent<Rigidbody>();
            all.Add(b);
            return b;
        }

        internal static void Near(Vector3 at, float radius)
        {
            foreach (var b in all.ToArray())
                if (b && !b.gone && (b.transform.position - at).sqrMagnitude < radius * radius) b.StartCoroutine(b.Go(.15f));
        }

        IEnumerator Go(float wait)
        {
            if (gone) yield break;
            gone = true;
            yield return new WaitForSeconds(wait);
            Bang();
        }

        void Bang()
        {
            gone = true;
            var you = Player.Instance;
            Vector3 at = transform.position + Vector3.up;
            if (you && you.Car == car) you.Eject(body.linearVelocity * .5f + Vector3.up * 20 - transform.forward * 9);
            all.Remove(this);
            if (you) you.RemoveCar(car);
            gameObject.SetActive(false);
            DebrisManager.Ease(45f);
            CampaignCars.Explode(at, Radius, Damage, you);
            Campaign.LostVehicle();
            Destroy(gameObject);
        }

        void Update()
        {
            var you = Player.Instance;
            if (!gone && you && !GameMenu.Open && !GameHUD.BlocksGameplay && Input.GetKeyDown(KeyCode.F)
                && (you.Car == car || last == this && you.Car == null && !armed)) Bang();
            if (you && you.Car == car) last = this;
        }
        // F sets off the charges he has placed first, and the Jeep on the next press
        void LateUpdate() => armed = Player.Instance && Player.Instance.Charges.Count > 0;
        bool armed;
        static BombJeep last;                                                     // the one he got out of most recently

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.BombJeep);
#endif
            float dt = Time.fixedDeltaTime;
            Vector3 v = body.linearVelocity;
            side = Mathf.Lerp(side, Mathf.Clamp(Vector3.Dot((v - was) / dt, transform.right), -20, 20), 1 - Mathf.Exp(-dt / .12f));
            was = v;
            over = Mathf.Abs(side) > RollsAt && v.magnitude > 7 ? over + dt : 0;
            if (!rolling && over > RollsAfter) { rolling = true; body.linearVelocity += Vector3.up * 2; }
            if (rolling && transform.up.y > .1f)
            {
                float roll = Vector3.Dot(body.angularVelocity, transform.forward);
                body.angularVelocity += transform.forward * (Mathf.MoveTowards(roll, Mathf.Sign(side) * 2.4f, dt * 14) - roll);
            }
            bool down = transform.up.y < .3f;
            if (!down) downSince = -1;
            else if (downSince < 0) downSince = Time.time;
            else if (Time.time > downSince + After && !gone) Bang();
        }
    }

    /// <summary>A crate of three rockets.</summary>
    public sealed class AmmoCrate : MonoBehaviour
    {
        const float Reach = 2, Back = 120;
        static readonly List<AmmoCrate> all = new();
        float due;

        public static AmmoCrate Nearest(Vector3 from, float within)
        {
            AmmoCrate best = null;
            foreach (var c in all)
            {
                if (!c || Time.time < c.due) continue;
                float d = (c.transform.position - from).magnitude;
                if (d < within) { best = c; within = d; }
            }
            return best;
        }

        public static void PlaceAll()
        {
            all.Clear();
            foreach (var spot in Places.Crates)
            {
                Vector3 at = spot;
                if (!PlayableArea.Active || !PlayableArea.Active.TryLandingNear(spot, Quaternion.identity, null, out at)) continue;
                var go = CampaignCars.Model("ammo_crate");
                if (!go)
                {
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(go.GetComponent<Collider>());
                    go.transform.localScale = new Vector3(1.2f, .5f, .6f);
                    go.GetComponent<MeshRenderer>().material.color = new Color(.25f, .3f, .16f);
                    at.y += .25f;
                }
                go.name = "Rocket crate";
                go.transform.SetPositionAndRotation(at, Quaternion.Euler(0, at.x * 37 % 360, 0));
                all.Add(go.AddComponent<AmmoCrate>());
            }
            Debug.Log($"CAMPAIGN {all.Count} rocket crates");
        }

        void Update()
        {
            bool there = Time.time >= due;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = there;
            var you = Player.Instance;
            if (!there || !Campaign.Active || Campaign.Endless || !Campaign.HasLauncher || !you || you.Dead || you.Now != Player.State.OnFoot) return;
            if ((you.Position - transform.position).sqrMagnitude > Reach * Reach) return;
            due = Time.time + Back;
            Campaign.AddRockets(3);
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), transform.position, .5f, 1.2f, 10);
        }
    }
}
