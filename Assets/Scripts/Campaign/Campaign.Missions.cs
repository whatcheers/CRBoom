using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed partial class Campaign
    {
        // ---------------------------------------------------------------- Buildings
        readonly List<BreakableBuilding> penford = new();

        void FindBuildings()
        {
            penford.Clear();
            foreach (var x in FindObjectsByType<BreakableBuilding>())
                if (Places.InPenford(x.GetComponent<MeshRenderer>().bounds.center)) penford.Add(x);
            Debug.Log($"CAMPAIGN Penford {penford.Count} buildings");
        }

        static Vector3 Top(BreakableBuilding b) { var x = b.GetComponent<MeshRenderer>().bounds; return new Vector3(x.center.x, x.max.y, x.center.z); }
        static string Key(BreakableBuilding b) { var x = b.GetComponent<MeshRenderer>().bounds.center; return $"{b.name}|{x.x:0}|{x.z:0}"; }

        // ---------------------------------------------------------------- The opening course
        static readonly float[] Slabs = { -33, -27, -18.5f, -12.5f, 0, 6, 12 };   // gaps of 2.5 m and 6.5 m, then the fence on the last one
        const float SlabHalf = 3, FenceAlong = 12, PileAlong = 25;

        IEnumerator Course()
        {
            var turn = Quaternion.Euler(0, Places.CourseYaw, 0);
            var ground = Places.Floor(Places.CourseMiddle).y;
            float top = ground + Places.WalkHeight;
            Vector3 On(float right, float along, float y) { var p = Places.OnCourse(right, along); p.y = y; return p; }
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(Places.CourseExit, 6);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(Places.CourseExit, 2);
            var root = (course = new GameObject("Opening course")).transform;
            var concrete = blockMaterial(new Color(.52f, .51f, .49f));
            for (int i = 0; i < Slabs.Length; i++)
            {
                var slab = CampaignCars.Part("course", "Walkway_" + "ABC"[i % 3], On(0, Slabs[i], top), turn);
                slab.transform.SetParent(root, true);
                var box = new GameObject("Slab").AddComponent<BoxCollider>();
                box.transform.SetParent(root, true);
                box.transform.SetPositionAndRotation(On(0, Slabs[i], top - .6f), turn);
                box.size = new Vector3(3, 1.2f, SlabHalf * 2);
                foreach (int side in new[] { -1, 1 }) Block(root, "Pier", On(0, Slabs[i] + side * 1.8f, (ground + top - 1.2f) / 2 - .3f), turn, new Vector3(2.2f, Places.WalkHeight - .6f, .7f), concrete);
            }
            // The way out: down to the street
            float run = 7, drop = Mathf.Atan2(Places.WalkHeight, run) * Mathf.Rad2Deg;
            float end = Slabs[^1] + SlabHalf;
            Block(root, "Ramp", On(0, end + run / 2, ground + Places.WalkHeight / 2 - .15f), turn * Quaternion.Euler(drop, 0, 0), new Vector3(3, .3f, Mathf.Sqrt(run * run + Places.WalkHeight * Places.WalkHeight)), concrete);
            var fence = CampaignCars.Part("course", "Fence", On(0, FenceAlong, top), turn);
            fence.transform.SetParent(root, true);
            var wall = new GameObject("Fence stop").AddComponent<BoxCollider>();
            wall.transform.SetParent(root, true);
            wall.transform.SetPositionAndRotation(On(0, FenceAlong, top + 1.3f), turn);
            wall.size = new Vector3(4, 2.6f, .12f);
            var pile = CampaignCars.Part("course", "C4_Pile", On(1.2f, PileAlong, ground), turn);
            var shelf = CampaignCars.Model("launcher_pickup");
            if (shelf) shelf.transform.SetPositionAndRotation(On(-3.2f, PileAlong, ground), turn);
            else shelf = Block(root, "Stand", On(-3.2f, PileAlong, ground + .35f), turn, new Vector3(1.2f, .7f, .5f), blockMaterial(new Color(.42f, .3f, .18f)));
            var spot = shelf.transform.Find("LauncherSpot");
            var tube = Instantiate(Resources.Load<GameObject>("Weapons/Launcher"));
            tube.transform.SetPositionAndRotation(spot ? spot.position : On(-3.2f, PileAlong, ground + .8f), turn * Quaternion.Euler(0, 90, 0));
            foreach (var x in new[] { pile, shelf, tube }) x.transform.SetParent(root, true);

            home = On(0, Slabs[0], top + .1f);
            homeYaw = Places.CourseYaw;
            Brief(CampaignText.T("opening_title"), CampaignText.T("opening_brief"));
            var lens = FlockCamera(root.parent);
            float install = 0;
            bool installed = false, installing = false;
            int last = 0;
            while (true)
            {
                yield return null;
                if (you.Dead) continue;
                Vector3 local = Quaternion.Inverse(turn) * (you.Position - Places.CourseMiddle);
                float along = local.z, feet = you.Position.y;
                bool over = along > FenceAlong + .4f;
                for (int i = 0; i < Slabs.Length; i++)
                    if (Mathf.Abs(along - Slabs[i]) < SlabHalf && Mathf.Abs(local.x) < 1.6f && feet > top - .3f) last = Mathf.Max(last, i);
                home = On(0, over ? FenceAlong + 1.5f : Slabs[last] - (last == Slabs.Length - 1 ? 1.5f : 0), top + .1f);
                if (!over && !HasCharges && feet < top - 1.3f && you.Now != Player.State.GettingIn) { you.Respawn(home, Places.CourseYaw); continue; }
                Marks.Clear();
                if (!over)
                {
                    float near = Slabs[last];
                    Aim(CampaignText.T("opening_cross"), CampaignText.T(near < -26 ? "opening_jump" : near < -1 ? "opening_runjump" : "opening_climb"));
                    continue;
                }
                if (!installed)
                {
                    // The camera first
                    bool near = you.Now == Player.State.OnFoot && Off(Places.CameraPole) < InstallReach;
                    if (near && you.Command.Use) installing = true;
                    if (!near) { installing = false; install = 0; }
                    if (installing) install += Time.deltaTime;
                    if (install >= InstallFor)
                    {
                        installed = true;
                        lens.color = new Color(1, .35f, .1f);
                        Pick();
                        SayAll("opening_call");
                    }
                    Point(Places.Floor(Places.CameraPole) + Vector3.up * 4.2f, "CAMERA", true);
                    Aim(CampaignText.T("opening_install"), near ? CampaignText.T(installing ? "opening_installing" : "opening_install_hint") : null);
                    continue;
                }
                if (!HasCharges && Off(pile.transform.position) < 1.9f && you.Now == Player.State.OnFoot)
                {
                    HasCharges = true;
                    Destroy(pile);
                    you.Loadout.Select(Weapon.Charges);
                    Pick();
                }
                if (!HasLauncher && Off(tube.transform.position) < 1.9f && you.Now == Player.State.OnFoot)
                {
                    HasLauncher = true;
                    Rockets = FullRockets;
                    Destroy(tube);
                    you.Loadout.Select(Weapon.Rockets);
                    Pick();
                }
                if (!HasCharges) Point(pile.transform.position + Vector3.up, "EXPLOSIVES");
                if (!HasLauncher) Point(tube.transform.position + Vector3.up, "ROCKET LAUNCHER");
                if (HasCharges && HasLauncher)
                {
                    Point(jeep.transform.position + Vector3.up * 2, "JEEP");
                    Aim(CampaignText.T("opening_getin"), CampaignText.T("opening_getin_hint"));
                    if (Driving(jeep)) yield break;
                }
                else Aim(CampaignText.T(!HasCharges ? "opening_explosives" : "opening_launcher"));
            }
        }

        const float InstallReach = 2.5f, InstallFor = 2;                          // m, s

        // A Flock camera: a black box on a pole under its own solar panel. Returns the light on its face
        Material FlockCamera(Transform parent)
        {
            var at = Places.Floor(Places.CameraPole);
            var turn = Quaternion.Euler(0, Places.CourseYaw + 90, 0);             // it looks across the way down
            cameraPole = new GameObject("Flock camera");
            var root = cameraPole.transform;
            var steel = blockMaterial(new Color(.36f, .38f, .4f));
            var black = blockMaterial(new Color(.04f, .04f, .05f));
            var lens = blockMaterial(new Color(.15f, .2f, .3f));
            Block(root, "Pole", at + Vector3.up * 1.8f, turn, new Vector3(.14f, 3.6f, .14f), steel);
            Block(root, "Box", at + Vector3.up * 2.75f + turn * new Vector3(0, 0, .22f), turn * Quaternion.Euler(12, 0, 0), new Vector3(.36f, .28f, .5f), black);
            Block(root, "Lens", at + Vector3.up * 2.69f + turn * new Vector3(0, 0, .48f), turn * Quaternion.Euler(12, 0, 0), new Vector3(.14f, .14f, .05f), lens);
            Block(root, "Solar panel", at + Vector3.up * 3.7f, turn * Quaternion.Euler(28, 0, 0), new Vector3(.95f, .05f, .7f), blockMaterial(new Color(.05f, .09f, .2f)));
            return lens;
        }

        static Material blockMaterial(Color ink) { var m = new Material(Shader.Find("Standard")) { color = ink }; m.SetFloat("_Glossiness", .1f); return m; }
        static GameObject Block(Transform root, string name, Vector3 at, Quaternion turn, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, true);
            go.transform.SetPositionAndRotation(at, turn);
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        void Pick()
        {
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), you.Position, .5f, 1.3f, 10);
        }

        // ---------------------------------------------------------------- 01
        IEnumerator Demolition()
        {
            Brief(CampaignText.T("01_title"), CampaignText.T("01_brief"));
            Chatter("01_radio");
            home = Places.Floor(Places.OnStart(1, Places.JeepAlong)) + Vector3.up * .1f;
            homeYaw = Places.StartYaw;
            BreakableBuilding last = null;
            float next = 0;
            while (true)
            {
                yield return null;
                if (you.Dead) { yield return Restarting("01_retry"); yield break; }
                if (Time.time < next) continue;
                next = Time.time + .25f;
                Settle();
                var up = penford.Where(b => !Rubble.Fallen(b)).OrderBy(b => Flat(Top(b) - you.Position).sqrMagnitude).ToList();
                Marks.Clear();
                if (up.Count == 0) break;
                last = up[0];
                foreach (var b in up.Take(up.Count <= 6 ? 6 : 3)) Point(Top(b), "STILL STANDING");
                Aim(CampaignText.T("01_objective"), CampaignText.T("01_progress", penford.Count - up.Count, penford.Count));
            }
            penfordDown = true;
            chatter.Clear();
            Aim(CampaignText.T("01_down"));
            float until = Time.time + 5;                                          // the last of it is still landing
            while (Time.time < until)
            {
                if (you.Dead) { yield return Restarting("01_retry"); yield break; }
                if (Time.time > next) { next = Time.time + .5f; Settle(); }
                yield return null;
            }
            Done();
            Settle();
            Marks.Clear();
        }

        // ---------------------------------------------------------------- The data center
        const float Spin = 60, NoSpin = 180, Arrived = 25;                        // s of driving; s after the chip; m from the loading spot

        RallyCar Rally() => you.AllCars.FirstOrDefault(c => c && c.name == "Rally Car Blue");

        // The rally car waits by the door, beside the chip
        void ParkRally()
        {
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(new List<Vector3> { Places.DataJeep, Places.DataDoor }, 5);
            var rally = Rally();
            if (rally && you.Car != rally) CampaignCars.Put(rally, Places.RallySpot, Places.DataYaw);
        }

        IEnumerator DataCentreStage()
        {
            Brief(CampaignText.T("dc_title"), CampaignText.T("dc_brief"));
            SayAll("dc_call");
            ParkRally();
            var rally = Rally();
            var chip = Chip.Drop(Places.DataDoor);
            home = Places.Floor(Places.Beside(Places.DataJeep, Places.DataYaw, -2.6f)) + Vector3.up * .1f;
            homeYaw = Places.DataYaw;
            while (!chip.Taken)
            {
                yield return null;
                Marks.Clear();
                Point(chip.transform.position + Vector3.up * .6f, "AI CHIP", true);
                Aim(CampaignText.T(Off(Places.DataDoor) > 40 ? "dc_drive" : "dc_chip"));
            }
            C5 = true;
            Marks.Clear();
            Say("dc_c5");
            // A spin in the rally car, then the radio. It comes anyway if he would rather not
            var body = rally ? rally.GetComponent<Rigidbody>() : null;
            float driven = 0, since = Time.time;
            while (driven < Spin && Time.time - since < NoSpin)
            {
                yield return null;
                Marks.Clear();
                if (you.Dead) continue;
                bool inIt = Driving(rally);
                if (inIt && body.linearVelocity.magnitude > 2) driven += Time.deltaTime;
                if (inIt) Aim(CampaignText.T("dc_driving"));
                else
                {
                    Aim(CampaignText.T("dc_spin"), CampaignText.T("dc_spin_hint"));
                    if (rally) Point(rally.transform.position + Vector3.up * 2, "RALLY CAR", true);
                }
            }
            SayAll("dc_broadcast");
            // The old Jeep is already at the plant when he gets there
            if (!Driving(jeep) && Off(Places.Pickup) > 60) CampaignCars.Put(jeep, Places.Pickup, Places.PickupYaw);
            while (you.Dead || Off(Places.Pickup) > Arrived)
            {
                Marks.Clear();
                Aim(CampaignText.T("dc_quaker"), CampaignText.T("dc_quaker_hint"));
                Point(Places.Pickup + Vector3.up * 2, "QUAKER OATS", true);
                yield return null;
            }
            Done();
            Marks.Clear();
        }

        // A whole floor that came to rest on its edge would stand there like a wall
        readonly Dictionary<Piece, float> upright = new();
        void Settle()
        {
            foreach (var b in penford)
            {
                if (!b || !b.Graph || !Rubble.Fallen(b)) continue;
                foreach (var p in b.Graph.pieces)
                {
                    if (!p || !p.IsBroken || p.kind != PieceKind.Slab || !p.Box.enabled || p.Box.bounds.size.y < 9) continue;
                    if (!upright.TryGetValue(p, out float since)) upright[p] = Time.time;
                    else if (Time.time > since + 2.5f) { upright.Remove(p); Explosive.Crumble(p); }
                }
            }
        }

        IEnumerator Restarting(string why)
        {
            Say(why);
            yield return new WaitForSeconds(2.5f);
            Restart(mission);
            yield return null;
        }

        // ---------------------------------------------------------------- 02
        const int Tries = 3;
        /// <summary>Packages lost since the briefing.</summary>
        public static int Failures { get; private set; }

        IEnumerator Delivery()
        {
            Brief(CampaignText.T("02_title"), CampaignText.T("02_brief"));
            Chatter("02_radio");
            // The old Jeep waits at the loading spot, whatever he came in
            if (!Driving(jeep))
            {
                var rally = Rally();
                if (rally && you.Car != rally && Flat(rally.transform.position - Places.Pickup).magnitude < 5) CampaignCars.Put(rally, Places.Beside(Places.Pickup, Places.PickupYaw, -6), Places.PickupYaw);
                if (Flat(jeep.transform.position - Places.Pickup).magnitude > 3) CampaignCars.Put(jeep, Places.Pickup, Places.PickupYaw);
            }
            Failures = PlayerPrefs.GetInt(LossKey, 0);
            bool told = Failures > 0;
            var route = Way("delivery_route");
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(route, 4.2f);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(route, 2);
            while (true)
            {
                // Into the Jeep at the plant
                Load = null;
                Route = null;
                while (true)
                {
                    yield return null;
                    Marks.Clear();
                    if (you.Dead) continue;
                    if (!Driving(jeep)) { Aim(CampaignText.T("02_getin"), CampaignText.T("02_getin_hint", Package)); Point(jeep.transform.position + Vector3.up * 2, "JEEP"); continue; }
                    bool there = Flat(jeep.transform.position - Places.Pickup).magnitude < 7;
                    Aim(CampaignText.T("02_pickup"), $"{CampaignText.T(there ? "02_stop_here" : "02_stop_spot")}      {Package}");
                    Point(Places.Pickup + Vector3.up * 2, "QUAKER OATS", true);
                    if (there && jeep.GetComponent<Rigidbody>().linearVelocity.magnitude < .8f) break;
                }
                home = Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.6f)) + Vector3.up * .1f;
                homeYaw = Places.PickupYaw;
                CampaignCars.Put(jeep, Places.Pickup, Places.PickupYaw);
                Load = TallLoad.On(jeep);
                Route = route;
                Hush();
                if (!told)
                {
                    SayAll("02_call");
                    told = true;
                }
                Say("02_lean");
                bool lost = false;
                float still = 0;
                while (true)
                {
                    yield return null;
                    Marks.Clear();
                    if (!Load || Load.Lost) { lost = true; break; }
                    Point(Places.Dropoff + Vector3.up * 2, "CZECH MUSEUM", true);
                    if (!Driving(jeep)) Point(jeep.transform.position + Vector3.up * 2, "JEEP");
                    Aim(CampaignText.T("02_deliver"), Driving(jeep) ? Package : CampaignText.T("02_getin_hint", Package));
                    bool there = Flat(jeep.transform.position - Places.Dropoff).magnitude < 9;
                    still = there && !Load.Tipped && jeep.GetComponent<Rigidbody>().linearVelocity.magnitude < .8f ? still + Time.deltaTime : 0;
                    if (there) Aim(CampaignText.T("02_stop_here"), Package);
                    if (still > 1) break;
                }
                Route = null;
                if (!lost) break;

                Failures++;
                Debug.Log($"CAMPAIGN package lost, failure {Failures}");
                bool over = Failures >= Tries;
                // Saved before the bang: quitting now does not give him a fourth
                if (over) { PlayerPrefs.SetInt(SavedKey, (int)Mission.Course); Forget(); }
                else PlayerPrefs.SetInt(LossKey, Failures);
                PlayerPrefs.Save();
                Hush();
                yield return Launch();
                if (over) { yield return Fired(); yield break; }
            }
            Load.Deliver(Places.Floor(Places.Beside(jeep.transform.position, jeep.transform.eulerAngles.y, 2.6f)));
            Load = null;
            PlayerPrefs.DeleteKey(LossKey);
            Done();
            chatter.Clear();
            Aim(CampaignText.T("02_delivered"));
            yield return Opening();
        }

        static string Package => CampaignText.T("02_package", Mathf.Min(Failures + 1, Tries), Tries);
        const float Away = 60, NoLater = 6;                                       // m from the drop-off; s

        IEnumerator Fired()
        {
            Say("02_fired");
            while (Talking) yield return null;
            Brief(CampaignText.T("02_over_title"), CampaignText.T("02_over_brief"));
            yield return new WaitForSecondsRealtime(BriefFor);
            Forget();                                                             // the Jeep that went with it too
            Restart(Mission.Course);
            yield return null;
        }

        // The museum makes room for its new wing
        IEnumerator Opening()
        {
            for (float until = Time.time + NoLater; Time.time < until && Off(Places.Dropoff) < Away;) yield return null;
            Immune = true;
            for (int i = 0; i < 5; i++)
            {
                Vector3 at = Places.Floor(Places.NewWing + Quaternion.Euler(0, i * 77, 0) * Vector3.forward * (i == 0 ? 0 : 7)) + Vector3.up * 1.5f;
                CampaignCars.Explode(at, 18, 2400, null);
                Blockage.Throw(at, i);
                if (i == 1) StoryProps.Aftermath(true);
                yield return new WaitForSeconds(.35f);
            }
            yield return new WaitForSeconds(3);
            Immune = false;
            SayAll("02_boom");
            while (Talking) yield return null;
        }

        static List<Vector3> Way(string file)
        {
            var way = new List<Vector3>();
            var text = Resources.Load<TextAsset>("Campaign/" + file);
            if (text) foreach (var line in text.text.Split('\n'))
                {
                    var p = line.Split(' ');
                    if (p.Length >= 3) way.Add(new Vector3(F(p[0]), F(p[1]), F(p[2])));
                }
            return way;
        }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        // The package goes off, takes the block with it and sends him over the rooftops
        IEnumerator Launch()
        {
            Aim(null);
            Vector3 at = jeep.transform.position + Vector3.up;
            Vector3 fling = Flat(jeep.GetComponent<Rigidbody>().linearVelocity);
            if (fling.magnitude < 1) fling = Flat(jeep.transform.forward);
            Immune = true;
            if (Driving(jeep)) you.Eject(OpenSky(jeep.transform.position + Vector3.up * 2.5f, fling.normalized));
            Destroy(jeep.GetComponent<TallLoad>());
            Load = null;
            LostVehicle();
            CampaignCars.Explode(at, 26, 2400, null);
            StartCoroutine(Block(at, 60));
            // Watch him sail, land and lie there a moment
            float limit = Time.time + 16, least = Time.time + 4, rest = 0;
            while (Time.time < limit && (rest < 1.2f || Time.time < least))
            {
                yield return null;
                rest = you.Now == Player.State.Down && !you.Tumbling || you.Now != Player.State.Down ? rest + Time.deltaTime : 0;
            }
            if (Failures >= Tries) yield break;                                   // still immune: the block is still coming down
            Say("02_again", 7);
            yield return new WaitForSeconds(4.5f);
            SweepPickup();
            CampaignCars.Put(jeep, Places.Beside(Places.Pickup, Places.PickupYaw, 0) + Quaternion.Euler(0, Places.PickupYaw, 0) * Vector3.back * 12, Places.PickupYaw);
            you.Respawn(Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.6f)) + Vector3.up * .1f, Places.PickupYaw);
            Immune = false;
        }

        // A package that went off beside the plant must not leave its loading spot under rubble
        static void SweepPickup()
        {
            Vector3 ahead = Quaternion.Euler(0, Places.PickupYaw, 0) * Vector3.forward;
            foreach (var hit in Physics.OverlapBox(Places.Pickup - ahead * 5 + Vector3.up * 5, new Vector3(6, 8, 16), Quaternion.Euler(0, Places.PickupYaw, 0), Player.World, QueryTriggerInteraction.Ignore))
                if (hit is not MeshCollider && hit.TryGetComponent(out Piece p) && p.IsBroken && !p.IsLatched) Explosive.Crumble(p);
            Physics.SyncTransforms();
        }

        // As near to where he was going as he can sail without a wall in the way
        static Vector3 OpenSky(Vector3 from, Vector3 ahead)
        {
            Vector3 best = ahead * 17 + Vector3.up * 30;
            float most = float.MinValue;
            for (int i = 0; i < 24; i++)
            {
                float turn = (i + 1) / 2 * (i % 2 == 0 ? 15 : -15);
                Vector3 v = Quaternion.Euler(0, turn, 0) * ahead * 17 + Vector3.up * 30, at = from;
                float free = 0;
                for (; free < 5; free += .1f)
                {
                    Vector3 step = (v + Physics.gravity * free) * .1f;
                    if (Physics.SphereCast(at, .8f, step, out _, step.magnitude, Player.World, QueryTriggerInteraction.Ignore)) break;
                    at += step;
                }
                float score = free - Mathf.Abs(turn) * .004f;
                if (score > most) { most = score; best = v; }
            }
            return best;
        }

        // A whole city block, from the middle out
        IEnumerator Block(Vector3 at, float reach)
        {
            var near = new List<(float d, BreakableBuilding b, Bounds box)>();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                if (b.Collapsed) continue;
                var box = b.GetComponent<MeshRenderer>().bounds;
                float d = Mathf.Sqrt(box.SqrDistance(at));
                if (d < reach) near.Add((d, b, box));
            }
            near.Sort((x, y) => x.d.CompareTo(y.d));
            float start = Time.time;
            foreach (var (d, b, box) in near.Take(14))
            {
                while (Time.time < start + d / 90) yield return null;
                if (!b || b.Collapsed) continue;
                Vector3 foot = new(box.center.x, b.streetY + 4, box.center.z);
                b.Hit(foot, Mathf.Clamp(Flat(box.extents).magnitude + 5, 14, 48), 2400, 16);
                if (DustEmitter.Instance) DustEmitter.Instance.Explosion(box.ClosestPoint(at), 14);
                if (GameAudio.Instance && d > 0) GameAudio.Instance.Explosion(foot);
            }
        }

        // ---------------------------------------------------------------- 03
        const float LaneSweep = 9, AmbulanceRear = 4.6f;                          // m
        static readonly float[] Offsets = { 0, 1, -1, 2, -2, 3, -3 };
        readonly List<Blockage> blockages = new();
        static readonly Collider[] inTheWay = new Collider[256];

        void ClearBlockages()
        {
            foreach (var x in blockages) if (x) Destroy(x.gameObject);
            blockages.Clear();
        }

        static bool Clear(List<Vector3> lane, int i, float offset, out Vector3 at)
        {
            Vector3 side = Blockage.Side(lane, i);
            at = Places.Floor(lane[i] + side * offset);
            int n = Physics.OverlapBoxNonAlloc(at + Vector3.up * 1.55f, new Vector3(1.25f, .95f, 1.2f), inTheWay, Quaternion.LookRotation(Vector3.Cross(side, Vector3.up)), Player.World, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
                if (inTheWay[k].GetComponent<Piece>() || inTheWay[k].GetComponent<BreakableBuilding>()) return false;
            return true;
        }

        // Is there a way through: every station of the lane clear somewhere, each next to the last. open holds the way
        static bool Survey(List<Vector3> lane, List<Vector3> open)
        {
            var from = new int[lane.Count, Offsets.Length];
            var spots = new Vector3[lane.Count, Offsets.Length];
            open.Clear();
            for (int i = 0; i < lane.Count; i++)
            {
                bool joined = false;
                for (int k = 0; k < Offsets.Length; k++)
                {
                    from[i, k] = -1;
                    if (!Clear(lane, i, Offsets[k], out spots[i, k])) continue;
                    if (i == 0) { from[0, k] = k; joined = true; continue; }
                    for (int j = 0; j < Offsets.Length; j++)
                        if (from[i - 1, j] >= 0 && Mathf.Abs(Offsets[j] - Offsets[k]) <= 1.01f) { from[i, k] = j; joined = true; break; }
                }
                if (!joined) return false;
            }
            int at = 0;
            while (from[lane.Count - 1, at] < 0) at++;
            for (int i = lane.Count - 1; i >= 0; i--) { open.Insert(0, spots[i, at]); at = from[i, at]; }
            return true;
        }

        // A blast in a lane turns the loose rubble round it to dust, so that it can be cleared
        void Sweep(Vector3 at, float radius)
        {
            if (blockages.Count == 0) return;
            foreach (var hit in Physics.OverlapSphere(at, radius, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit is MeshCollider || !hit.TryGetComponent(out Piece p) || !p.IsBroken || p.IsLatched) continue;
                Vector3 where = Flat(hit.bounds.center);
                if (blockages.Any(x => x && x.lane.Any(s => (where - Flat(s)).sqrMagnitude < LaneSweep * LaneSweep))) Explosive.Crumble(p);
            }
        }

        IEnumerator Renewal()
        {
            Brief(CampaignText.T("03_title"), CampaignText.T("03_brief"));
            Chatter("03_radio");
            StoryProps.Aftermath(true);
            var way = Way("ambulance_route");
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, 4.2f);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(way, 2);
            ClearBlockages();
            for (int i = 0; i < Places.Debris.Length; i++) blockages.Add(Blockage.Make(way, Places.Debris[i], i));
            Physics.SyncTransforms();
            var ambulance = Ambulance.Wait(Places.Floor(way[Places.AmbulanceStart]), Quaternion.Euler(0, Places.AmbulanceYaw, 0));
            home = Places.Floor(Places.Beside(Places.AmbulanceJeep, Places.AmbulanceYaw, -2.6f)) + Vector3.up * .1f;
            homeYaw = Places.AmbulanceYaw;
            // Straight on from the delivery: he and the Jeep are brought over to it
            if (Off(home) > 25)
            {
                if (Driving(jeep)) you.Eject(Vector3.zero);
                CampaignCars.Put(jeep, Places.AmbulanceJeep, Places.AmbulanceYaw);
                you.Respawn(home, homeYaw);
            }
            BombJeep.Supply(true);
            Say("03_bomb");
            Route = way.Skip(Places.AmbulanceStart).ToList();
            while (true)
            {
                yield return new WaitForSeconds(.5f);
                Marks.Clear();
                int done = 0;
                foreach (var x in blockages)
                {
                    if (!x.Cleared && Survey(x.lane, x.open)) x.Cleared = true;
                    if (x.Cleared) done++;
                    else Point(x.At + Vector3.up * 3, "DEBRIS");
                }
                if (done == blockages.Count) break;
                Point(ambulance.transform.position + Vector3.up * 3, "AMBULANCE", true);
                Aim(CampaignText.T("03_objective"), CampaignText.T("03_progress", done, blockages.Count));
            }
            Route = null;
            chatter.Clear();
            Say("03_clear");
            ambulance.Go(Through(way), blockages.Select(x => x.At).ToArray());
            while (!ambulance.There)
            {
                Marks.Clear();
                Aim(CampaignText.T("03_follow"));
                Point(ambulance.transform.position + Vector3.up * 3, "AMBULANCE", true);
                yield return null;
            }
            Say("03_arrived");
            Transform back = ambulance.transform;
            var chip = Chip.Spill(back.position - back.forward * 2.8f + Vector3.up * 1.3f, back.position - back.forward * AmbulanceRear);
            while (!chip.Taken)
            {
                Marks.Clear();
                Aim(CampaignText.T("03_fell"), CampaignText.T("03_pickup"));
                Point(chip.transform.position + Vector3.up * .8f, "AI CHIP", true);
                yield return null;
            }
            endless = HasLauncher = true;
            Done();
            Marks.Clear();
            you.Loadout.Select(Weapon.Rockets);
            Aim(CampaignText.T("03_hold"));
            Say("03_rockets");
            Say("03_voucher");
            yield return new WaitForSeconds(8);
            while (Talking) yield return null;
        }

        // The route, but through the gaps he has made
        List<Vector3> Through(List<Vector3> way)
        {
            var path = new List<Vector3>();
            foreach (var p in way.Skip(Places.AmbulanceStart))
            {
                var x = blockages.FirstOrDefault(b => (Flat(p) - Flat(b.At)).magnitude < Blockage.Half);
                if (!x) path.Add(p);
                else if (!x.passed) { path.AddRange(x.open); x.passed = true; }
            }
            return path;
        }

        // ---------------------------------------------------------------- 04
        sealed class Prepared
        {
            public readonly HashSet<string> fallen = new();
            public readonly List<(Vector3 at, Vector3 normal)> charges = new();
            public readonly List<(Vector3 at, float yaw)> jeeps = new();
            public Vector3 at;
            public float yaw;
        }
        Prepared prepared;
        const float Eye = 9600;                                                   // his eye against a launcher that never runs out

        Prepared Save()
        {
            var p = new Prepared { at = you.Position + Vector3.up * .2f, yaw = you.transform.eulerAngles.y };
            foreach (var b in FindObjectsByType<BreakableBuilding>()) if (Rubble.Fallen(b)) p.fallen.Add(Key(b));
            foreach (var c in you.Charges) if (c) p.charges.Add((c.transform.position, c.transform.forward));
            foreach (var j in BombJeep.All) if (j) p.jeeps.Add((j.transform.position, j.transform.eulerAngles.y));
            Debug.Log($"CAMPAIGN city saved: {p.fallen.Count} fallen, {p.charges.Count} charges, {p.jeeps.Count} Bomb Jeeps");
            return p;
        }

        internal static bool GunOpen => !Active || Now == Mission.Demonstration && me.prepared == null && !CamBotRaid.Active;
        internal static bool GunAllows(Vector3 at) => !Active || Flat(at - Places.Clarion).magnitude < Places.ClarionReach;

        IEnumerator Demonstration()
        {
            if (prepared == null)
            {
                Brief(CampaignText.T("04_title"), CampaignText.T("04_brief"));
                Chatter("04_radio");
                yield return ClarionSite.Build();
                shellAt = null;
                while (shellAt == null)
                {
                    yield return null;
                    Marks.Clear();
                    if (you.Dead) continue;
                    if (you.Now == Player.State.Artillery)
                    {
                        Aim(CampaignText.T("04_fire"), CampaignText.T("04_fire_hint"));
                        Point(Places.Clarion + Vector3.up * 40, "OLD CLARION");
                        continue;
                    }
                    bool close = Off(Places.HillPin) < 170;
                    Aim(CampaignText.T("04_find"), close ? CampaignText.T("04_find_hint") : null);
                    if (!close) Point(Places.Floor(Places.HillPin) + Vector3.up * 20, "MOUNT TRASHMORE");
                }
                Aim(null);
                Marks.Clear();
                chatter.Clear();
                ClarionSite.Fall(shellAt.Value);
                Immune = true;
                yield return new WaitForSeconds(11);                              // the flash, the fall and the cloud
                if (you.Now == Player.State.Artillery) you.UseCar();
            }
            else BringBack();

            CamBotRaid.Hold = true;
            CamBotRaid.FromAfar = prepared == null;
            CamBotFight.EyeHealth = Eye;
            CamBotRaid.Begin();
            if (!CamBotRaid.Bot) { Debug.LogError("CAMPAIGN CamBot could not start"); Leave(); yield break; }
            if (prepared == null)
            {
                yield return Reveal();
                home = Places.Floor(Places.Beside(BombJeep.Stand, Places.PickupYaw, -3)) + Vector3.up * .1f;
                homeYaw = Places.PickupYaw;
                you.Respawn(home, homeYaw);
            }
            Immune = false;
            CamBotRaid.Hold = false;
            if (prepared == null)
            {
                // He walks in from the horizon. What is ready by the time he is downtown is what a new try starts with.
                Say("04_walks", 9);
                while (!CamBotRaid.Arrived && !CamBotRaid.Won && CamBotRaid.Bot)
                {
                    yield return null;
                    Aim(CampaignText.T("04_ready"), CampaignText.T("04_ready_hint", CamBotRaid.ToTree.ToString("0")));
                    Marks.Clear();
                    Point(FiveSeasonsTree.Position + Vector3.up * 14, "TREE OF FIVE SEASONS", true);
                    if (BombJeep.All.Count > 0 && BombJeep.All[0]) Point(BombJeep.All[0].transform.position + Vector3.up * 3, "BOMB JEEP", true);
                    if (CamBotRaid.Bot) Point(CamBotRaid.Bot.Position + Vector3.up * 100, "CAMBOT");
                }
                prepared = Save();
            }
            Marks.Clear();
            Aim(CampaignText.T("04_eye"), CampaignText.T("04_eye_hint"));
            while (!CamBotRaid.Won && !CamBotRaid.TreeDown && CamBotRaid.Bot) yield return null;
            if (!CamBotRaid.Won)
            {
                Aim(CampaignText.T("04_tree_down"));
                yield return new WaitForSeconds(6);
                Restart(Mission.Demonstration);
                yield return null;
                yield break;
            }
            Aim(null);
            chatter.Clear();
            Hush();
            yield return new WaitForSeconds(6);
            SayAll("ending");
            while (Talking) yield return null;
            ended = true;                                                          // the data center goes dark
            yield return new WaitForSeconds(2);
            var tally = Count();
            Result = tally;
            PlayerPrefs.SetInt(SavedKey, 0);
            PlayerPrefs.Save();
            Debug.Log($"CAMPAIGN over: {tally.buildings} buildings, {tally.vehicles} vehicles, ${tally.cost:0}");
            while (!Input.GetKeyDown(KeyCode.Return) || GameMenu.Open) yield return null;
            Leave();
        }

        // The city as it stood when he set off
        void BringBack()
        {
            foreach (var j in prepared.jeeps) BombJeep.Spawn(j.at, j.yaw);
            foreach (var c in prepared.charges)
            {
                var ray = new Ray(c.at + c.normal * .6f, -c.normal);
                if (ChargePlacer.Instance && Physics.Raycast(ray, 2)) ChargePlacer.Instance.Place(ray, you.Charges, you);
            }
            home = prepared.at;
            homeYaw = prepared.yaw;
            you.Respawn(home, homeYaw);
        }

        // A giant lens turns to him; downtown a black chip lights up
        IEnumerator Reveal()
        {
            var bot = CamBotRaid.Bot;
            for (int i = 0; i < 3; i++) yield return null;
            Vector3 head = CamBotFight.Now ? CamBotFight.Now.Eye : bot.Position + Vector3.up * 75;
            Vector3 toTree = Flat(FiveSeasonsTree.Position - bot.Position).normalized, side = Vector3.Cross(Vector3.up, toTree);
            Vector3 eye = head + toTree * 34 + side * 16 - Vector3.up * 5;
            scene.Look(eye, () => CamBotFight.Now ? CamBotFight.Now.Eye : head);
            yield return new WaitForSeconds(.8f);
            bot.Watch = eye;
            yield return new WaitForSeconds(4);
            bot.Watch = null;
            var chip = Chip.Show(FiveSeasonsTree.Position - toTree * 3 + Vector3.up * 1.6f);
            Vector3 at = chip.transform.position;
            scene.Look(at - toTree * .9f + Vector3.up * .45f + side * .3f, () => at);
            yield return new WaitForSeconds(1.2f);
            chip.Light();
            yield return new WaitForSeconds(2.6f);
            Destroy(chip.gameObject);
            scene.Stop();
        }

        // ---------------------------------------------------------------- The bill
        const double PerCubicMetre = 420, PerVehicle = 31000;                     // dollars, made up
        internal static void LostVehicle() { PlayerPrefs.SetInt(CarsKey, PlayerPrefs.GetInt(CarsKey, 0) + 1); }

        static Tally Count()
        {
            var t = new Tally();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                if (!Rubble.Fallen(b)) continue;
                var s = b.GetComponent<MeshRenderer>().bounds.size;
                t.buildings++;
                t.cost += s.x * s.y * s.z * .6 * PerCubicMetre;
            }
            t.buildings += ClarionSite.Buildings;
            t.cost += ClarionSite.Volume * PerCubicMetre;
            t.vehicles = PlayerPrefs.GetInt(CarsKey, 0) + (ParkedCarManager.Instance ? ParkedCarManager.Instance.Wrecked : 0);
            t.cost += t.vehicles * PerVehicle;
            return t;
        }
    }
}
