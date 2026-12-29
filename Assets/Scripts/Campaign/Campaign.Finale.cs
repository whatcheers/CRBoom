using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // From Mercy to the end: the ride with the Mayor, the cannon, the ribbon, CamBot, and the bench by the river.
    // This part is the way from one to the next, the ride and the cannon. Campaign.Ribbon.cs has City Hall, Campaign.CamBot.cs the rest.
    public partial class Campaign
    {
        // Measured in downtown-walk/fixes_staging/cambot_draft1, cityhall and greenesquare
        static readonly Vector3 MercyCar = new(1128.57f, 4.99f, 162.97f), HillCar = new(1526.82f, 65.56f, -1743.21f), HillGun = new(1544, 66.67f, -1756),
            HillPickup = new(1549.5f, 65.87f, -1739.5f), TowerFoot = new(1558.7f, 65.11f, -1742.44f), CableTop = new(1558.7f, 91.11f, -1742.44f), CableEnd = new(-144.33f, 22.5f, 74.24f), Landing = new(-144.33f, 15.9f, 74.24f),
            Table = new(-125.88f, .25f, 59.65f), MayorAtTable = new(-126.67f, .32f, 59.04f), YouAtTable = new(-124.77f, .2f, 60.5f);
        const float MercyCarYaw = 145.2f, HillCarYaw = 169.2f, HillGunYaw = 317.9f, HillPickupYaw = 280, TowerYaw = 317.3f;
        static readonly Vector3[] Cautions = { new(1539.5f, 66.2f, -1760), new(1548.5f, 66.13f, -1752) };

        const float RideSpeed = 36, LeaveSpeed = 15;                              // m/s
        const float CyclistAhead = 130, BoardWithin = 12;                         // m, room to come down to his speed; how far from the curb her car may be pushed
        const float HillSeen = 2700;                                              // m along: the hill is just right of her nose, 600 m off, and in sight
        internal const float RoundGun = 8.6f, BehindGun = 6.2f;                    // m from the cannon she walks round it, and stands behind it
        const float LeavesWithout = 40, HillThere = 25, OutOfSight = 160;         // m from her car; m from her spot on the hill; m
        const int WhyLines = 7;                                                   // of ride_why
        const float EndWithin = 4, EndSlow = 2, RideAtMost = 360;                 // m; m/s; s, then she is taken to be there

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
        static bool atCannon, ribbonCut;                                          // where a new try of this mission starts, before the fight is saved

        FinaleView view;
        bool gunReady, touring, toured, mayorThere;
        bool ownWay;                                                              // he drove himself to the hill
        Material usualSky, hazeSky;                                               // the city's sky, and the ending's copy of it
        StoryDrive ride;
        List<Vector3> rideWay;
        StoryCyclist cyclist;
        RallyCar rideCar;
        RallyCar pickup;                                                          // the city's, on the hill
        readonly List<GameObject> loose = new();                                  // made for the story, but not standing on its stage

        /// <summary>The story's last words are up.</summary>
        public static bool Accomplished { get; private set; }
        /// <summary>When they came up, in unscaled seconds.</summary>
        internal static float AccomplishedAt { get; private set; }
        /// <summary>True while the player can press Enter to skip the Mayor's drive.</summary>
        public static bool Skippable { get; private set; }
        internal static bool SkipDriveRequest;

        internal static bool GunOpen => !Active || Now == Mission.Demonstration && me.gunReady && !CamBotRaid.Active;
        internal static bool GunAllows(Vector3 at) => !Active || Flat(at - Places.Clarion).magnitude < Places.ClarionReach;

        /// <summary>Whatever this mission was in the middle of. Called by CleanUp, also when the city itself has gone.</summary>
        void LeaveFinale()
        {
            SkyBack();
            CamBotRaid.StoryWay = null;
            Unseen(false);
            Accomplished = gunReady = touring = toured = mayorThere = ownWay = false;
            Skippable = SkipDriveRequest = false;
            treeSafe = false;
            seasonsTree = null;
            treePieces = 0;
            ride = null;
            rideWay = null;
            cyclist = null;
            pickup = null;
            view = null;
            feeds = null;
            site = null;
            table = null;
            risen = false;
            risenBy = 0;
            foreach (var x in loose)
            {
                if (!x) continue;
                if (you && x.TryGetComponent(out RallyCar car))
                {
                    // RemoveCar only forgets it: he must be out before it goes
                    if (you.Car == car && you.Now == Player.State.InCar) { if (you.IsPassenger) you.LeavePassenger(); else you.Eject(Vector3.zero); }
                    you.RemoveCar(car);
                }
                Destroy(x);
            }
            loose.Clear();
            others = null;
            if (!you) { stowed = false; body = null; return; }
            bool held = body;
            LetGo();
            if (held) you.Respawn(home, homeYaw);                                 // off the ladder, the line or the bench
        }

        void SkyBack()
        {
            if (!hazeSky) return;
            if (RenderSettings.skybox == hazeSky) RenderSettings.skybox = usualSky;
            Destroy(hazeSky);
            hazeSky = usualSky = null;
        }

        IEnumerator Demonstration()
        {
            view = FinaleView.Make();
            BombJeep.Supply(true);                                                // for the fight; the ambulance mission has none any more
            if (!mayor) mayor = StoryPerson.Spawn("Mayor", "The Mayor", Places.Floor(Places.MayorFront), Places.CityJeepYaw);
            if (!mayor) { Debug.LogError("CAMPAIGN the last mission needs the Mayor"); Leave(); yield break; }
            if (At(Act.River))
            {
                yield return Cleared();
                StandAt(BenchAt + Way(BenchYaw + 90) * 2.2f - Way(BenchYaw) * .9f, BenchYaw + 90);
                yield return Bench();
                Leave();
                yield break;
            }
            if (At(Act.Fight)) BeforeTheFight();
            if (prepared != null) { BringBack(); StartCoroutine(Cleared()); yield return Fight(); yield break; }

            Immune = true;                                                        // until CamBot has set off
            if (FlockCameras.Instance) FlockCameras.Instance.RemoveExtra();       // the last of the drive's
            if (!ribbonCut)
            {
                RallyCar car = MayorsCar();
                if (At(Act.Ribbon))
                {
                    yield return Cleared();
                    StandAt(YouAtTable, 232.6f);
                    PlaceMayor(MayorAtTable, 52.6f);
                }
                else
                {
                    if (At(Act.WayBack)) { yield return Cleared(); AfterTheShot(car); }
                    else
                    {
                        if (!atCannon) yield return Ride(car);
                        atCannon = true;
                        yield return Cannon(car);
                    }
                    yield return Back(car);
                }
                yield return Ribbon();
                ribbonCut = true;
            }
            else
            {
                StandAt(YouAtTable, 232.6f);
                SetTable(true);
                yield return Cleared();
                PlaceMayor(MayorAtTable, 52.6f);
            }
            yield return CameraFour();
            yield return Risen();
            yield return Discrepancy();
            Cut();
            var bot = CamBotRaid.Bot;
            float toHim = bot ? Quaternion.LookRotation(Flat(bot.Position - YouAtTable)).eulerAngles.y : 52.6f;
            StandAt(YouAtTable, toHim);                                           // facing him
            if (you.TryGetComponent(out PlayerCamera over)) over.Pitch = -12;
            if (bot)                                                              // the roofs hide him from the street: one look over them first
            {
                Shot(YouAtTable - Way(toHim) * 8 + Vector3.up * 48, () => bot ? bot.Position + Vector3.up * 52 : YouAtTable, 30);
                yield return new WaitForSeconds(2.5f);
                Cut();
            }
            Immune = false;
            yield return Fight();
        }

        // ---------------------------------------------------------------- Shared by its scenes
        static Vector3 Way(float yaw) => Quaternion.Euler(0, yaw, 0) * Vector3.forward;

        /// <summary>On his feet here, and back here if he dies.</summary>
        void StandAt(Vector3 at, float yaw)
        {
            home = Places.Floor(at) + Vector3.up * .1f;
            homeYaw = yaw;
            you.Respawn(home, yaw);
        }

        void PlaceMayor(Vector3 at, float yaw)
        {
            if (!mayor) return;
            mayor.gameObject.SetActive(true);
            mayor.WalkTo();
            mayor.Now = StoryPerson.Pose.Stand;
            mayor.transform.SetPositionAndRotation(Places.Floor(at), Quaternion.Euler(0, yaw, 0));
            mayor.Face(yaw);
            mayor.LookAtPlayer();
        }

        /// <summary>Into a shot, through this lens.</summary>
        void Shot(Vector3 eye, System.Func<Vector3> at, float? fov = null) { view.Fov = fov; scene.Look(eye, at); }

        void Shot(System.Func<Vector3> eye, System.Func<Vector3> at, float? fov = null) { view.Fov = fov; scene.Look(eye, at); }

        /// <summary>The camera is his again.</summary>
        void Cut() { if (view) { view.Fov = null; view.Clear = false; } scene.Stop(); }

        IEnumerator Black(bool on)
        {
            view.Black(on);
            for (float until = Time.unscaledTime + 3; view && !view.Settled && Time.unscaledTime < until;) yield return null;
        }

        static IEnumerator Until(System.Func<bool> done, float atMost)
        {
            for (float t = 0; !done() && t < atMost; t += Time.deltaTime) yield return null;
        }

        static bool Use(Player who) => !GameMenu.Open && (Input.GetKey(KeyCode.E) || who.Command.Use);

        // His own body and the hill's signs, out of a picture and back into it
        readonly List<Renderer> unseen = new();

        void Unseen(bool on)
        {
            foreach (var r in unseen) if (r) r.forceRenderingOff = false;
            unseen.Clear();
            if (!on) return;
            if (you) unseen.AddRange(you.GetComponentsInChildren<Renderer>(true));
            foreach (var t in FindObjectsByType<Transform>())                     // our two signs, and the cannon's own two and its shed
                if (t.name is "Caution signs" or "Warning" or "Ammunition bunker") unseen.AddRange(t.GetComponentsInChildren<Renderer>());
            foreach (var r in unseen) r.forceRenderingOff = true;
        }

        // The Mayor's Audi Sport quattro S1 E2
        RallyCar MayorsCar()
        {
            var controls = you.AllCars?.FirstOrDefault(c => c && c.controls)?.controls
                           ?? Resources.Load<RbrControlsConfig>("RbrControls");
            var car = AudiE2.Spawn(MercyCar, Quaternion.Euler(0, MercyCarYaw, 0), controls);
            if (!car) { Debug.LogError("CAMPAIGN no Audi E2 for the Mayor"); return null; }
            car.occupied = car.playerControl = false;
            you.AddCar(car);
            loose.Add(car.gameObject);
            return car;
        }

        static float Length(IReadOnlyList<Vector3> way)
        {
            float sum = 0;
            for (int i = 1; i < way.Count; i++) sum += Flat(way[i] - way[i - 1]).magnitude;
            return sum;
        }

        // The rest of a way from this many metres before its end
        // How far along the way this spot is
        static float Reached(IReadOnlyList<Vector3> way, Vector3 spot)
        {
            float gone = 0, best = float.MaxValue, along = 0;
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 a = Flat(way[i - 1]), d = Flat(way[i]) - a;
                float t = d.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(Flat(spot) - a, d) / d.sqrMagnitude) : 0;
                float off = (a + d * t - Flat(spot)).sqrMagnitude;
                if (off < best) { best = off; along = gone + d.magnitude * t; }
                gone += d.magnitude;
            }
            return along;
        }

        static List<Vector3> Last(List<Vector3> way, float metres)
        {
            int i = way.Count - 1;
            for (float sum = 0; i > 0 && sum < metres; i--) sum += Flat(way[i] - way[i - 1]).magnitude;
            return way.Skip(Mathf.Min(i, way.Count - 2)).ToList();
        }

        // At the head of a way, already rolling. The way's own height says which deck of a crossing it is on
        static void SetOn(RallyCar car, List<Vector3> way, float speed)
        {
            Vector3 at = way[0], ahead = Flat(way[1] - way[0]).normalized;
            if (ahead == Vector3.zero) ahead = Vector3.forward;
            CampaignCars.Put(car, at, Quaternion.LookRotation(ahead).eulerAngles.y);
            var frame = car.GetComponent<Rigidbody>();
            if (Mathf.Abs(car.transform.position.y - at.y) > 2.5f)
                car.transform.position = frame.position = at + Vector3.up * (RallyCarSpawner.RideHeight + .3f);
            frame.linearVelocity = ahead * speed;
        }

        static void ClearStreet(IReadOnlyList<Vector3> way, float within)
        {
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, within);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(way, 2);
        }

        // ---------------------------------------------------------------- She shows you something
        IEnumerator Ride(RallyCar car)
        {
            yield return Black(true);
            var way = StoryRoute.LoadResource("Campaign/route_mercy_to_trashmore");
            bool drivable = car && way.Count > 8;
            if (!drivable) Debug.LogError("CAMPAIGN no way to Mount Trashmore");
            if (you.Now == Player.State.InCar) you.Eject(Vector3.zero);
            // Fresh from a checkpoint he is at the other end of the city
            if (Off(MercyCar) > 60 || you.Now != Player.State.OnFoot) StandAt(MercyCar - Way(MercyCarYaw) * 6, MercyCarYaw);
            else { home = Places.Floor(MercyCar - Way(MercyCarYaw) * 6) + Vector3.up * .1f; homeYaw = MercyCarYaw; }
            if (drivable)
            {
                ClearStreet(way, 6.5f);                                           // she uses all of the road
                Spare(car);
            }
            yield return ClarionSite.Build();                                     // big, and best loaded while the screen is black
            if (car) yield return Arrives(car);
            PlaceMayor(Places.Beside(MercyCar, MercyCarYaw, 1.75f), MercyCarYaw + 60);
            if (drivable) { ride = Her(car, way); ride.Stop(); }
            yield return Black(false);
            if (ride) ride.Honk();

            yield return ToMayor("Talk to the Mayor");
            yield return StoryTalk.Run("mayor_pickup", 1, 1);
            var tablet = StoryStage.Prop("Tablet", mayor.Head, 0, true);
            foreach (var r in tablet.GetComponentsInChildren<MeshRenderer>())
                foreach (var m in r.materials)
                    if (m.name.StartsWith("TabletScreen")) { m.color = Color.white; m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.white * .8f); }   // a blank page
            mayor.Give(tablet, new Vector3(-.12f, .05f, .12f), new Vector3(20, 180, 0));   // its screen towards him
            mayor.Now = StoryPerson.Pose.Hold;
            yield return StoryTalk.Run("mayor_pickup", 2, 2);
            Destroy(tablet);
            mayor.Now = StoryPerson.Pose.Stand;
            yield return StoryTalk.Run("mayor_pickup", 3, 4);

            if (drivable)
            {
                // Round the front and in behind the wheel, while he takes the other seat
                car.passengerInvite = true;
                Vector3 At(float right, float ahead) => Places.Beside(MercyCar, MercyCarYaw, right) + Way(MercyCarYaw) * ahead;
                mayor.Walk(2.2f, At(1.5f, 2.7f), At(-1.4f, 2.7f), At(-1.4f, .2f));
                bool alone = false;
                while (!(you.IsPassenger && you.Car == car))
                {
                    yield return null;
                    var at = car.transform.position;                              // shot away, on its roof or in the river: nobody could board it
                    if (!Driving(car) && (at.y < Places.Lowest || car.transform.up.y < .35f || Flat(at - MercyCar).magnitude > BoardWithin))
                    {
                        Debug.Log("CAMPAIGN the Mayor's car goes back to the curb");
                        ride.Release();
                        CampaignCars.Put(car, MercyCar, MercyCarYaw);
                        ride = Her(car, way);
                        ride.Stop();
                        car.passengerInvite = true;
                    }
                    // From the curb, not from her car: that may have been knocked away from him
                    alone = !you.IsPassenger && (you.Now == Player.State.InCar && you.Car != car || Off(MercyCar) > LeavesWithout);
                    if (alone) break;                                             // he has made his choice
                    if (!mayor.Walking) mayor.gameObject.SetActive(false);
                    Marks.Clear();
                    Aim(StoryTalk.Aim("mayor_pickup"));
                    Point(car.transform.position + Vector3.up * 2, "THE MAYOR", true);
                    Point(HillCar + Vector3.up * 3, "MOUNT TRASHMORE", true);
                }
                car.passengerInvite = false;
                Marks.Clear();
                if (alone) yield return OnHisOwn(car, way);
                else
                {
                    mayor.gameObject.SetActive(false);
                    yield return new WaitForSeconds(.6f);
                    yield return Drive(car, way);
                }
            }
            else
            {
                // No car or no road: the tour is still given, and he gets there
                yield return Black(true);
                yield return StoryTalk.Run("hill_tour");
            }
            Aim(null);
        }

        static readonly Vector3 Roundabout = new(1188, 4.72f, 120.6f);
        const float RoundLaps = 25.8f, LapSpeed = 15, ComesAt = 24, ArrivesWithin = 75;   // m; m/s; m/s; s

        // In on Mount Vernon Road, three times round the roundabout with the tail out, and round the last corner on the handbrake
        IEnumerator Arrives(RallyCar car)
        {
            var way = StoryRoute.LoadResource("Campaign/route_mayor_arrival");
            if (way.Count < 20) { Debug.LogError("CAMPAIGN no way in for the Mayor"); CampaignCars.Put(car, MercyCar, MercyCarYaw); yield break; }
            way = way.SkipWhile(p => p.x > 1352).ToList();
            ClearStreet(way, 5);
            if (mayor) mayor.gameObject.SetActive(false);                         // she is at the wheel
            bool wasImmune = Immune;
            Immune = true;                                                        // he only watches, and stands where she comes in
            SetOn(car, way, 16);
            var drive = StoryDrive.Along(car, way, ComesAt);
            drive.Drift = (Roundabout, RoundLaps + 2.6f, 32, LapSpeed);
            drive.SpinStop = (15, -156);                                          // she comes in the wrong way round for the curb
            drive.Rally = true;
            Vector3 toRound = Flat(Roundabout - you.Position);
            if (toRound.sqrMagnitude < .01f) toRound = Vector3.right;
            toRound.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toRound);
            you.transform.rotation = Quaternion.Euler(0, Quaternion.LookRotation(toRound).eulerAngles.y, 0);
            you.GetComponent<PlayerWalk>()?.PoseStanding();
            var anim = you.GetComponent<Animator>();
            Transform headBone = anim ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            Vector3 Head() => headBone ? headBone.position + Vector3.up * .06f : you.Position + Vector3.up * 1.56f;
            Vector3 last = way[0];
            Vector3 Car() => car ? last = car.transform.position + Vector3.up * .8f : last;
            Vector3 goes = Vector3.right;                                         // which way she goes, for the view from behind
            Vector3 Goes() { var v = car ? Flat(car.GetComponent<Rigidbody>().linearVelocity) : default; if (v.magnitude > 2) goes = v.normalized; return goes; }
            Shot(Places.Floor(new Vector3(1243, 6, 121)) + Vector3.up * 1.6f, Car, 38);
            yield return Black(false);
            drive.Honk();
            int first = way.FindIndex(p => Flat(p - Roundabout).magnitude < RoundLaps + .7f);
            float lap = 2 * Mathf.PI * RoundLaps, t = 0, began = first < 1 ? 0 : Length(way.Take(first + 1).ToList()), reactStart = 0;   // m along where the laps begin
            int shot = 0;
            for (; t < ArrivesWithin && car && !drive.Arrived && !drive.Stuck; t += Time.deltaTime)
            {
                float laps = (drive.Gone - began) / lap;
                int now = laps < .12f ? 0 : laps < 1.1f ? 1 : laps < 1.5f ? 2 : laps < 1.85f ? 3 : laps < 2.25f ? 4 : laps < 2.9f ? 5 : 6;
                if (now != shot)
                {
                    shot = now;
                    if (shot == 1) Shot(Places.Floor(Roundabout) + new Vector3(-5, 8, -5), Car, 50);          // from the middle of it
                    else if (shot == 2 || shot == 5) Shot(() => Car() - Goes() * 7.5f + Vector3.up * 1.6f, () => Car() + Goes() * 3, 60);
                    else if (shot == 3)
                    {
                        reactStart = t;
                        Shot(() => Head() + toRound * 6.5f + side * .9f + Vector3.up * .35f, Head, 46);       // fast cut back to him watching
                    }
                    else if (shot == 4) Shot(() => Head() + you.transform.forward * 1.15f + Vector3.up * .02f, () => Head() + Vector3.up * .02f, 26);   // deadpan face close-up
                    else Shot(Places.Floor(new Vector3(1134, 6, 150)) + Vector3.up * 1.6f, Car, 34);          // and beside the way in
                    if (shot != 3 && shot != 4) drive.Honk();
                }
                if (shot == 3 && view) view.Fov = Mathf.Lerp(46f, 22f, Mathf.SmoothStep(0, 1, (t - reactStart) / .45f));
                yield return null;
            }
            if (!car) { Cut(); Immune = wasImmune; yield break; }
            Vector3 stood = car.transform.position;
            bool there = Flat(stood - MercyCar).magnitude < 4 && car.transform.up.y > .8f;
            Debug.Log($"CAMPAIGN the Mayor arrived in {t:0.0} s at {stood}, {Flat(stood - MercyCar).magnitude:0.0} m from the curb spot, yaw {car.transform.eulerAngles.y:0}{(drive.Stuck ? ", stuck" : "")}");
            if (there) yield return new WaitForSeconds(1);
            yield return Black(true);
            if (drive) drive.Release();
            CampaignCars.Put(car, MercyCar, MercyCarYaw);
            Cut();
            Immune = wasImmune;
        }

        // Something for him to drive, near the door, if she goes without him
        void Spare(RallyCar hers)
        {
            Vector3 door = MercyCar - Way(MercyCarYaw) * 6;
            if (you.AllCars.Any(c => c && c != hers && c.gameObject.activeInHierarchy && !c.occupied && c.transform.up.y > .5f && Flat(c.transform.position - door).magnitude < 25)) return;
            var turn = Quaternion.Euler(0, MercyCarYaw, 0);
            var spots = new[] { 14f, 20, 10 }.Select(back => MercyCar - Way(MercyCarYaw) * back).ToArray();   // behind hers, along the curb
            var free = spots.Where(p => !Physics.CheckBox(Places.Floor(p) + Vector3.up * 1.4f, new Vector3(1, .7f, 2), turn, Player.World, QueryTriggerInteraction.Ignore));
            CampaignCars.Put(jeep, free.DefaultIfEmpty(spots[0]).First(), MercyCarYaw);
        }

        // He goes by himself. She is not waited for: she drives off, and is standing at the overlook when he gets there
        IEnumerator OnHisOwn(RallyCar car, List<Vector3> way)
        {
            ownWay = true;
            yield return Until(() => !mayor.Walking, 4);                          // into her seat
            mayor.WalkTo();
            mayor.gameObject.SetActive(false);
            ride = Her(car, way);
            Route = way;
            bool there = false, died = false;
            for (float since = 0; ; since += Time.deltaTime)
            {
                yield return null;
                if (you.Dead) { died = true; continue; }                          // back at Mercy
                if (died) { died = false; Spare(car); }
                bool near = Off(HillCar) < HillThere && Mathf.Abs(you.Position.y - HillCar.y) < 10;
                if (!there)
                {
                    float hers = car ? Off(car.transform.position) : float.MaxValue;
                    bool unseen = since > 8 && hers > OutOfSight && Off(HillCar) > OutOfSight;
                    there = !car || !ride || AtEnd(car, way) || since > RideAtMost || unseen || near && hers > 60 || car.transform.up.y < .35f || car.transform.position.y < Places.Lowest;
                    if (!there && ride.Stuck)
                    {
                        if (hers > 80 || way.Count - ride.WaypointIndex < 6) there = true;
                        else
                        {
                            way = way.Skip(Mathf.Min(ride.WaypointIndex + 3, way.Count - 3)).ToList();
                            SetOn(car, way, 4);
                            ride = Her(car, way);
                        }
                    }
                    if (there) Waits(car);
                }
                if (near && there) break;
                Marks.Clear();
                Aim("Drive to Mount Trashmore");
                Point(HillCar + Vector3.up * 3, "MOUNT TRASHMORE", true);
            }
            Route = null;
            Marks.Clear();
        }

        // Her car at its spot on the hill, and she beside it
        void Waits(RallyCar car)
        {
            if (ride) ride.Release();
            ride = null;
            Vector3 beside = Places.Beside(HillCar, HillCarYaw, -1.6f);
            if (car)
            {
                bool taken = Off(HillCar) < 4 || you.AllCars.Any(c => c && c != car && Flat(c.transform.position - HillCar).magnitude < 4);
                if (Flat(car.transform.position - HillCar).magnitude > 8 || car.transform.up.y < .35f)   // near enough, it stays where she stopped
                    CampaignCars.Put(car, taken ? Places.Beside(HillCar, HillCarYaw, -5) : HillCar, HillCarYaw);
                ride = StoryDrive.Along(car, new List<Vector3> { car.transform.position, car.transform.position + car.transform.forward }, 0);
                ride.Stop();                                                      // hers: nobody else drives it
                beside = car.transform.position - car.transform.right * 1.6f;
            }
            PlaceMayor(beside, HillCarYaw);
        }

        // As good as there: the drive wants the last metre, and no longer watches for being stuck just short of it
        bool AtEnd(RallyCar car, List<Vector3> way) => ride.Arrived
            || Flat(car.transform.position - way[^1]).magnitude < EndWithin && car.GetComponent<Rigidbody>().linearVelocity.magnitude < EndSlow;

        // She does not drive like a mayor
        StoryDrive Her(RallyCar car, List<Vector3> way)
        {
            float gone = Length(StoryRoute.LoadResource("Campaign/route_mercy_to_trashmore")) - Length(way);
            var d = StoryDrive.Along(car, way, RideSpeed);
            d.Careful = new[] { (new Vector3(1702, 0, -1840), 60f, .45f), (new Vector3(709, 0, -1291), 22f, .75f),   // over the crest into the bend before the overlook; a corner with poles
                (new Vector3(1119, 0, -374), 30f, .6f), (new Vector3(1021, 0, -590), 35f, .6f), (new Vector3(657, 0, -1240), 30f, .65f), (new Vector3(592, 0, -1464), 30f, .75f), (new Vector3(863, 0, -1673), 30f, .8f) };   // the sharp corners she would run wide or spin in
            d.KeepLeft = (HillSeen + 150 - gone, HillSeen + 680 - gone);         // the cyclist
            d.Rally = true;
            return d;
        }

        IEnumerator Drive(RallyCar car, List<Vector3> route)
        {
            var way = rideWay = route;
            rideCar = car;
            float whole = Length(route);
            ride = Her(car, way);
            Aim("Ride to Mount Trashmore");
            Coroutine whyRoutine = StartCoroutine(Why());
            Coroutine tourRoutine = null;
            Skippable = true;
            SkipDriveRequest = false;
            for (float t = 0; ride && t < RideAtMost; t += Time.deltaTime)
            {
                yield return null;
                if ((t > .5f && !GameMenu.Open && Input.GetKeyDown(KeyCode.Return)) || SkipDriveRequest)
                {
                    SkipDriveRequest = false;
                    Skippable = false;
                    if (whyRoutine != null) StopCoroutine(whyRoutine);
                    if (tourRoutine != null) StopCoroutine(tourRoutine);
                    StoryTalk.Hush();
                    yield return Black(true);
                    if (cyclist) { Destroy(cyclist.gameObject); cyclist = null; }
                    if (ride) { ride.Release(); ride = null; }
                    if (car)
                    {
                        CampaignCars.Put(car, HillCar, HillCarYaw);
                        ride = StoryDrive.Along(car, new List<Vector3> { car.transform.position, car.transform.position + car.transform.forward }, 0);
                        ride.Stop();
                        if (!you.IsPassenger || you.Car != car) you.BoardPassenger(car);
                    }
                    touring = toured = true;
                    yield break;
                }
                if (!car || !ride || AtEnd(car, way)) break;
                if (you.Dead) continue;
                if (you.Car != car) you.BoardPassenger(car);                      // whatever threw him out
                if (!touring && whole - (1 - ride.Progress) * Length(way) >= HillSeen) tourRoutine = StartCoroutine(Tour());
                if (!ride.Stuck) continue;
                Debug.Log($"CAMPAIGN the Mayor was stuck at {car.transform.position}");
                if (way.Count - ride.WaypointIndex < 6) break;
                way = rideWay = way.Skip(Mathf.Min(ride.WaypointIndex + 3, way.Count - 3)).ToList();
                if (cyclist) Destroy(cyclist.gameObject);
                SetOn(car, way, 4);
                ride = Her(car, way);
            }
            Skippable = false;
            if (ride) ride.Stop();
            if (!touring) tourRoutine = StartCoroutine(Tour());
            yield return Until(() => toured, 120);                                // she finishes what she was saying
        }

        // Why it all has to go, while there is nothing to see. What is not said by the time the hill shows is left out
        IEnumerator Why()
        {
            yield return new WaitForSeconds(5);
            for (int i = 1; i <= WhyLines && !touring; i++)
            {
                yield return StoryTalk.Run("ride_why", i, i);
                if (i < WhyLines) yield return new WaitForSeconds(Random.Range(2f, 4f));
            }
        }

        IEnumerator Tour()
        {
            touring = true;
            yield return StoryTalk.Run("hill_tour", 1, 2);
            if (ride && !ride.Arrived && rideCar)
            {
                cyclist = StoryCyclist.Spawn(rideWay, Reached(rideWay, rideCar.transform.position) + CyclistAhead, rideCar.transform);
                if (cyclist) loose.Add(cyclist.gameObject);
                ride.SlowFor(9, 6.5f);                                            // behind him, then past
            }
            yield return new WaitForSeconds(1.5f);
            yield return StoryTalk.Run("hill_tour", 3, 3);
            yield return new WaitForSeconds(3.5f);                                // a moment to look
            yield return StoryTalk.Run("hill_tour", 4, 4);
            yield return new WaitForSeconds(1);
            toured = true;
        }

        // ---------------------------------------------------------------- One shot
        IEnumerator Cannon(RallyCar car)
        {
            // From the ride he is in the seat, from a new try somewhere else, and with no car in the dark
            bool drove = you.IsPassenger && Off(HillCar) < 40;
            if (ownWay)                                                           // he came by himself: no black, and nobody is moved
            {
                ownWay = false;
                home = Places.Floor(Places.Beside(HillCar, HillCarYaw, 2.4f)) + Vector3.up * .1f;
                homeYaw = HillCarYaw - 45;
            }
            else if (!drove)
            {
                yield return Black(true);
                if (you.Now == Player.State.InCar) { if (you.IsPassenger) you.LeavePassenger(); else you.Eject(Vector3.zero); }
                StandAt(Places.Beside(HillCar, HillCarYaw, 2.4f), HillCarYaw - 45);
                if (car) CampaignCars.Put(car, HillCar, HillCarYaw);
                yield return ClarionSite.Build();
            }
            else
            {
                home = Places.Floor(Places.Beside(HillCar, HillCarYaw, 2.4f)) + Vector3.up * .1f;
                homeYaw = HillCarYaw - 45;
                you.LeavePassenger();
            }
            if (car && !car.Story) { ride = StoryDrive.Along(car, new List<Vector3> { car.transform.position, car.transform.position + car.transform.forward }, 0); ride.Stop(); }   // hers: nobody else drives it
            Overlook();
            Vector3 beside = car ? car.transform.position - car.transform.right * 1.6f : Places.Beside(HillCar, HillCarYaw, -1.6f);
            PlaceMayor(beside, HillCarYaw);
            view.Black(false);

            // Half round it on the grass, from her car to behind it: the pad is 1 m high, and the bunker reaches 7.8 m from the gun
            var round = new List<Vector3>();
            for (int a = 0; a < 6; a++) round.Add(HillGun + Way(307 + a * 30) * RoundGun);
            round.Add(HillGun - Way(HillGunYaw) * RoundGun);
            Vector3 hers = HillGun - Way(HillGunYaw) * BehindGun;                   // off the pad, between the two signs
            round.Add(hers);
            mayor.Look(() => HillGun + Vector3.up * 2);
            mayor.Walk(3.4f, round.ToArray());
            for (float t = 0; mayor.Walking && t < 45; t += Time.deltaTime)
            {
                Marks.Clear();
                Aim(StoryTalk.Aim("overlook"));
                Point(HillGun + Vector3.up * 3.5f, "CANNON", true);
                yield return null;
            }
            PlaceMayor(hers, HillGunYaw);
            yield return ToMayor(StoryTalk.Aim("overlook"));
            Aim(null);
            StoryTalk.Steady = true;
            yield return StoryTalk.Run("overlook");

            // The old Clarion comes into focus
            const float Zoom = 4;                                                 // s
            Vector3 toHotel = Flat(Places.Clarion - HillGun).normalized, hotel = Places.Clarion + Vector3.up * 14;
            mayor.Face(Places.Clarion);
            mayor.Look(() => hotel);
            mayor.Now = StoryPerson.Pose.Point;
            view.Clear = true;
            Shot(hotel - toHotel * 300 + Vector3.up * 40, () => hotel, 34);          // on her line of sight but close: from the hill it is lost in trees and haze, 3 km off
            StoryTalk.Play("cannon", 1, 1, Zoom);
            for (float t = 0; t < Zoom || StoryTalk.Talking; t += Time.deltaTime)
            {
                view.Fov = Mathf.Lerp(34, 14, Mathf.SmoothStep(0, 1, t / 2.6f));
                yield return null;
            }
            Cut();
            mayor.Face(you.Position);
            mayor.LookAtPlayer();
            mayor.Now = StoryPerson.Pose.Hold;
            var phone = StoryStage.Prop("Phone", mayor.Head, 0, true);
            mayor.Give(phone, new Vector3(-.03f, .06f, .1f), new Vector3(-20, 0, 0));      // she reads it herself
            yield return StoryTalk.Run("cannon", 2, 2, 3);
            StoryTalk.Steady = false;

            shellAt = null;
            gunReady = true;
            if (!you.Gun) { Debug.LogError("CAMPAIGN no gun on Mount Trashmore"); shellAt = Places.Clarion; }
            while (shellAt == null)
            {
                Marks.Clear();
                Aim(StoryTalk.Aim("cannon"));
                if (you.Now == Player.State.Artillery) Point(Places.Clarion + Vector3.up * 40, "OLD CLARION");
                else Point(you.Gun.Entry + Vector3.up * 1.5f, "CANNON", true);
                yield return null;
            }
            gunReady = false;
            Marks.Clear();
            Aim(null);

            // The hotel goes, and three seconds on she is delighted
            ClarionSite.Fall(shellAt.Value);
            StoryTalk.Steady = true;
            yield return new WaitForSeconds(3);                                   // whiteout, and the cloud over where it was
            if (you.Now == Player.State.Artillery) you.UseCar();
            // Her face, and the city behind it through a long lens
            yield return Stow();
            Unseen(true);                                                         // nothing in it but her, the city and what falls
            PlaceMayor(hers, Quaternion.LookRotation(-toHotel).eulerAngles.y);
            Vector3 eye = mayor.transform.position - toHotel * 9 + Vector3.up * 1.62f, aside = Vector3.Cross(Vector3.up, toHotel);
            mayor.Look(() => eye);
            mayor.Now = StoryPerson.Pose.Hold;
            var row = Standing(eye, mayor.transform.position + Vector3.up * 1.4f + aside * 1.08f, 11);
            view.Clear = true;
            Shot(eye, () => mayor.transform.position + Vector3.up * 1.4f + aside * 1.08f, 11);   // left of the card
            yield return StoryTalk.Run("result", 1, 1, 3);
            StartCoroutine(Topple(row));
            yield return new WaitForSeconds(1.6f);
            yield return StoryTalk.Run("result", 2, 2, 3);
            mayor.Look(() => hotel);
            mayor.Face(Places.Clarion);
            yield return new WaitForSeconds(2.2f);
            mayor.Face(eye);
            mayor.Look(() => eye);
            yield return new WaitForSeconds(.7f);
            yield return StoryTalk.Run("result", 3, 3, 3);
            StoryTalk.Steady = false;
            mayor.Look(() => mayor.RightHand.position + Vector3.down * .1f);      // the time
            yield return new WaitForSeconds(1.4f);
            Cut();
            Unseen(false);
            LetGo();
            if (phone) Destroy(phone);
            mayor.Now = StoryPerson.Pose.Stand;
            mayor.LookAtPlayer();
            mayor.Face(you.Position);
        }

        // Two yellow caution signs, and the pickup the city left here
        void Overlook()
        {
            var root = new GameObject("Caution signs").transform;
            StoryStage.Keep(root.gameObject);
            Material yellow = blockMaterial(new Color(.96f, .75f, .05f)), black = blockMaterial(new Color(.06f, .06f, .06f)), post = blockMaterial(new Color(.55f, .57f, .58f));
            foreach (var spot in Cautions)
            {
                Vector3 foot = Places.Floor(spot);
                var turn = Quaternion.LookRotation(Flat(HillCar - foot));
                Block(root, "Post", foot + Vector3.up * .85f, turn, new(.06f, 1.7f, .06f), post);
                Vector3 middle = foot + Vector3.up * 1.75f + turn * Vector3.forward * .05f;
                Bare(Block(root, "Edge", middle, turn * Quaternion.Euler(0, 0, 45), new(.72f, .72f, .02f), black));
                Bare(Block(root, "Sign", middle + turn * Vector3.forward * .012f, turn * Quaternion.Euler(0, 0, 45), new(.66f, .66f, .02f), yellow));
                Vector3 face = middle + turn * Vector3.forward * .03f;
                Bare(Block(root, "Mark", face + Vector3.up * .07f, turn, new(.07f, .3f, .015f), black));
                Bare(Block(root, "Mark", face - Vector3.up * .17f, turn, new(.07f, .07f, .015f), black));
            }
            if (!pickup)
            {
                bool taken = you.AllCars.Any(c => c && Flat(c.transform.position - HillPickup).magnitude < 4);   // he parked there
                pickup = CampaignCars.Pickup(taken ? Places.Beside(HillPickup, HillPickupYaw, 5) : HillPickup, HillPickupYaw);
                loose.Add(pickup.gameObject);
            }
            else if (you.Car != pickup) CampaignCars.Put(pickup, HillPickup, HillPickupYaw);
        }

        // Clarion as he left it, for a new try that starts after the shot. The shot and its count are the site's own
        IEnumerator Cleared()
        {
            yield return ClarionSite.Build();
            ClarionSite.Fall(Places.Clarion);
            OtherCenters();
        }

        // Fifteen buildings that wait until she has said what she thinks of it, across the picture beside her. Clarion's own lie behind a rise
        // from up here, and the rest of the south is one piece, so these are put up on open ground that this lens sees, while the screen is still white
        static List<Transform> Standing(Vector3 eye, Vector3 at, float fov)
        {
            var row = new List<Transform>();
            var land = GameObject.Find("South of the map");
            if (!land) return row;
            var root = new GameObject("Condemned").transform;
            StoryStage.Keep(root.gameObject);
            var look = Quaternion.LookRotation(at - eye);
            float high = Mathf.Tan(fov * .5f * Mathf.Deg2Rad), wide = high * 16 / 9;
            var walls = new[] { new Color(.47f, .49f, .51f), new Color(.36f, .25f, .24f), new Color(.5f, .49f, .45f), new Color(.41f, .44f, .48f) }.Select(blockMaterial).ToArray();
            for (int i = 0; i < 15; i++)
            {
                float x = Mathf.Lerp(.94f, .02f, i / 14f);                          // the right ones go first: the card stands over the left ones until it is put away
                for (float y = new[] { .02f, -.1f, -.05f }[i % 3]; y > -.4f; y -= .04f)
                {
                    Vector3 way = look * new Vector3(x * wide, y * high, 1);
                    var hits = Physics.RaycastAll(eye, way, 6000, ~0, QueryTriggerInteraction.Ignore).Where(h => !h.collider.name.Contains("boundary")).OrderBy(h => h.distance).ToArray();
                    if (hits.Length == 0 || hits[0].distance < 900 || !hits[0].transform.IsChildOf(land.transform)) continue;
                    float far = hits[0].distance / 2000, tall = (34 + 9 * (i * 7 % 4)) * far;
                    var b = Block(root, "Condemned", hits[0].point + Vector3.up * (tall * .5f - 2), Quaternion.LookRotation(Flat(way)) * Quaternion.Euler(0, i * 37 % 50 - 25, 0), new Vector3((26 + i * 5 % 3 * 6) * far, tall, 22 * far), walls[i % walls.Length]);
                    Bare(b);
                    b.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    row.Add(b.transform);
                    break;
                }
            }
            Debug.Log($"CAMPAIGN {row.Count} buildings wait behind the Mayor");
            return row;
        }

        IEnumerator Topple(List<Transform> row)
        {
            foreach (var b in row)
            {
                if (b) StartCoroutine(Sink(b, 1.6f, .1f));
                yield return new WaitForSeconds(.55f);
            }
        }

        // Down where it stands, in its own dust
        static IEnumerator Sink(Transform b, float takes, float leaves)
        {
            var skin = b.GetComponentInChildren<MeshRenderer>();
            if (!skin) yield break;
            var box = skin.bounds;
            SummitDust.Emit(box.center, box.size.magnitude);
            Vector3 size = b.localScale, at = b.position;
            for (float t = 0; t < 1 && b; t += Time.deltaTime / takes)
            {
                float share = Mathf.Lerp(1, leaves, t * t);
                b.localScale = new Vector3(size.x, size.y * share, size.z);
                b.position = new Vector3(at.x, box.min.y + (at.y - box.min.y) * share, at.z);
                yield return null;
            }
        }

        // ---------------------------------------------------------------- The fight, and a city to try it in again
        Prepared Save()
        {
            var p = new Prepared { at = you.Position + Vector3.up * .2f, yaw = you.transform.eulerAngles.y };
            foreach (var b in FindObjectsByType<BreakableBuilding>()) if (Rubble.Fallen(b)) p.fallen.Add(Key(b));
            foreach (var c in you.Charges) if (c) p.charges.Add((c.transform.position, c.transform.forward));
            foreach (var j in BombJeep.All) if (j) p.jeeps.Add((j.transform.position, j.transform.eulerAngles.y));
            Debug.Log($"CAMPAIGN city saved: {p.fallen.Count} fallen, {p.charges.Count} charges, {p.jeeps.Count} Bomb Jeeps");
            return p;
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
            SetTable(true);
            CamBotRaid.StoryWay = CamBotWay;
            CamBotFight.EyeHealth = Eye;
            CamBotRaid.Begin();
        }

        IEnumerator Fight()
        {
            CamBotRaid.Hold = false;
            Immune = false;
            treeSafe = true;                                                      // this is where it is fought over
            Marks.Clear();
            if (!CamBotRaid.Bot) Debug.LogError("CAMPAIGN CamBot could not start");   // the story still ends
            else
            {
                prepared ??= Save();
                Aim(StoryTalk.Aim("otto_charge"));                                // how is his to find out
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
                Hush();
                yield return new WaitForSeconds(6);
            }
            yield return Bench();
            Leave();
        }
    }
}
