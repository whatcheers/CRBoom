using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // City Hall: the walk to the Mayor and the five cameras, the Mayor, Penford, and the chip that makes C5
    public partial class Campaign
    {
        const float InstallReach = 2.3f, InstallFor = 2, Talk = 4.5f;             // m, s, m
        const float TipWithin = 5, TipBelow = 7.5f;                               // m from the foot of the scaffold; under that height he is not up it

        // A cornice under the roof, as the building has: nobody climbs the wall past it. It is left off behind the scaffold, so there he can
        static readonly (Vector3 at, Vector3 size, float yaw)[] Cornice =
        {
            (new(-121.11f, 14.6f, 23.33f), new(1.0f, 0.6f, 29.18f), 232.4f),
            (new(-136.52f, 14.6f, 20.26f), new(1.0f, 0.6f, 14.92f), 322.4f),
            (new(-136.09f, 14.6f, 29.37f), new(1.0f, 0.6f, 12.78f), 52.4f),
            (new(-133.87f, 14.6f, 34.86f), new(1.0f, 0.6f, 8.58f), 322.8f),
            (new(-139.76f, 14.6f, 34.13f), new(1.0f, 0.6f, 12.86f), 232.7f),
            (new(-150.84f, 14.6f, 38.91f), new(1.0f, 0.6f, 22.03f), 322.7f),
            (new(-152.47f, 14.6f, 50.92f), new(1.0f, 0.6f, 12.96f), 52.5f),
            (new(-150.32f, 14.6f, 56.63f), new(1.0f, 0.6f, 9.04f), 322.6f),
            (new(-156.21f, 14.6f, 56.16f), new(1.0f, 0.6f, 12.53f), 232.4f),
            (new(-164.92f, 14.6f, 58.06f), new(1.0f, 0.6f, 14.64f), 322.6f),
            (new(-158.04f, 14.6f, 71.92f), new(1.0f, 0.6f, 28.76f), 52.5f),
            (new(-139.96f, 14.6f, 71.15f), new(1.0f, 0.6f, 24.2f), 142.6f), (new(-120.04f, 14.6f, 45.1f), new(1.0f, 0.6f, 34.2f), 142.6f)   // the front, either side of the scaffold
        };

        StoryPerson mayor;
        readonly StoryCamera[] cameras = new StoryCamera[5];
        BreakableBuilding cityHall;
        Transform doorLeaf;
        float doorOpen, doorSwing;                                                // 0 shut to 1 open; degrees about up when open
        Quaternion doorShut;
        bool mayorAtDoor;
        bool volunteers;
        static bool atPlant;                                                      // he has been to Penford: a new try starts there

        /// <summary>This mission begins in front of City Hall with the Mayor.</summary>
        bool AtMayor => mission == Mission.Demolition && !atPlant || mission == Mission.DataCenter;

        /// <summary>What the story puts at City Hall, whichever mission it is.</summary>
        void CityHall()
        {
            cityHall = FindObjectsByType<BreakableBuilding>().FirstOrDefault(b => b.name == "Cedar Rapids City Hall");
            if (cityHall) { cityHall.sturdy = true; cityHall.whole = mission <= Mission.DataCenter; }
            else Debug.LogError("CAMPAIGN no City Hall");
            var root = new GameObject("City Hall works").transform;
            StoryStage.Keep(root.gameObject);
            var stone = blockMaterial(new Color(.78f, .74f, .66f));
            bool hasNewHall = CityHallBuilding.Instance != null;
            foreach (var (at, size, yaw) in Cornice)
            {
                var c = Block(root, "Cornice", at, Quaternion.Euler(0, yaw, 0), size, stone);
                if (hasNewHall && c.TryGetComponent(out MeshRenderer mr)) mr.enabled = false;
            }

            var along = Quaternion.Euler(0, Places.AlongYaw, 0);
            Material sheet = blockMaterial(new Color(.62f, .71f, .66f)), steel = blockMaterial(new Color(.42f, .44f, .46f)), plank = blockMaterial(new Color(.55f, .42f, .27f)), box = blockMaterial(new Color(.22f, .24f, .26f));
            Material boxTrim = blockMaterial(new Color(.14f, .15f, .17f));
            Vector3 siteBoxPos = new(-132.64f, 1.71f, 63.35f);
            Block(root, "Site box", siteBoxPos, along, new(2, 3.1f, 3.3f), box);
            // Decorative steel container framing & latch strips on street-facing side (colliders stripped)
            foreach (float tz in new[] { -1.6f, 0f, 1.6f })
                Bare(Block(root, "Site box rib", siteBoxPos + along * new Vector3(1.01f, 0f, tz), along, new(.06f, 3.06f, .09f), boxTrim));
            foreach (float ty in new[] { -1.48f, 1.48f })
                Bare(Block(root, "Site box rail", siteBoxPos + along * new Vector3(1.01f, ty, 0f), along, new(.06f, .1f, 3.28f), boxTrim));
            foreach (float tx in new[] { -.97f, .97f })
                Bare(Block(root, "Site box cap", siteBoxPos + along * new Vector3(tx, 1.52f, 0f), along, new(.08f, .08f, 3.32f), boxTrim));
            Block(root, "Scaffold sheeting", new(-130.85f, 4.28f, 60.63f), along, new(2, 8.24f, 3), sheet);
            Block(root, "Scaffold deck", new(-127.63f, 8.25f, 63.09f), along, new(6.2f, .3f, 3), plank);
            Block(root, "Deck post", new(-124.54f, 4.03f, 63.82f), along, new(.2f, 8.14f, .2f), steel);
            Block(root, "Deck post", new(-126.12f, 4.03f, 65.89f), along, new(.2f, 8.14f, .2f), steel);
            // Tubes, braces and planks over the sheeting. Only looks: he climbs the sheeting itself
            Vector3 Bay(float x, float y, float z) => new Vector3(-130.85f, y, 60.63f) + along * new Vector3(x, 0, z);
            void Tube(Vector3 a, Vector3 b, float thick = .07f) => Bare(Block(root, "Tube", (a + b) / 2, Quaternion.LookRotation(b - a), new(thick, thick, (b - a).magnitude), steel));
            foreach (float x in new[] { -1.06f, 1.06f })
            {
                foreach (float z in new[] { -1.56f, 0, 1.56f }) Tube(Bay(x, .1f, z), Bay(x, 9.4f, z));
                for (int level = 0; level <= 4; level++) Tube(Bay(x, .3f + level * 2, -1.6f), Bay(x, .3f + level * 2, 1.6f));
                for (int level = 0; level < 4; level++) { float way = level % 2 == 0 ? 1 : -1; Tube(Bay(x, .3f + level * 2, -1.56f * way), Bay(x, 2.3f + level * 2, 1.56f * way), .045f); }
            }
            foreach (float z in new[] { -1.56f, 1.56f })
                for (int level = 0; level <= 4; level++) Tube(Bay(-1.1f, .3f + level * 2, z), Bay(1.1f, .3f + level * 2, z));
            for (int level = 1; level <= 3; level++) Bare(Block(root, "Planks", Bay(0, .3f + level * 2, 0), along, new(2.3f, .08f, 3.3f), plank));
            // The second lift, up to the roof: tubes on the street side only, so nothing is in his way up the wall
            foreach (float z in new[] { -1.56f, 0, 1.56f }) Tube(Bay(1.06f, 9.4f, z), Bay(1.06f, 15.5f, z));
            for (int level = 0; level < 3; level++)
            {
                float y = 10.7f + level * 2, way = level % 2 == 0 ? 1 : -1;
                Tube(Bay(1.06f, y, -1.6f), Bay(1.06f, y, 1.6f));
                Tube(Bay(1.06f, y - 2, -1.56f * way), Bay(1.06f, y, 1.56f * way), .045f);
                foreach (float z in new[] { -1.56f, 1.56f }) Tube(Bay(-1.1f, y, z), Bay(1.1f, y, z));
            }

            doorLeaf = null;
            doorOpen = 0;
            if (!CityHallBuilding.Instance)
            {
                var door = StoryStage.Prop("OfficeDoor", Places.CityDoor + Quaternion.Euler(0, Places.OutYaw, 0) * Vector3.forward * .12f, Places.OutYaw);
                doorLeaf = StoryStage.Find(door.transform, "DoorLeaf");
                if (doorLeaf && doorLeaf.TryGetComponent(out MeshRenderer glass))
                {
                    doorShut = doorLeaf.rotation;
                    // Out towards the street: whichever way takes its free edge there
                    Vector3 free = glass.bounds.center - doorLeaf.position, street = Quaternion.Euler(0, Places.OutYaw, 0) * Vector3.forward;
                    doorSwing = Vector3.Dot(Quaternion.Euler(0, 95, 0) * free, street) > Vector3.Dot(Quaternion.Euler(0, -95, 0) * free, street) ? 95 : -95;
                }
            }
            for (int i = 0; i < cameras.Length; i++)
            {
                var (at, yaw, _) = Places.Cameras[i];
                cameras[i] = StoryStage.Camera($"Camera 0{i + 1}", at, yaw);
                if (i is 2 or 3) foreach (var c in cameras[i].GetComponentsInChildren<Collider>()) Destroy(c);   // on his way up the wall
                if (i > 2) Bare(Block(root, "Post", at - Vector3.up * .75f, Quaternion.Euler(0, yaw, 0), new(.1f, 1.5f, .1f), steel));
                if (mission > Mission.Course) cameras[i].Ready();
            }
            mayor = StoryPerson.Spawn("Mayor", "The Mayor", mission == Mission.Course ? Places.MayorAtDoor : Places.Floor(Places.MayorFront), mission == Mission.Course ? 12.6f : Places.CityJeepYaw);
            if (mayor) mayor.LookAtPlayer();
            Physics.SyncTransforms();
        }

        static void Bare(GameObject x) { if (x.TryGetComponent(out Collider c)) Destroy(c); }

        static GameObject BuildRadioProp()
        {
            var root = new GameObject("Radio").transform;
            var body = blockMaterial(new Color(.14f, .15f, .17f));
            var grille = blockMaterial(new Color(.28f, .30f, .33f));
            var metal = blockMaterial(new Color(.68f, .71f, .74f));
            var led = blockMaterial(new Color(.15f, 1f, .35f));
            led.EnableKeyword("_EMISSION");
            led.SetColor("_EmissionColor", new Color(.15f, 1f, .35f) * 1.4f);
            Bare(Block(root, "Body", Vector3.zero, Quaternion.identity, new(.065f, .14f, .036f), body));
            Bare(Block(root, "Grille", new(0, .02f, .019f), Quaternion.identity, new(.048f, .052f, .006f), grille));
            Bare(Block(root, "Antenna", new(-.022f, .14f, 0), Quaternion.identity, new(.009f, .14f, .009f), body));
            Bare(Block(root, "Knob", new(.018f, .08f, 0), Quaternion.identity, new(.016f, .022f, .016f), metal));
            Bare(Block(root, "LED", new(.018f, .056f, .019f), Quaternion.identity, new(.01f, .01f, .006f), led));
            return root.gameObject;
        }

        void LeaveCityHall()
        {
            if (cityHall) cityHall.sturdy = cityHall.whole = false;
            CityHallBuilding.Instance?.HoldCampaignDoor(false);
            freeing = null; thrown = false;
            cityHall = null;
            mayor = null;
            doorLeaf = null;
            mayorAtDoor = false;
        }

        // She holds it, steps out, and it swings shut behind her
        void SwingDoor()
        {
            bool held = mayor && mission == Mission.Course && mayorAtDoor && (mayor.Now == StoryPerson.Pose.HoldDoor || mayor.Walking);
            if (CityHallBuilding.Instance)
            {
                CityHallBuilding.Instance.HoldCampaignDoor(held);
                return;
            }
            if (!doorLeaf) return;
            doorOpen = Mathf.MoveTowards(doorOpen, held ? 1 : 0, Time.deltaTime * 1.6f);
            doorLeaf.rotation = Quaternion.AngleAxis(doorSwing * Mathf.SmoothStep(0, 1, doorOpen), Vector3.up) * doorShut;
        }

        /// <summary>Waits until he is beside her.</summary>
        IEnumerator ToMayor(string objective, bool mark = true)
        {
            if (!mayor) yield break;
            while (you.Dead || Off(mayor.transform.position) > Talk || you.Now != Player.State.OnFoot)
            {
                Marks.Clear();
                Aim(objective, you.Now == Player.State.InCar && Off(mayor.transform.position) < 25 ? "Get out to talk to her" : null);
                if (mark) Point(mayor.transform.position + Vector3.up * 2.1f, "THE MAYOR", true);
                yield return null;
            }
            Marks.Clear();
            mayor.Face(you.Position);
        }

        // ---------------------------------------------------------------- The walk to her
        IEnumerator Course()
        {
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(new[] { Places.CityStart, Places.MayorAtDoor }, 2);
            if (!mayor) yield break;
            if (At(Act.Cameras))
            {
                HasLauncher = true;
                Rockets = FullRockets;
                you.Loadout.Select(Weapon.Rockets);
                mayor.transform.position = Places.Floor(Places.MayorFront);
                StandAt(Places.Cameras[0].stand, Places.AlongYaw);
                yield return Installing();
                yield break;
            }
            mayorAtDoor = true;
            mayor.Now = StoryPerson.Pose.HoldDoor;
            while (you.Dead || Off(mayor.transform.position) > Talk)
            {
                yield return null;
                if (you.Dead) continue;
                Marks.Clear();
                Point(mayor.transform.position + Vector3.up * 2.1f, "THE MAYOR", true);
                Aim(StoryTalk.Aim("mayor_door"));
            }
            Marks.Clear();
            Aim(null);
            home = Places.Floor(Places.Cameras[0].stand) + Vector3.up * .1f;
            // She lets go of the door and steps outside
            mayor.Now = StoryPerson.Pose.Stand;
            var outside = Places.MayorAtDoor + Quaternion.Euler(0, Places.OutYaw, 0) * Vector3.forward * 1.6f;
            mayor.WalkTo(outside);
            while (mayor.Walking) yield return null;
            mayorAtDoor = false;
            mayor.Face(you.Position);
            yield return StoryTalk.Run("mayor_door", 1, 6);
            yield return StoryTalk.Run("mayor_offer", 1, 2);
            Pick();
            var radio = BuildRadioProp();
            mayor.Give(radio, new Vector3(-.08f, .02f, .10f), new Vector3(12, 180, 0));
            mayor.Now = StoryPerson.Pose.Hold;
            yield return StoryTalk.Run("mayor_offer", 3, 3);
            if (radio)
            {
                radio.transform.SetParent(null, true);
                Vector3 from = radio.transform.position, baseScale = radio.transform.localScale;
                for (float t = 0; t < .25f; t += Time.deltaTime)
                {
                    float u = Mathf.SmoothStep(0, 1, t / .25f);
                    Vector3 to = you.Position + Vector3.up * 1.25f + you.transform.right * .18f;
                    radio.transform.position = Vector3.Lerp(from, to, u);
                    radio.transform.localScale = baseScale * Mathf.Lerp(1f, .45f, u * u);
                    yield return null;
                }
                Destroy(radio);
            }
            Pick();
            StoryStage.Sound("earpiece-on");
            mayor.Now = StoryPerson.Pose.Stand;
            yield return StoryTalk.Run("mayor_offer", 4, 4);
            HasLauncher = true;
            Rockets = FullRockets;
            you.Loadout.Select(Weapon.Rockets);
            Pick();
            mayor.WalkTo(Places.MayorFront);
            yield return StoryTalk.Run("mayor_offer", 5, 5);
            yield return Installing();
        }

        IEnumerator Cameras()
        {
            float held = 0, refill = 0;
            int done = 0, at = -1;
            while (done < cameras.Length)
            {
                yield return null;
                Marks.Clear();
                if (you.Dead) { held = 0; continue; }
                // She found it with a few rockets in it. There are always a few more
                refill = Rockets == 0 ? refill + Time.deltaTime : 0;
                if (refill > 1.5f) Rockets = FullRockets;
                int near = -1;
                for (int i = 0; i < cameras.Length; i++)
                    if (!cameras[i].Chip && you.Now == Player.State.OnFoot && (you.Position - Places.Cameras[i].stand).magnitude < InstallReach) near = i;
                if (near != at) { at = near; held = 0; }
                bool holding = near >= 0 && (Input.GetKey(KeyCode.E) | you.Command.Use);
                held = holding ? held + Time.deltaTime : 0;
                if (near == 3) { if (!cameras[3].Watching) cameras[3].Watch(() => you.Position + Vector3.up * 1.5f); }
                if (held >= InstallFor)
                {
                    cameras[near].Install();
                    done++;
                    held = 0;
                    if (near == 3) { cameras[3].Blink(2); StoryTalk.Play("cam04_install"); }
                    continue;
                }
                for (int i = 0; i < cameras.Length; i++) if (!cameras[i].Chip) Point(cameras[i].Eye + Vector3.up * .5f, $"CAMERA 0{i + 1}", true);
                bool foot = you.Now == Player.State.OnFoot && you.Position.y < TipBelow && Off(Places.ScaffoldFoot) < TipWithin;
                Aim(StoryTalk.Aim("mayor_offer"), near < 0 ? foot ? "W + SPACE  Climb the scaffold" : $"{done} of 5 installed" : held > 0 ? $"Installing {held / InstallFor * 100:0}%" : "Hold E");
            }
            Marks.Clear();
            Aim(null);
            home = Places.Floor(Places.C5Mark) + Vector3.up * .1f;
            homeYaw = Places.AlongYaw;
        }

        IEnumerator Installing()
        {
            mayor.Face(Places.CityJeepYaw);
            yield return Cameras();
            yield return StoryTalk.Run("cams_done", 1, 3);
            StoryStage.Sound("chime");
            StoryTalk.Play("cams_done", 4, 4);
            yield return ToMayor("Collect your $250 from the Mayor");
            Done();
        }

        // ---------------------------------------------------------------- 01
        IEnumerator Demolition()
        {
            if (!atPlant)
            {
                yield return ToMayor("Talk to the Mayor");
                StoryStage.Sound("cash-count", mayor.Head);
                yield return StoryTalk.Run("penford_brief", 1, 1);
                HasCharges = true;
                you.Loadout.Select(Weapon.Charges);
                Pick();
                yield return StoryTalk.Run("penford_brief", 2, 2);
                yield return StoryTalk.Run("penford_brief", 3, 3);
                yield return StoryTalk.Run("penford_brief", 4, 4);
                yield return StoryTalk.Run("penford_brief", 5, 5);
                yield return StoryTalk.Run("penford_brief", 6, 6);
                if (!HasLauncher) { HasLauncher = true; Rockets = FullRockets; }
                while (penford.All(b => !b || Off(Top(b)) > 120))
                {
                    Marks.Clear();
                    Aim(StoryTalk.Aim("penford_brief", 1));
                    Point(Places.PenfordStart + Vector3.up * 25, "PENFORD");
                    yield return null;
                }
                atPlant = true;
            }
            home = Places.Floor(Places.OnStart(1, Places.JeepAlong)) + Vector3.up * .1f;
            homeYaw = Places.StartYaw;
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
                // Any six of the tanks set the plant off, and finding them is his job. Once there are too few, whatever still stands is marked
                var tanks = PlantBlast.AllTanks().Where(b => !Rubble.Fallen(b)).ToList();
                var rigged = PlantBlast.Rigged(you.Charges);
                const int Six = PlantBlast.Needed;
                bool six = tanks.Count >= Six && !PlantBlast.Going;
                if (!six) foreach (var b in up.Take(3)) Point(Top(b), "STILL STANDING");
                Aim(StoryTalk.Aim("penford_brief", 2), six ? $"{Mathf.Min(rigged.Count, Six)} of {Six} tanks tagged" : CampaignText.T("01_progress", penford.Count - up.Count, penford.Count));
                yield return null;
            }
            Done();
            Settle();
            StoryStage.Sound("camera-blink");
            yield return StoryTalk.Run("penford_down", 1, 2);
            yield return new WaitForSeconds(1.5f);
            StoryTalk.Play("penford_down", 3, 3);
            yield return ToMayor(StoryTalk.Aim("penford_down"));
            atPlant = false;
        }

        // ---------------------------------------------------------------- C5, and Otto's rally car
        const float High = 7, OnMark = 3.5f, Arrived = 25;                        // m above the mark; m; m from the loading spot

        IEnumerator DataCentreStage()
        {
            home = Places.Floor(Places.C5Mark) + Quaternion.Euler(0, Places.CityJeepYaw, 0) * Vector3.forward * 3 + Vector3.up * .1f;
            homeYaw = Places.AlongYaw;
            if (At(Act.RallyCar)) C5 = true;
            else yield return FirstJump();
            var rally = Rally();
            if (rally) yield return Crash(rally);
            yield return StoryTalk.Run("rally_crash");
            // From here to Quaker, with the radio on
            bool heard = false;
            freeing = rally;
            Vector3 lastAt = rally ? rally.transform.position : default;
            float jammed = 0;
            if (Off(Places.Pickup) > 60) CampaignCars.Put(jeep, Places.Beside(Places.Pickup, Places.PickupYaw, 0), Places.PickupYaw);
            while (you.Dead || Off(Places.Pickup) > Arrived)
            {
                yield return null;
                Marks.Clear();
                // On the pedals and going nowhere, or on its roof: say again what helps
                if (rally)
                {
                    if ((rally.transform.position - lastAt).magnitude > 2) { lastAt = rally.transform.position; jammed = 0; }
                    else if (Driving(rally) && (rally.throttle > .2f || rally.transform.up.y < .4f)) jammed += Time.deltaTime;
                }
                Aim(StoryTalk.Aim("rally_crash"), jammed > 3 ? "Stuck? Get out and set off C5 under the car" : null);
                if (rally && !Driving(rally) && Off(rally.transform.position) < 200) Point(rally.transform.position + Vector3.up * 2, "RALLY CAR", true);
                Point(Places.Pickup + Vector3.up * 2, "QUAKER OATS", true);
                if (heard || Off(Places.CityHallFront) < 40 || you.Now != Player.State.InCar) continue;
                heard = volunteers = true;
                StartCoroutine(Volunteers());
            }
            freeing = null;
            while (StoryTalk.Talking || volunteers) yield return null;            // there is a silent gap in the middle of it
            Done();
            Marks.Clear();
        }

        IEnumerator FirstJump()
        {
            yield return ToMayor("Talk to the Mayor");
            yield return StoryTalk.Run("c5_chip", 1, 2);
            StoryStage.Sound("chip-insert");
            C5 = true;
            you.Loadout.Select(Weapon.Charges);
            yield return StoryTalk.Run("c5_chip", 3, 5);

            var mark = Places.Floor(Places.C5Mark);
            var paint = new GameObject("C5 mark").transform;
            StoryStage.Keep(paint.gameObject);
            var orange = blockMaterial(new Color(.93f, .42f, .16f));
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, Places.AlongYaw + i * 90, 0);
                Bare(Block(paint, "Line", mark + q * Vector3.forward * .9f + Vector3.up * .02f, q, new Vector3(1.9f, .02f, .1f), orange));
            }
            float apex = 0;
            int misses = 0;
            while (true)
            {
                yield return null;
                Marks.Clear();
                Point(mark + Vector3.up * 1.2f, "C5 MARK", true);
                Aim(StoryTalk.Aim("c5_chip"), "Put it on the mark, stand on it, set it off");
                if (you.Dead) { apex = 0; continue; }
                float up = you.Position.y - mark.y;
                if (Off(mark) < 30) apex = Mathf.Max(apex, up);
                if (up > 1.2f || apex < High) continue;
                if (Off(mark) < OnMark + misses * 2) break;                       // a little kinder every time
                misses++;
                apex = 0;
            }
            Destroy(paint.gameObject);
            Marks.Clear();
            Aim(null);
            // Shoes first, on the same square of sidewalk
            you.Respawn(Places.Floor(new Vector3(you.Position.x, mark.y, you.Position.z)) + Vector3.up * .05f, Quaternion.LookRotation(Flat(mayor.transform.position - you.Position) + Vector3.forward * .001f).eulerAngles.y);
            StoryStage.Sound("tiny-damage", mark, .2f);
            mayor.Face(you.Position);
            yield return StoryTalk.Run("c5_landed");
        }

        // C5 under the rally car always gets it out: away from City Hall when it is near, straight up anywhere else
        const float FreeReach = 5, FreeWithin = 3, FreeMove = 3;                  // m from the car; s; m
        RallyCar freeing;
        bool thrown;

        void FreeRally(Vector3 at)
        {
            if (!freeing || thrown || (freeing.transform.position + Vector3.up * .6f - at).magnitude > FreeReach) return;
            StartCoroutine(Free(freeing));
        }

        IEnumerator Free(RallyCar car)
        {
            thrown = true;
            var body = car.GetComponent<Rigidbody>();
            Vector3 from = car.transform.position, street = Quaternion.Euler(0, Places.OutYaw, 0) * Vector3.forward;
            bool hall = Flat(from - Places.CrashWall).magnitude < 60;
            yield return new WaitForFixedUpdate();                                // after the blast's own push, which may point into the wall
            if (body) body.linearVelocity = (hall ? street * 7 : Vector3.zero) + Vector3.up * 6;
            yield return new WaitForSeconds(FreeWithin);
            // Still wedged, or on its side: stand it on the street
            if (car && freeing == car && (Flat(car.transform.position - from).magnitude < FreeMove && hall || car.transform.up.y < .5f))
            {
                if (DustEmitter.Instance) DustEmitter.Instance.Explosion(car.transform.position, 2);
                if (hall) CampaignCars.Put(car, Places.CityJeep, Places.CityJeepYaw);
                else CampaignCars.Put(car, car.transform.position, car.transform.eulerAngles.y);
            }
            thrown = false;
        }

        IEnumerator Volunteers()
        {
            yield return StoryTalk.Run("radio_volunteers", 1, 1);
            yield return new WaitForSeconds(1.4f);
            yield return StoryTalk.Run("radio_volunteers", 2, 3);
            volunteers = false;
        }

        const float Lean = 20, PanRate = 12, LastOfWay = 15;                      // degrees the view may turn towards the car, and per s; m of its route

        // Across the street, looking at the wall: she is near and to one side, and the car crosses the picture
        Vector3 RallySeat(List<Vector3> route)
        {
            Vector3 feet = mayor.transform.position, chest = feet + Vector3.up * 1.2f, head = feet + Vector3.up * 1.62f;
            Vector3 wall = Places.CrashWall + Way(Places.OutYaw) * .4f, mid = (feet + Places.CrashWall) / 2;
            var way = new List<Vector3>();
            float along = 0;
            for (int i = route.Count - 1; i > 0 && along < LastOfWay; i--)
                for (int k = 0; k < 4 && along < LastOfWay; k++, along += Vector3.Distance(route[i], route[i - 1]) / 4)
                    way.Add(Vector3.Lerp(route[i], route[i - 1], k / 4f) + Vector3.up);
            bool Sees(Vector3 from, Vector3 to)
            {
                foreach (var hit in Physics.RaycastAll(from, to - from, (to - from).magnitude - .15f, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.transform.IsChildOf(mayor.transform) && !hit.transform.IsChildOf(you.transform) && !hit.collider.GetComponentInParent<RallyCar>()) return false;
                return true;
            }
            Vector3 best = Places.Floor(mid + Way(Places.OutYaw) * 11) + Vector3.up * 2.2f;
            float most = float.MinValue, chosen = float.NaN;
            int seen = 0;
            foreach (float far in new[] { 9, 10, 11, 12, 13, 14 })
                for (float a = -60; a <= 60; a += 10)
                    foreach (float high in new[] { 1.8f, 2.2f, 2.6f })
                    {
                        Vector3 eye = Places.Floor(mid + Way(Places.OutYaw + a) * far) + Vector3.up * high;
                        if (Physics.CheckSphere(eye, .5f, ~0, QueryTriggerInteraction.Ignore) || !Sees(eye, head) || !Sees(eye, chest) || !Sees(eye, wall)) continue;
                        Vector3 aside = Flat(you.Position - eye), her = Flat(chest - eye), there = Flat(wall - eye);
                        if (aside.magnitude < her.magnitude && Vector3.Angle(aside, her) < 9 || aside.magnitude < there.magnitude && Vector3.Angle(aside, there) < 6) continue;   // behind the player's back
                        int count = 0;
                        foreach (var p in way) if (Sees(eye, p)) count++;
                        // most of the car's way first; then her clear of the wall point, straight across, about 11 m
                        float score = count + (Vector3.Angle(her, there) > 12 ? 2 : 0) - Mathf.Abs(a) * .03f - Mathf.Abs(far - 11) * .2f;
                        if (score > most) { most = score; best = eye; chosen = a; seen = count; }
                    }
            Debug.Log($"CAMPAIGN rally camera {(float.IsNaN(chosen) ? "found no clear angle, straight across" : $"{chosen:0} degrees off straight across")}, {Flat(best - mid).magnitude:0.0} m out, sees {seen} of {way.Count} points of the way");
            return best;
        }

        const float WallWithin = 7;                                               // m from the wall: only that hit is the crash

        // Nobody is driving
        IEnumerator Crash(RallyCar rally)
        {
            var route = StoryRoute.LoadResource("Campaign/route_rally_crash");
            if (route == null || route.Count < 2) { Debug.LogError("CAMPAIGN no crash route"); yield break; }
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(route, 3.2f);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(route, 2);
            ClearRoad(route, rally);                                              // cars he left there, and what fell on the road
            ClearRoad((IEnumerable<Vector3>)route);
            CampaignCars.Put(rally, route[0], Quaternion.LookRotation(Flat(route[1] - route[0])).eulerAngles.y);
            yield return new WaitForFixedUpdate();
            Immune = true;
            bool hit = false;
            var drive = StoryDrive.Along(rally, route, 13, false);
            drive.StopOnImpact = drive.HandbrakeTurn = true;
            drive.ImpactAt = (Places.CrashWall, WallWithin);
            drive.OnImpact += what =>
            {
                float short_ = Flat(rally.transform.position - Places.CrashWall).magnitude;
                if (short_ < WallWithin) hit = true;
                else Debug.Log($"CAMPAIGN rally car touched {(what != null && what.collider ? what.collider.name : "something")} {short_:0.0} m short of the wall, and goes on");
            };
            mayor.Look(() => rally.transform.position + Vector3.up);
            // It stands still and only turns, slowly, a little way towards the car
            Vector3 seat = RallySeat(route);
            Vector3 middle = ((mayor.transform.position + Places.CrashWall) / 2 + Vector3.up - seat).normalized, view = middle;
            Vector3 Framed()
            {
                Vector3 car = (rally.transform.position + Vector3.up * .8f - seat).normalized;
                Vector3 want = Vector3.RotateTowards(middle, car, Mathf.Min(Vector3.Angle(middle, car) / 2, Lean) * Mathf.Deg2Rad, 0);
                view = Vector3.RotateTowards(view, want, PanRate * Mathf.Deg2Rad * Time.deltaTime, 0);
                return seat + view * 10;
            }
            scene.Look(seat, Framed);
            for (float until = Time.time + 26; !hit && !drive.Stuck && Time.time < until;) yield return null;
            Debug.Log($"CAMPAIGN rally car hit {hit}, {Flat(rally.transform.position - Places.CrashWall).magnitude:0.0} m from the wall point");
            // Whatever stopped it on the way, it ends with its nose in the wall
            if (!hit) CampaignCars.Put(rally, Places.CrashWall + Quaternion.Euler(0, 275.5f, 0) * Vector3.back * 2.4f, 275.5f);
            StoryStage.Sound("car-hop-curb", rally.transform.position);
            if (DustEmitter.Instance) DustEmitter.Instance.Explosion(Places.CrashWall, 2);
            drive.Wipers = true;
            yield return new WaitForSeconds(2.4f);
            scene.Stop();
            Immune = false;
            drive.Release();
            mayor.LookAtPlayer();
            mayor.Face(rally.transform.position);
        }
    }
}
