using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // Back to City Hall by road or by wire, the ribbon, the three screens, and camera 04
    public partial class Campaign
    {
        const float PropTower = 11.74f, PropDeck = 10.08f, HookAhead = .9f;       // m, as the tower is modelled: its hook, its deck, and how far in front of its middle the hook is
        const float GripOffsetY = .575f - .028f, Sag = 1;                         // m from cable to grip bar center; m in the middle of the cable
        const float LineSpeed = 38, SpeedsUp = 5.5f, Brakes = 5;                  // m/s; m/s^2; m/s^2
        const float CutFor = .8f, LookFor = 25;                                   // s on E; s he gets to find the camera

        FinaleFeeds feeds;
        FinaleBody body;
        bool stowed;

        // ---------------------------------------------------------------- His hands and his weapon, while the story needs them
        IEnumerator Stow()
        {
            if (stowed) yield break;
            stowed = true;
            you.Loadout.RestoreSelection(Weapon.Rockets, false);                  // the crowbar goes away by itself
            yield return null;
            yield return null;
            if (you.TryGetComponent(out Crowbar bar)) bar.enabled = false;
            you.Loadout.RestoreSelection(Weapon.Rockets, true);
        }

        void LetGo()
        {
            if (body) { body.Hands = null; if (body.TryGetComponent(out PlayerWalk walk)) walk.enabled = true; Destroy(body); }
            body = null;
            if (!stowed) return;
            stowed = false;
            if (you.TryGetComponent(out Crowbar bar)) bar.enabled = true;
            if (you.Loadout) you.Loadout.RestoreSelection(Weapon.Rockets, false);
        }

        // ---------------------------------------------------------------- Two ways back
        IEnumerator Back(RallyCar car)
        {
            yield return StoryTalk.Run("ribbon_leave");
            StartCoroutine(Leaves(car));
            var tower = Tower(out var trolley);
            Vector3 deck = tower.position + Vector3.up * PropDeck, foot = Places.Floor(tower.position - Way(TowerYaw) * 1.95f);
            Route = StoryRoute.LoadResource("Campaign/route_trashmore_to_cityhall");
            while (true)
            {
                yield return null;
                Marks.Clear();
                if (pickup && !Driving(pickup) && pickup.transform.position.y < Places.Lowest) CampaignCars.Put(pickup, HillPickup, HillPickupYaw);   // out of the river
                bool near = Off(MayorAtTable) < 320;
                if (near)
                {
                    home = Places.Floor(YouAtTable) + Vector3.up * .1f;
                    homeYaw = 232.6f;
                    if (mayorThere) Point(mayor.transform.position + Vector3.up * 2.1f, "THE MAYOR", true);
                    bool there = Off(MayorAtTable) < Talk && you.Position.y < 4;
                    if (there && mayorThere && you.Now == Player.State.OnFoot && !you.Dead) break;
                    Aim(StoryTalk.Aim("ribbon_leave"), you.Position.y > 10 && Off(Landing) < 40 ? "Jump down" : you.Now == Player.State.InCar && Off(MayorAtTable) < 25 ? "Get out" : null);
                    continue;
                }
                if (pickup && !Driving(pickup)) Point(pickup.transform.position + Vector3.up * 2.6f, "CITY PICKUP", true);
                Point(deck + Vector3.up * 3, "ZIP LINE", true);
                bool afoot = you.Now == Player.State.OnFoot && !you.Dead;
                bool atFoot = afoot && Flat(you.Position - foot).magnitude < 2.2f && you.Position.y < foot.y + 3;
                bool atHook = afoot && Off(tower.position) < 2.4f && you.Position.y > deck.y - 1;
                Aim(StoryTalk.Aim("ribbon_leave"), atFoot ? "Hold W + Space to climb" : atHook ? "Hold E  Hang on" : null);
                if (atHook && Use(you)) yield return ZipDown(trolley, deck.y);
            }
            Route = null;
            Marks.Clear();
            Aim(null);
        }

        // She drives off. Once she is out of sight she is there already
        IEnumerator Leaves(RallyCar car)
        {
            if (car)
            {
                mayor.Walk(2.8f, HillGun - Way(HillGunYaw) * RoundGun, HillGun + Way(182) * RoundGun, HillGun + Way(228) * RoundGun, HillGun + Way(275) * RoundGun, car.transform.position - car.transform.right * 1.7f);
                yield return Until(() => !mayor.Walking, 25);
                mayor.gameObject.SetActive(false);
                var way = StoryRoute.LoadResource("Campaign/route_trashmore_to_cityhall");
                if (way.Count > 8)
                {
                    ClearStreet(way, 3.6f);
                    ride = StoryDrive.Along(car, way, LeaveSpeed);
                    yield return Until(() => !car || !ride || ride.Stuck || ride.Arrived || Off(car.transform.position) > 160, 60);
                    if (ride) ride.Release();
                    if (car && you.Car != car) CampaignCars.Put(car, way[^1], Quaternion.LookRotation(Flat(way[^1] - way[^3])).eulerAngles.y);
                }
            }
            ride = null;
            if (!mayor) yield break;
            PlaceMayor(MayorAtTable, 52.6f);
            SetTable(false);
            mayorThere = true;
        }

        // The tower stands on a lattice of its own, so that its railings keep their size
        Transform Tower(out Transform trolley)
        {
            float raise = CableTop.y - TowerFoot.y - PropTower;
            Vector3 ground = Places.Floor(TowerFoot), stand = new(TowerFoot.x, TowerFoot.y + raise, TowerFoot.z);
            var turn = Quaternion.Euler(0, TowerYaw, 0);
            stand -= turn * Vector3.forward * HookAhead;                           // the hook goes where the line was measured from
            var tower = StoryStage.Prop("ZipTower", stand, TowerYaw, true).transform;
            var root = new GameObject("Tower legs").transform;
            StoryStage.Keep(root.gameObject);
            Material steel = blockMaterial(new Color(.49f, .52f, .55f)), yellow = blockMaterial(new Color(.95f, .72f, .05f));
            void Bar(Vector3 a, Vector3 b, float thick, Material ink) => Bare(Block(root, "Bar", (a + b) / 2, Quaternion.LookRotation(b - a, Mathf.Abs((b - a).normalized.y) > .9f ? turn * Vector3.forward : Vector3.up), new(thick, thick, Vector3.Distance(a, b)), ink));
            const int Levels = 5;
            Vector3 Corner(int i, float s)
            {
                float half = Mathf.Lerp(2.3f, 1.5f, s);
                Vector3 at = stand + turn * new Vector3(i is 1 or 2 ? half : -half, 0, i > 1 ? half : -half);
                at.y = Mathf.Lerp(ground.y - .4f, stand.y, s);
                return at;
            }
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Bar(Corner(i, 0), Corner(i, 1), .16f, steel);
                for (int k = 0; k < Levels; k++)
                {
                    float a = k / (float)Levels, b = (k + 1) / (float)Levels;
                    Bar(Corner(i, b), Corner(j, b), .08f, steel);
                    if (i == 0) continue;                                         // the ladder's side stays open
                    Bar(Corner(i, a), Corner(j, b), .05f, steel);
                    Bar(Corner(j, a), Corner(i, b), .05f, steel);
                }
            }
            foreach (float x in new[] { -.24f, .24f })
                Bar(stand + turn * new Vector3(x, ground.y - stand.y, -1.57f), stand + turn * new Vector3(x, 0, -1.57f), .05f, yellow);
            for (float y = ground.y + .3f; y < stand.y; y += .3f)
                Bar(new Vector3(stand.x, y, stand.z) + turn * new Vector3(-.24f, 0, -1.57f), new Vector3(stand.x, y, stand.z) + turn * new Vector3(.24f, 0, -1.57f), .03f, steel);
            var core = new GameObject("Tower core").AddComponent<BoxCollider>();
            core.transform.SetParent(root, true);
            core.transform.SetPositionAndRotation(new Vector3(stand.x, (ground.y + stand.y) / 2, stand.z), turn);
            core.size = new Vector3(2.6f, stand.y - ground.y, 2.6f);

            // The ladder's side, from the ground to the deck: the wall he climbs. As wide as the deck, or beside the ladder he ends up under it
            float up = stand.y + PropDeck;
            var face = new GameObject("Tower ladder").AddComponent<BoxCollider>();
            face.transform.SetParent(root, true);
            face.transform.SetPositionAndRotation(new Vector3(stand.x, (ground.y + up) / 2, stand.z) - turn * Vector3.forward * 1.45f, turn);
            face.size = new Vector3(3, up - ground.y, .3f);

            // The cable, and the post on City Hall's terrace that carries its other end
            Bare(Block(root, "Cable post", new Vector3(CableEnd.x, (CableEnd.y + Landing.y) / 2, CableEnd.z), turn, new(.16f, CableEnd.y - Landing.y, .16f), steel));
            var line = new GameObject("Cable").AddComponent<LineRenderer>();
            line.transform.SetParent(root, true);
            line.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            line.startColor = line.endColor = new Color(.1f, .11f, .12f);
            line.widthMultiplier = .05f;
            line.positionCount = 60;
            for (int i = 0; i < 60; i++) line.SetPosition(i, OnCable(i / 59f));
            trolley = StoryStage.Prop("ZipTrolley", OnCable(0) - Vector3.up * .575f, TowerYaw, true).transform;
            foreach (var c in trolley.GetComponentsInChildren<Collider>()) Destroy(c);
            Physics.SyncTransforms();
            return tower;
        }

        static Vector3 OnCable(float share) => Vector3.Lerp(CableTop, CableEnd, share) + Vector3.down * (4 * Sag * share * (1 - share));

        /// <summary>He is still where the story put him, and nothing has knocked him off.</summary>
        bool Holding => body && you.Now == Player.State.OnFoot && !you.Dead && !you.Flying;

        // Two and a half kilometres, over the rooftops
        IEnumerator ZipDown(Transform trolley, float deck)
        {
            yield return Stow();
            if (you.Now != Player.State.OnFoot || !trolley) { LetGo(); yield break; }
            body = FinaleBody.On(you, true);
            var at = you.transform;
            var turn = Quaternion.LookRotation(CableEnd - CableTop);
            var upright = Quaternion.Euler(0, turn.eulerAngles.y, 0);
            body.Now = FinaleBody.Legs.Hang;
            float hang = body.ReachHeight > .5f ? body.ReachHeight : 1.79f;
            body.GripBar = true;
            body.Hands = () => (trolley.position + upright * new Vector3(-.21f, .028f, 0), trolley.position + upright * new Vector3(.21f, .028f, 0));
            you.GetComponent<PlayerCamera>().Face(upright.eulerAngles.y);
            var hum = StoryStage.Loop(trolley.gameObject, "zipline-loop", 0, 20);
            float whole = Vector3.Distance(CableTop, CableEnd), end = whole - 1.6f, s = 0, v = 0;
            Vector3 from = at.position;
            float lift = 0;
            bool released = false;
            for (float t = 0; s < end - .05f && t < 180 && Holding; t += Time.deltaTime)
            {
                if (t > .25f && !GameMenu.Open && !GameHUD.BlocksGameplay && !Use(you)) { released = true; break; }
                Aim(StoryTalk.Aim("ribbon_leave"), "Hold E to hang on");
                float dt = Mathf.Min(Time.deltaTime, .1f);
                v = Mathf.Min(Mathf.Min(v + SpeedsUp * dt, LineSpeed), Mathf.Sqrt(2 * Brakes * Mathf.Max(0, end - s)) + .4f);
                if (t < .7f) v = 0;                                               // takes hold first
                s = Mathf.Min(end, s + v * dt);
                Vector3 hook = OnCable(s / whole);
                float swing = Mathf.Sin(t * 1.7f) * 2.5f;
                trolley.SetPositionAndRotation(hook - Vector3.up * .575f, upright * Quaternion.Euler(0, 180, 0));
                lift = Mathf.SmoothStep(0, 1, (s - .7f) / 2.6f);                  // off the edge of the deck, then his weight comes on
                Quaternion bodyRot = upright * Quaternion.Euler(-v * .25f, 0, swing);
                Vector3 bar = hook - Vector3.up * GripOffsetY;
                Vector3 feet = bar - bodyRot * (Vector3.up * hang);
                feet.y = Mathf.Lerp(Mathf.Max(deck + .05f, feet.y), feet.y, lift);
                at.SetPositionAndRotation(Vector3.Lerp(from, feet, Mathf.Clamp01(t / .5f)), bodyRot);
                if (hum) { hum.volume = Mathf.Clamp01(v / LineSpeed) * .7f; hum.pitch = .6f + .55f * v / LineSpeed; }
                yield return null;
            }
            if (hum) hum.Stop();
            if (released)
            {
                Vector3 seg = OnCable(Mathf.Min(1f, (s + 1f) / whole)) - OnCable(s / whole);
                Vector3 dropVel = seg.sqrMagnitude > 1e-6f ? seg.normalized * Mathf.Min(v, 18f) : Vector3.zero;
                at.rotation = upright;
                LetGo();
                you.GetComponent<PlayerWalk>().Place(at.position, dropVel);
                trolley.SetPositionAndRotation(OnCable(0) - Vector3.up * .575f, Quaternion.Euler(0, TowerYaw, 0));
                Aim(StoryTalk.Aim("ribbon_leave"));
                yield break;
            }
            bool still = Holding;
            if (still)
            {
                StoryStage.Sound("zipline-stop", trolley.position);
                Vector3 high = at.position, low = Places.Floor(Landing).y > Landing.y - 1 ? Places.Floor(Landing) : Landing;
                low = new Vector3(high.x, low.y + .06f, high.z);
                body.GripBar = false;
                body.Hands = null;
                for (float t = 0; t < 1 && Holding; t += Time.deltaTime / .9f)
                {
                    body.Now = t > .6f ? FinaleBody.Legs.Straight : FinaleBody.Legs.Hang;
                    at.SetPositionAndRotation(Vector3.Lerp(high, low, t * t), upright);
                    yield return null;
                }
                still = Holding;
                if (still) you.GetComponent<PlayerWalk>().Place(low, Vector3.zero, low);
                LetGo();
            }
            LetGo();
            if (!still) yield break;
            home = Places.Floor(YouAtTable) + Vector3.up * .1f;
            homeYaw = 232.6f;
        }

        // ---------------------------------------------------------------- The ribbon
        Transform table;

        /// <summary>The folding table with its ribbon, or, in a new try, with what is left of it and the screens lit.</summary>
        void SetTable(bool cut)
        {
            table = StoryStage.Prop("RibbonTable", Table, 232.6f).transform;      // modelled with its front at the back: so its screens and button face the street
            feeds = table.gameObject.AddComponent<FinaleFeeds>();
            Vector3 penford = Places.Floor(new Vector3(190, 0, -930)), lot = Places.Church;
            feeds.Aim(0, penford + new Vector3(70, 34, -52), penford + Vector3.up * 5, 40);
            feeds.Aim(1, lot + Way(232.6f) * 62 + Way(142.6f) * 34 + Vector3.up * 40, lot + Vector3.up * 14, 46);
            feeds.Aim(2, Places.Clarion + new Vector3(72, 34, 50), Places.Clarion + Vector3.up * 5, 40);
            if (!cut) return;
            foreach (var name in new[] { "Ribbon_L", "Ribbon_R" }) if (StoryStage.Find(table, name) is { } half) half.gameObject.SetActive(false);
            for (int i = 0; i < 3; i++) feeds.Light(i);
        }

        IEnumerator Ribbon()
        {
            if (!table) SetTable(false);
            BuildCenters();
            mayor.Face(you.Position);
            mayor.LookAtPlayer();
            mayor.Now = StoryPerson.Pose.Hold;
            var scissors = StoryStage.Prop("GiantScissors", mayor.Head, 0, true);
            mayor.Give(scissors, new Vector3(-.12f, -.42f, .14f), Vector3.zero);
            yield return StoryTalk.Run("ribbon", 1, 1);
            yield return Stow();

            // Into his hands, points ahead and the blades one over the other
            body = FinaleBody.On(you, false);
            var at = you.transform;
            Pick();
            mayor.Now = StoryPerson.Pose.Stand;
            scissors.transform.SetParent(at, true);
            scissors.transform.localPosition = new Vector3(0, .9f, .3f);
            scissors.transform.rotation = Quaternion.LookRotation(at.right, at.forward);
            body.Hands = () => (at.TransformPoint(-.02f, .8f, .46f), at.TransformPoint(.02f, 1.02f, .46f));
            float held = 0;
            while (held < CutFor)
            {
                yield return null;
                Marks.Clear();
                bool near = !you.Dead && you.Now == Player.State.OnFoot && Off(Table) < 2.6f;
                held = near && Use(you) ? held + Time.deltaTime : 0;
                Aim(StoryTalk.Aim("ribbon"), near ? "Hold E" : null);
                if (!near) Point(table.position + Vector3.up * 1.6f, "RIBBON", true);
            }
            Marks.Clear();
            Aim(null);
            StandAt(YouAtTable, 232.6f);
            Vector3 along = Way(322.6f), out_ = Way(52.6f);
            Shot(table.position + along * 2.5f + out_ * 1.5f + Vector3.up * 1.75f, () => table.position + out_ * .45f + Vector3.up * .85f);
            yield return new WaitForSeconds(.5f);
            yield return Close(scissors.transform);
            StoryStage.Sound("scissors-snip", table.position + Vector3.up);
            foreach (var name in new[] { "Ribbon_L", "Ribbon_R" }) if (StoryStage.Find(table, name) is { } half) StartCoroutine(Drop(half));
            StoryStage.Sound("ribbon-nothing", table.position + Vector3.up);
            yield return new WaitForSeconds(.5f);
            yield return new WaitForSeconds(2);                                   // nothing at all

            // She leans past him and comically slams the button twice
            Shot(table.position + along * 2.2f + out_ * 1.35f + Vector3.up * 1.65f, () => table.position + out_ * .2f + Vector3.up * 1.05f, 44);
            mayor.Look(() => table.position + out_ * .19f + Vector3.up * .8f);
            mayor.Now = StoryPerson.Pose.WindUp;
            yield return new WaitForSeconds(.65f);
            mayor.Now = StoryPerson.Pose.Slam;
            yield return new WaitForSeconds(.26f);
            StoryStage.Sound("button-press", table.position + Vector3.up);
            var button = StoryStage.Find(table, "Button_StartAll");
            if (button) button.position += Vector3.down * .018f;
            mayor.Now = StoryPerson.Pose.WindUp;
            yield return new WaitForSeconds(.18f);
            mayor.Now = StoryPerson.Pose.Slam;
            yield return new WaitForSeconds(.16f);
            StoryStage.Sound("button-press", table.position + Vector3.up);
            if (button) button.position += Vector3.down * .006f;
            yield return new WaitForSeconds(.25f);
            scissors.SetActive(false);
            if (body) { body.Hands = null; if (body.TryGetComponent(out PlayerWalk walk)) walk.enabled = true; Destroy(body); }
            body = null;
            Unseen(true);                                                         // no hand and no weapon across the screens
            Shot(table.position + out_ * 1.35f + Vector3.up * 1.42f, () => table.position - out_ * .19f + Vector3.up * .97f, 52);
            yield return new WaitForSeconds(.9f);
            mayor.Now = StoryPerson.Pose.Stand;
            for (int i = 0; i < 3; i++)
            {
                StoryStage.Sound($"screen-on-{i + 1}", table.position + Vector3.up);
                feeds.Light(i);
                yield return new WaitForSeconds(1.2f);
            }
            yield return new WaitForSeconds(2);
            Destroy(scissors);
            mayor.LookAtPlayer();
            Cut();
            Unseen(false);
            LetGo();
        }

        // Each blade was modelled thirteen degrees open
        static IEnumerator Close(Transform scissors)
        {
            const float Open = 13, For = .3f;
            var blades = new List<(Transform t, Quaternion open, Quaternion shut)>();
            foreach (var name in new[] { "Blade_A", "Blade_B" })
            {
                var t = StoryStage.Find(scissors, name);
                if (!t || !t.TryGetComponent(out MeshFilter shape)) continue;
                float side = Mathf.Sign(Vector3.Dot(t.TransformPoint(shape.sharedMesh.bounds.center) - t.position, scissors.right));
                Vector3 tip = scissors.up * Mathf.Cos(Open * Mathf.Deg2Rad) + scissors.right * (side * Mathf.Sin(Open * Mathf.Deg2Rad));
                blades.Add((t, t.rotation, Quaternion.FromToRotation(tip, scissors.up) * t.rotation));
            }
            for (float t = 0; t < 1; t += Time.deltaTime / For)
            {
                foreach (var b in blades) if (b.t) b.t.rotation = Quaternion.Slerp(b.open, b.shut, t);
                yield return null;
            }
        }

        // It hangs from its stand
        static IEnumerator Drop(Transform half)
        {
            if (!half.TryGetComponent(out MeshFilter shape)) yield break;
            Vector3 arm = half.TransformPoint(shape.sharedMesh.bounds.center) - half.position;
            Quaternion was = half.rotation, down = Quaternion.FromToRotation(arm, Vector3.down) * was;
            for (float t = 0; t < .7f && half; t += Time.deltaTime)
            {
                float s = Mathf.Clamp01(t / .42f);
                half.rotation = Quaternion.SlerpUnclamped(was, down, s * s * .97f + Mathf.Sin(Mathf.Clamp01((t - .42f) / .28f) * Mathf.PI) * -.09f);
                yield return null;
            }
        }

        // ---------------------------------------------------------------- Camera 04
        /// <summary>Close to its lens, from the air in front of the wall.</summary>
        void LensShot(StoryCamera cam) => Shot(cam.Eye + Way(52.6f) * 3 - Vector3.up * .7f, () => cam.Eye, 32);

        IEnumerator CameraFour()
        {
            StandHome(YouAtTable, 232.6f);
            var cam = cameras[3];
            if (cam)
            {
                cam.Watch(() => you.Position + Vector3.up * 1.5f);
                float seen = 0;
                for (float t = 0; seen < .5f && t < LookFor; t += Time.deltaTime)
                {
                    yield return null;
                    Marks.Clear();
                    Aim(StoryTalk.Aim("cam04_criminal"));
                    Point(cam.Eye + Vector3.up * .6f, "CAMERA 04", true);
                    var eye = you.fly.transform;
                    seen = !you.Dead && Vector3.Angle(eye.forward, cam.Eye - eye.position) < 14 ? seen + Time.deltaTime : 0;
                }
                Marks.Clear();
                Aim(null);
                LensShot(cam);
                yield return new WaitForSeconds(.9f);
                cam.Blink(2);
                yield return new WaitForSeconds(1.3f);
            }
            else Debug.LogError("CAMPAIGN no camera 04");
            Marks.Clear();
            Aim(null);
            yield return StoryTalk.Run("cam04_criminal", 1, 2);
            StoryStage.Sound("scanner-alert");
            yield return new WaitForSeconds(1);

            // All five turn away from him
            Vector3 lot = Places.Church + Vector3.up * 14;
            foreach (var c in cameras) if (c) c.Watch(() => lot);
            Shot(new Vector3(-133, 19.4f, 65.5f), () => new Vector3(-131.8f, 16.4f, 59), 50);
            yield return new WaitForSeconds(1.6f);
            Shot(YouAtTable + Way(52.6f) * 14 + Way(322.6f) * 6 + Vector3.up * 5, () => new Vector3(-130, 9, 58), 60);
            yield return new WaitForSeconds(1.6f);
        }

        void StandHome(Vector3 at, float yaw) { home = Places.Floor(at) + Vector3.up * .1f; homeYaw = yaw; }
    }
}
