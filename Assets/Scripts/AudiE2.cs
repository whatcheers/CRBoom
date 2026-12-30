using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;
using UnityEngine.Rendering;

namespace CedarRally
{
    public sealed class AudiE2 : MonoBehaviour
    {
        public static IEnumerator FreePlay(Player player)
        {
            yield return null;
            var delay = new WaitForSecondsRealtime(1);
            RallyCar audi = null;
            while (player)
            {
                if (SessionManager.Online || Campaign.Active || Match.Active)
                {
                    if (audi && player.Car != audi)
                    {
                        player.RemoveCar(audi);
                        Destroy(audi.gameObject);
                        audi = null;
                    }
                }
                else if (!audi && TryParking(player, out var spot, out var anchor))
                {
                    audi = Spawn(spot, Quaternion.Euler(0, anchor.transform.eulerAngles.y, 0), anchor.controls);
                    if (!audi) yield break;
                    player.AddCar(audi);
                }
                yield return delay;
            }
        }

        static bool TryParking(Player player, out Vector3 spot, out RallyCar anchor)
        {
            spot = default;
            anchor = null;
            float best = float.PositiveInfinity;
            foreach (var c in player.AllCars)
            {
                if (!c || c.parkedCarIndex >= 0) continue;
                float distance = (c.transform.position - player.transform.position).sqrMagnitude;
                if (distance < best) { best = distance; anchor = c; }
            }
            if (!anchor) return false;
            var t = anchor.transform;
            var turn = Quaternion.Euler(0, t.eulerAngles.y, 0);
            for (int i = 0; i <= 4; ++i)
            foreach (int sign in new[]{1,-1})
            foreach (int x in new[]{0,1,-1,2,-2})
            {
                if (i == 0 && (x == 0 || sign < 0)) continue;
                var at = t.position + turn * new Vector3(x*3.4f, 1.7f, i*sign*5.6f);
                if (!Physics.Raycast(at, Vector3.down, out var hit, 3, Player.World, QueryTriggerInteraction.Ignore)
                    || hit.rigidbody || hit.normal.y < .93f || hit.collider.GetComponentInParent<ParkedCarManager>()) continue;
                var floor = hit.point;
                if (Mathf.Abs(floor.y - (t.position.y - .32f)) > .6f) continue;
                if (Physics.CheckBox(floor + Vector3.up*.95f, new Vector3(1.28f,.75f,2.4f),
                                     turn, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!Player.Ground(floor + turn * new Vector3(0,.4f,1.5f), .8f, out _) ||
                    !Player.Ground(floor + turn * new Vector3(0,.4f,-1.5f), .8f, out _)) continue;
                spot = floor + Vector3.up*.48f;
                return true;
            }
            return false;
        }

        public static RallyCar Spawn(Vector3 at, Quaternion rotation, RbrControlsConfig controls)
        {
            var asset = Resources.Load<GameObject>("Audi/E2");
            if (!asset) { Debug.LogError("Missing Audi/E2"); return null; }
            var model = CampaignCars.Forward(Instantiate(asset));
            var go = RallyCarSpawner.BuildFromModel(AudiPhysics.Create(), model);
            go.transform.SetPositionAndRotation(at, rotation);
            var rb = go.GetComponent<Rigidbody>();
            rb.position = at;
            rb.rotation = rotation;
            Physics.SyncTransforms();
            Debug.Log($"Audi E2 parked at {at}, heading {rotation.eulerAngles.y:0}");
            var rally = go.GetComponent<RallyCar>();
            rally.controls = controls;
            rally.playerControl = rally.occupied = false;
            rally.label = go.name = "Audi Sport quattro S1 E2";
            rally.vehicleBounds = new Vector3(1.86f,1.344f,4.24f);
            var body = go.GetComponent<BoxCollider>();
            body.center = new Vector3(0,.14f,.103f);
            body.size = new Vector3(1.83f,.51f,4.22f);
            go.AddComponent<CarAudio>().ConfigureVoice(CarAudio.EngineVoice.AudiInlineFive);
            go.AddComponent<AudiE2>().Bind(rally,model.transform);
            return rally;
        }

        public Vector3 Mount(RbrControlsConfig.CameraView view, bool passenger) =>
            model.localPosition + (view == RbrControlsConfig.CameraView.Bumper ? new Vector3(0,.46f,2.35f) :
                view == RbrControlsConfig.CameraView.Bonnet ? new Vector3(0,1.02f,.93f) :
                new Vector3(passenger ? .365f : -.365f,1.105f,-.24f));

        RallyCar car;
        Transform model, steering, lever;
        readonly Transform[] needles = new Transform[4], flaps = new Transform[4];
        readonly float[] readings = new float[4];
        readonly Dictionary<Material,Material> glass = new();
        readonly List<Panel> panels = new();
        float coolant = 25, leak, engine, tyre, pull, front, back, brakeHeat;
        bool telemetry;
        AudioSource fan;
        Material discs;
        bool shattered;
        CarPhysicsData setup;

        void Bind(RallyCar rally, Transform body)
        {
            car = rally;
            setup = car.physics;
            var cooling = new GameObject("Rear radiator");
            cooling.transform.SetParent(transform,false);
            cooling.transform.localPosition = new Vector3(0,.25f,-1.6f);
            fan = GameAudio.Source(cooling);
            fan.clip = GameAudio.Clip("story-fan-loop");
            fan.loop = true;
            fan.minDistance = 2;
            fan.pitch = 1.2f;
            foreach (var wheel in car.wheelMeshes)
            {
                var renderer = wheel.GetComponent<MeshRenderer>();
                var materials = renderer.sharedMaterials;
                for (int j=0;j<materials.Length;j++)
                {
                    if (!materials[j] || !materials[j].name.StartsWith("BrakeDisc")) continue;
                    if (!discs)
                    {
                        discs = new Material(materials[j]);
                        discs.EnableKeyword("_EMISSION");
                    }
                    materials[j] = discs;
                }
                renderer.sharedMaterials = materials;
            }
            model = body;
            car.Recovered += Repair;
            steering = body.Find("SteeringWheel");
            lever = body.Find("GearLever");
            string[] instruments = {"RPM","Boost","Speed","Temp"};
            string[] corners = {"FL","FR","RL","RR"};
            for (int i=0;i<4;i++)
            {
                needles[i] = body.Find("Needle"+instruments[i]);
                flaps[i] = body.Find("Mudflap_"+corners[i]);
            }
            foreach (var r in body.GetComponentsInChildren<MeshRenderer>())
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i=0;i<mats.Length;i++)
                {
                    var src = mats[i];
                    if (!src || !src.name.StartsWith("Glass")) continue;
                    if (!glass.TryGetValue(src,out var mat))
                    {
                        mat = new Material(Shader.Find("Standard"));
                        mat.color = new Color(.22f,.33f,.39f,.23f);
                        mat.SetFloat("_Mode",2);
                        mat.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);
                        mat.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
                        mat.SetInt("_ZWrite",0);
                        mat.EnableKeyword("_ALPHABLEND_ON");
                        mat.renderQueue = 3000;
                        glass.Add(src,mat);
                    }
                    mats[i] = mat;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
            foreach (var name in new[]{"FrontBumper","Bonnet","RearBumper","Wing"})
                if (body.Find(name) is Transform part) panels.Add(new Panel(part));
            // Keep the silhouette and moving wheels at distance. Cull the engine bay
            // first, then the cockpit and small moving details.
            var full = new List<Renderer>();
            var mid = new List<Renderer>();
            var far = new List<Renderer>();
            foreach (var mesh in body.GetComponentsInChildren<MeshRenderer>())
            {
                full.Add(mesh);
                if (mesh.name == "Mechanicals") continue;
                mid.Add(mesh);
                if (mesh.name == "Interior" || mesh.name.StartsWith("Needle") ||
                    mesh.name.StartsWith("Mudflap") || mesh.name == "GearLever" ||
                    mesh.name == "SteeringWheel") continue;
                far.Add(mesh);
            }
            var lod = body.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[]{new LOD(.16f,full.ToArray()), new LOD(.055f,mid.ToArray()), new LOD(.003f,far.ToArray())});
            lod.RecalculateBounds();
        }

        sealed class Panel
        {
            readonly Transform part;
            GameObject debris;
            public Panel(Transform t) { part=t; }
            public void Set(float front, float rear, Rigidbody car)
            {
                float damage = part.name == "Wing" || part.name == "RearBumper" ? rear : front;
                if (damage < (part.name == "Bonnet" ? .85f : .55f) || !part.gameObject.activeSelf) return;
                if (!debris)
                {
                    debris = Instantiate(part.gameObject);
                    var box = debris.AddComponent<BoxCollider>();
                    box.isTrigger = false;
                    debris.AddComponent<Rigidbody>().mass = 7;
                }
                debris.transform.SetPositionAndRotation(part.position,part.rotation);
                debris.SetActive(true);
                foreach (var c in car.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(debris.GetComponent<Collider>(),c);
                var rb = debris.GetComponent<Rigidbody>();
                rb.linearVelocity = car.GetPointVelocity(part.position)+Vector3.up*3;
                rb.angularVelocity = part.right*5;
                part.gameObject.SetActive(false);
            }
            public void Reset() { part.gameObject.SetActive(true); if (debris) debris.SetActive(false); }
            public void Dispose() { if (debris) Destroy(debris); }
        }

        void OnCollisionEnter(Collision collision)
        {
            if (!car || collision.contactCount == 0) return;
            Impact(transform.InverseTransformPoint(collision.GetContact(0).point),
                   collision.impulse.magnitude / car.physics.body.massKg);
        }

        public void Impact(Vector3 localPoint, float deltaV)
        {
            if (car && car.Story) return;
            float hit = Mathf.Clamp01((deltaV-4)/20);
            if (hit <= 0) return;
            if (localPoint.y > .54f && hit > .3f)
            {
                shattered = true;
                foreach (var mat in glass.Values) mat.color = Color.clear;
            }
            if (localPoint.y < -.05f) engine = Mathf.Clamp01(engine+hit*.25f);
            if (localPoint.z > .75f)
            {
                front = Mathf.Clamp01(front+hit);
                engine = Mathf.Clamp01(engine+hit*.72f);
            }
            if (localPoint.z < -.75f)
            {
                back = Mathf.Clamp01(back+hit);
                leak = Mathf.Clamp01(leak+hit);
            }
            if (Mathf.Abs(localPoint.x) > .56f && Mathf.Abs(Mathf.Abs(localPoint.z)-1.112f)<1.2f)
            {
                tyre = Mathf.Clamp01(tyre+hit);
                if (localPoint.z>0) pull = Mathf.Clamp(pull+Mathf.Sign(localPoint.x)*hit*5,-6,6);
            }
            foreach (var panel in panels) panel.Set(front,back,GetComponent<Rigidbody>());
            if (back >= .55f && model.Find("COL_Wing") is Transform wing) wing.gameObject.SetActive(false);
            ApplyDamage();
        }

        void ApplyDamage()
        {
            car.power = Mathf.Max(.28f,1-engine*.5f-Mathf.InverseLerp(103,135,coolant)*.55f);
            car.gripScale = 1-tyre*.36f;
            car.steeringPullDeg = pull;
            car.frontAeroScale = 1-front*.8f;
            car.rearAeroScale = back >= .55f ? .15f : 1-back;
        }

        public void Repair()
        {
            coolant = 25;
            if (shattered)
                foreach (var mat in glass.Values) mat.color = new Color(.22f,.33f,.39f,.23f);
            shattered = false;
            front = back = engine = leak = tyre = pull = brakeHeat = 0;
            foreach (var panel in panels) panel.Reset();
            if (model.Find("COL_Wing") is Transform wing) wing.gameObject.SetActive(true);
            ApplyDamage();
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.AudiE2);
#endif
            float target = car.occupied ? 86 + car.throttle*9 + leak*66 : 25;
            coolant = Mathf.MoveTowards(coolant,target,Time.fixedDeltaTime*(.65f+leak*2));
            brakeHeat = Mathf.Clamp01(brakeHeat + (car.brake*Mathf.Abs(car.speedKmh)*.002f-.05f)*Time.fixedDeltaTime);
            ApplyDamage();
        }

        void LateUpdate()
        {
            if (fan.clip && coolant >= 90 && !fan.isPlaying) fan.Play();
            if (coolant < 84 && fan.isPlaying) fan.Stop();
            fan.volume = Mathf.InverseLerp(84,96,coolant)*.13f;
            if (discs) discs.SetColor("_EmissionColor", new Color(2,.28f,.025f)*Mathf.InverseLerp(.32f,1,brakeHeat));
            if (!car.occupied) return;
            if (car.playerControl && Input.GetKeyDown(KeyCode.F5)) telemetry = !telemetry;
            float buzz = Mathf.Sin(Time.time*71)*Mathf.Clamp01(car.engineRpm/8000)*.7f;
            if (steering) steering.localRotation = Quaternion.Euler(0,0,-car.steer*245+pull+buzz);
            if (lever) lever.localRotation = Quaternion.Euler(car.IsShifting ? 0 : car.currentGear%2==0 ? -11 : 11,0,
                (1-(car.currentGear-1)/2)*9 + buzz);
            float flutter = Mathf.Clamp01(Mathf.Abs(car.speedKmh)/155);
            for (int i=0;i<4;i++)
            {
                float v = i==0 ? car.engineRpm/8000 : i==1 ? car.TurboBoost :
                          i==2 ? Mathf.Abs(car.speedKmh)/240 : (coolant-20)/120;
                readings[i] = Mathf.Lerp(readings[i],Mathf.Clamp01(v),1-Mathf.Exp(-Time.deltaTime*18));
                if (needles[i]) needles[i].localRotation = Quaternion.Euler(0,0,130-260*readings[i]+buzz);
                if (flaps[i]) flaps[i].localRotation = Quaternion.Euler(flutter*(37+5*Mathf.Sin(Time.time*32+i)),0,0);
            }
        }

        void OnGUI()
        {
            if (!telemetry || !car.playerControl || !car.occupied) return;
            GUI.Box(new Rect(16,160,380,126),
                $"Audi S1 E2    {car.engineRpm:0} RPM    Gear {car.currentGear}\n"+
                $"Wheel torque {car.AudiDriveTorqueNm:0} Nm\n"+
                $"Travel (mm)   {car.AudiSuspensionMm(0):0}   {car.AudiSuspensionMm(1):0}   {car.AudiSuspensionMm(2):0}   {car.AudiSuspensionMm(3):0}\n"+
                $"Boost {car.TurboBoost:P0}    Slip {car.MaxCombinedSlip:F2}    Contact {car.GroundedWheelCount}/4\n"+
                $"Coolant {coolant:F0} C    Brake heat {brakeHeat:P0}\n"+
                $"Power {car.power:P0}    Grip {car.gripScale:P0}    Pull {pull:F1} deg");
        }

        void OnDestroy()
        {
            foreach (var panel in panels) panel.Dispose();
            foreach (var mat in glass.Values) Destroy(mat);
            if (discs) Destroy(discs);
            if (car) car.Recovered -= Repair;
            if (setup) Destroy(setup);
        }
    }
}
