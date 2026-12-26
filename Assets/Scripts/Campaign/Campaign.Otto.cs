using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // Quaker's gunpowder, and Otto: the delivery, the crane, and the drive to Greene Square with the fifth season on the radio
    public partial class Campaign
    {
        static bool delivered;                                                    // a new try starts with Otto, not at the plant
        Coroutine away;                                                           // the rally car leaving Quaker by itself
        const float OttoSpeed = 16;                                               // m/s: he waits for nobody
        const float RouteSide = 7, Notices = 24, TakesNote = .5f;                 // m a street camera stands off the route at most; m it sees the load; s it has to
        const float MayReport = .4f, Lenient = .1f;                               // share of the cameras that may report it before it is over; more on each new try
        const float AutoSpeed = 8, AutoGrip = 1.6f;                               // developer's autodrive: m/s; m/s^2 sideways, the load tips at about 4
        const KeyCode AutoKey = KeyCode.F10;

        static string Package => CampaignText.T("02_package", Mathf.Min(Failures + 1, Tries), Tries);

        const float OutNear = 20, Tilt = 5;                                       // m from the worker; s

        /// <summary>Somewhere to look at this from: as near to this side of it as can be, with nothing in between.</summary>
        Vector3 SeatFor(Vector3 at, float yaw, float back, float high)
        {
            foreach (float far in new[] { back, back * .7f })
                foreach (int a in new[] { 0, 20, -20, 40, -40, 65, -65, 90, -90, 120, -120, 150, -150, 180 })
                {
                    Vector3 eye = at + Quaternion.Euler(0, yaw + a, 0) * Vector3.forward * far + Vector3.up * high;
                    if (Physics.CheckSphere(eye, .4f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    Vector3 way = at - eye;
                    if (!Physics.Raycast(eye, way, way.magnitude - 1.2f, ~0, QueryTriggerInteraction.Ignore)) return eye;
                }
            return at + Quaternion.Euler(0, yaw, 0) * Vector3.forward * back + Vector3.up * (high + 1.5f);
        }

        IEnumerator Delivery()
        {
            var rally = Rally();
            if (!delivered)
            {
                Failures = PlayerPrefs.GetInt(LossKey, 0);
                if (Failures >= Tries) { yield return null; yield return Over(); yield break; }   // the third was cut short: it still counts
                var route = Way("delivery_route");
                if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(route, 4.2f);
                if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(route, 2);
                if (Driving(jeep)) you.Eject(Vector3.zero);
                home = Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.6f)) + Vector3.up * .1f;
                homeYaw = Places.PickupYaw;
                if (rally && you.Car != rally && Flat(rally.transform.position - Places.Pickup).magnitude < 6) CampaignCars.Put(rally, Places.Beside(Places.Pickup, Places.PickupYaw, -7), Places.PickupYaw);
                Loaded();
                away = null;
                ClearRoad(route, rally && Off(rally.transform.position) < 40 && Failures == 0 ? rally : null);   // near enough to drive off by itself
                var spot = Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.4f) + Quaternion.Euler(0, Places.PickupYaw, 0) * Vector3.forward * 1.5f);
                var worker = StoryPerson.Spawn("Worker", "Quaker", spot, Places.PickupYaw - 90);
                if (worker) worker.LookAtPlayer();
                if (Failures == 0 && worker)
                {
                    // He waves him in. As soon as he is out of the car it goes on without him
                    worker.Now = StoryPerson.Pose.Wave;
                    while (you.Dead || Off(spot) > OutNear || you.Now != Player.State.OnFoot)
                    {
                        Marks.Clear();
                        Aim("Talk to the worker at Receiving", you.Now == Player.State.InCar && Off(spot) < OutNear + 5 ? "Get out" : null);
                        Point(spot + Vector3.up * 2.1f, "QUAKER RECEIVING", true);
                        yield return null;
                    }
                    Marks.Clear();
                    Aim(null);
                    StoryTalk.Steady = true;
                    if (rally && Off(rally.transform.position) < 40)
                    {
                        Vector3 stood = rally.transform.position;
                        scene.Look(SeatFor(stood + Vector3.up, rally.transform.eulerAngles.y + 100, 9, 1.4f), () => rally ? rally.transform.position + Vector3.up * .8f : stood);
                        yield return new WaitForSeconds(.5f);
                        away = StartCoroutine(OffAgain(rally));
                        yield return new WaitForSeconds(3.4f);
                    }
                    worker.Now = StoryPerson.Pose.Stand;
                    Vector3 face = spot + Vector3.up * 1.6f, bay = jeep.transform.position;
                    Vector3 eye = SeatFor(face, Quaternion.LookRotation(Flat(spot - bay)).eulerAngles.y, 3, .15f);
                    worker.Look(() => eye);
                    worker.Face(eye);
                    scene.Look(eye, () => face);                                  // him, and what it is about behind him
                    yield return new WaitForSeconds(.6f);
                    yield return StoryTalk.Run("quaker_tall", 1, 1, 3.6f);
                    // Up the load. It takes a while
                    Vector3 side = Quaternion.Euler(0, Places.PickupYaw, 0) * new Vector3(-4.2f, 1.3f, 2.5f);
                    float since = Time.time;
                    scene.Look(bay + side, () => bay + Vector3.up * Mathf.Lerp(.8f, 4.1f, Mathf.SmoothStep(0, 1, (Time.time - since) / Tilt)));
                    yield return new WaitForSeconds(Tilt + .6f);
                    scene.Look(eye, () => face);                                  // back to him: this one is long
                    yield return StoryTalk.Run("quaker_tall", 2, 2);
                    StoryTalk.Steady = false;
                    worker.LookAtPlayer();
                    scene.Stop();
                }
                if (away == null) ClearRoad(route);                               // nobody is taking it away
                while (true)
                {
                    Route = route;
                    bool lost = false;
                    float still = 0;
                    StoryDrive auto = null;
                    void Manual()
                    {
                        if (auto) auto.Release();
                        auto = null;
                        RallyCar.RamExempt(jeep, true);                           // letting go takes it off, and the gunpowder is still on
                    }
                    while (true)
                    {
                        yield return null;
                        Marks.Clear();
                        if (!Load || Load.Lost) { lost = true; break; }
                        if (you.Dead) continue;
                        bool key = DevWheel.ToolsVisible && !DevWheel.Open && !GameMenu.Open && Input.GetKeyDown(AutoKey);
                        if (auto && (key || !Driving(jeep) || auto.Arrived && Flat(jeep.transform.position - Places.Dropoff).magnitude >= 9)) Manual();
                        else if (auto && auto.Stuck) { Manual(); auto = SelfDrive(route); }   // again, from where it stands
                        else if (!auto && key && Driving(jeep)) auto = SelfDrive(route);
                        Point(Places.Dropoff + Vector3.up * 2, "CZECH MUSEUM", true);
                        if (!Driving(jeep)) Point(jeep.transform.position + Vector3.up * 2, "JEEP");
                        bool there = Flat(jeep.transform.position - Places.Dropoff).magnitude < 9;
                        Aim(StoryTalk.Aim("quaker_tall"), auto ? "AUTODRIVE (developer). F10 to take over" : there ? CampaignText.T("02_stop_here") : Package);
                        still = there && !Load.Tipped && jeep.GetComponent<Rigidbody>().linearVelocity.magnitude < .8f ? still + Time.deltaTime : 0;
                        if (still > 1) break;
                    }
                    Manual();
                    Route = null;
                    if (!lost) break;

                    Failures++;
                    Debug.Log($"CAMPAIGN package lost, failure {Failures}");
                    bool over = Failures >= Tries;
                    // Saved before the bang: quitting or starting over now does not give him a fourth. Only Over forgets the third
                    PlayerPrefs.SetInt(LossKey, Failures);
                    if (over) PlayerPrefs.SetInt(SavedKey, (int)Mission.Course);
                    PlayerPrefs.Save();
                    StoryTalk.Hush();
                    yield return Launch(over);                                    // he comes down at the bay, the next load ready
                    if (over) { yield return Fired(); yield break; }
                }
                delivered = true;
                PlayerPrefs.DeleteKey(LossKey);
                PlayerPrefs.Save();
            }
            else if (!Load) { CampaignCars.Put(jeep, Places.Dropoff, 125.4f); Load = TallLoad.On(jeep); RallyCar.RamExempt(jeep, true); you.Respawn(Places.Floor(Places.Beside(Places.Dropoff, 125.4f, -2.6f)) + Vector3.up * .1f, 215); }
            Aim(null);
            Marks.Clear();
            yield return MeetOtto(rally);
            delivered = false;
        }

        Transform powder;                                                         // the load once the crane has it
        RallyCar ottos;

        // Off the stage: the load would be left in the air or on his roof, and the cars past being rammed
        void LeaveOtto()
        {
            if (powder) Destroy(powder.gameObject);
            RallyCar.RamExempt(jeep, false);
            RallyCar.RamExempt(ottos, false);
            if (FlockCameras.Instance) FlockCameras.Instance.RemoveExtra();
        }

        // The old Jeep at the bay, and the load on it
        void Loaded()
        {
            CampaignCars.Put(jeep, Places.Pickup, Places.PickupYaw);
            Load = TallLoad.On(jeep);
            RallyCar.RamExempt(jeep, true);                                       // a nudge must not set it off or send it flying
        }

        // For the developer: the Jeep takes the delivery there by itself, gently enough for the load
        StoryDrive SelfDrive(List<Vector3> route)
        {
            ClearRoad(route);
            int leg = Leg(route, jeep.transform.position);
            var drive = StoryDrive.Along(jeep, route.Skip(leg).ToList(), AutoSpeed);
            drive.Gently = AutoGrip;
            return drive;
        }

        IEnumerator Fired()
        {
            yield return StoryTalk.Run("lost_3");
            yield return Over();
        }

        IEnumerator Over()
        {
            Brief(CampaignText.T("02_over_title"), CampaignText.T("02_over_brief"));
            yield return new WaitForSecondsRealtime(BriefFor);
            Forget();                                                             // the Jeep that went with it too
            Restart(Mission.Course);
            yield return null;
        }

        // As soon as he is out of it, the rally car goes on without him
        IEnumerator OffAgain(RallyCar rally)
        {
            var way = StoryRoute.LoadResource("Campaign/route_quaker_exit");
            if (way == null || way.Count < 2) yield break;
            // The way out was drawn past the loading bay: wide of the Jeep that stands there, or it stops in front of it
            const float Berth = 6.5f;                                             // m between their middles
            for (int i = 0; i < way.Count; i++)
            {
                var off = Flat(way[i] - Places.Pickup);
                if (off.magnitude < Berth) way[i] += off.normalized * Berth - off;
            }
            // From where he left it; only from far off is it put at the head of the way
            float gap = Flat(rally.transform.position - way[0]).magnitude;
            if (gap > 25) CampaignCars.Put(rally, way[0], Quaternion.LookRotation(Flat(way[1] - way[0])).eulerAngles.y);
            else if (gap > 2) way.Insert(0, rally.transform.position);
            var drive = StoryDrive.Along(rally, way, 12, false);
            drive.Wipers = true;
            for (float until = Time.time + 60; drive && rally && !drive.Arrived && !drive.Stuck && Time.time < until && Off(rally.transform.position) < 160;) yield return null;
            if (drive) drive.Stop();
            for (float until = Time.time + 8; drive && rally && rally.GetComponent<Rigidbody>().linearVelocity.magnitude > .5f && Time.time < until;) yield return null;
            if (drive) drive.Release();
            ClearRoad(Way("delivery_route"));                                     // it must not be left in the Jeep's way
        }

        static int Leg(List<Vector3> way, Vector3 at) => Enumerable.Range(0, way.Count - 1).OrderBy(i => Places.Along(new[] { way[i], way[i + 1] }, at)).First();

        // Nothing that can be driven is left standing in the story's way: it is set down well off it
        void ClearRoad(List<Vector3> way, params RallyCar[] keep)
        {
            const float InTheWay = 4;                                             // m from the way
            foreach (var c in RallyCar.All.ToArray())
            {
                if (!c || !c.gameObject.activeInHierarchy || c == you.Car || Load && c == jeep || keep.Contains(c) || c.Story && c.Story.Driving) continue;
                Vector3 from = c.transform.position;
                if (Places.Along(way, from) > InTheWay) continue;
                if (Aside(way, from, out Vector3 to, out float yaw)) CampaignCars.Put(c, to, yaw);
                Debug.Log($"CAMPAIGN {c.name} was in the way at {from:0}, now at {c.transform.position:0}");
            }
        }

        // Open ground beside the way, reached without going through a wall
        static bool Aside(List<Vector3> way, Vector3 from, out Vector3 spot, out float yaw)
        {
            int leg = Leg(way, from);
            Vector3 ahead = Flat(way[leg + 1] - way[leg]).normalized, side = Vector3.Cross(Vector3.up, ahead), up = Vector3.up;
            var turn = Quaternion.LookRotation(ahead);
            yaw = turn.eulerAngles.y;
            foreach (float off in new[] { 9f, 12, 16, 22, 30 })
                foreach (float on in new[] { 0f, 8, -8, 16, -16 })
                    foreach (int s in new[] { 1, -1 })
                    {
                        spot = Places.Floor(from + side * (s * off) + ahead * on);
                        if (Mathf.Abs(spot.y - from.y) < 2 && Places.Along(way, spot) > 7
                            && !Physics.CheckBox(spot + up * 1.4f, new Vector3(1.1f, .8f, 2.4f), turn, Player.World, QueryTriggerInteraction.Ignore)
                            && !Physics.Raycast(spot + up * 2.5f, up, 60, Player.World, QueryTriggerInteraction.Ignore)
                            && !Physics.Linecast(from + up * 1.5f, spot + up * 1.5f, Player.World, QueryTriggerInteraction.Ignore)) return true;
                    }
            spot = from;
            return false;
        }

        IEnumerator MeetOtto(RallyCar car)
        {
            var route = StoryRoute.LoadResource("Campaign/route_museum_greene");
            if (route == null || route.Count < 8 || !car) { Debug.LogError("CAMPAIGN no way to Greene Square"); yield break; }
            ottos = car;
            if (away != null) StopCoroutine(away);                                // the same car is his now
            away = null;
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(route, 3.6f);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(route, 2);
            // His car stands at the head of the way, the other one behind it, the crane beside them
            int head = 1;
            while (head < route.Count - 2 && Flat(route[head] - route[0]).magnitude < 11) head++;
            float Heading(int i) => Quaternion.LookRotation(Flat(route[i + 1] - route[i])).eulerAngles.y;
            if (you.Car == car) you.Eject(Vector3.zero);
            CampaignCars.Put(car, route[head], Heading(head));
            var other = you.AllCars.FirstOrDefault(c => c && c != car && c.name == "Rally Car Red");
            if (!other) Debug.LogWarning("CAMPAIGN no red car");
            if (other && you.Car == other) you.Eject(Vector3.zero);
            if (other) CampaignCars.Put(other, route[0], Heading(0));
            home = Places.Floor(Places.Beside(Places.Dropoff, 125.4f, -2.6f)) + Vector3.up * .1f;
            homeYaw = 215;

            Vector3 street = Quaternion.Euler(0, 35.4f, 0) * Vector3.forward;     // from the museum's door to the street
            var otto = StoryPerson.Spawn("Otto", "Otto", Places.Floor(Places.Dropoff - street * 9), 35.4f, 1.03f);
            if (!otto) yield break;
            otto.LookAtPlayer();
            otto.WalkTo(Places.Dropoff - street * 3.2f);
            while (otto.Walking || you.Now == Player.State.InCar && Off(otto.transform.position) < 15 || you.Dead || Off(otto.transform.position) > Talk + 2)
            {
                Marks.Clear();
                Aim("Get out and hand over the delivery");
                Point(otto.transform.position + Vector3.up * 2.1f, "OTTO", true);
                yield return null;
            }
            Marks.Clear();
            Aim(null);
            otto.Face(you.Position);
            yield return StoryTalk.Run("meet_otto", 1, 3);
            yield return Crane(car);
            otto.WalkTo(car.transform.position + Quaternion.Euler(0, Heading(head), 0) * Vector3.left * 1.7f);
            StoryTalk.Play("meet_otto", 4, 4);
            for (float until = Time.time + 14; otto.Walking && Time.time < until;) yield return null;
            Destroy(otto.gameObject);                                             // behind the wheel
            // The cameras along his way, in the order he comes to them
            var flock = FlockCameras.Instance;
            if (!flock) { Debug.LogError("CAMPAIGN no Flock cameras in this city"); flock = new GameObject("Flock cameras").AddComponent<FlockCameras>(); }
            int added = flock.AddExtra("Campaign/route_cameras");
            var cameras = flock.All.Where(u => u.extra || Places.Along(route, u.Home) <= RouteSide)
                .Select(u => (unit: u, at: Metres(route, u.Home))).OrderBy(c => c.at).ToList();
            Debug.Log($"CAMPAIGN {cameras.Count} cameras on Otto's way, {added} of them for this drive, {cameras.Count(c => c.unit.wall)} on walls");
            Coroutine chat = null;
            int tries = 0;
            while (true)                                                          // once, and again each time a camera sees the load
            {
                foreach (var c in cameras) flock.StandUp(c.unit);
                int most = Mathf.CeilToInt(cameras.Count * Mathf.Min(.8f, MayReport + Lenient * tries++));
                if (you.Car == car) you.Eject(Vector3.zero);
                ClearRoad(route, car, other);                                     // the empty Jeep too
                StoryDrive.Along(car, new List<Vector3> { car.transform.position, car.transform.position + car.transform.forward }, 0).Stop();   // nobody else drives it
                while (you.Dead || you.Now != Player.State.InCar || you.Car == car)
                {
                    Marks.Clear();
                    Aim(StoryTalk.Aim("meet_otto"));
                    if (other) Point(other.transform.position + Vector3.up * 2, "THE RED CAR", true);
                    yield return null;
                }

                var way = route.Skip(head).ToList();
                var drive = StoryDrive.Along(car, way, OttoSpeed);
                if (chat == null) { seasons = true; chat = StartCoroutine(Seasons(car)); }   // it goes on over a second try
                bool there = false;                                               // set down at the end of the way, for he could not get there
                FlockCameras.Unit seen = null;
                int reports = 0;
                while (seen == null && (!(there || drive.Arrived) || you.Dead || Off(car.transform.position) > 22))
                {
                    yield return null;
                    Marks.Clear();
                    Aim(StoryTalk.Aim("meet_otto"), $"{cameras.Count(c => c.unit.Broken)} of {cameras.Count} cameras down   ·   {reports} of {most} reports");
                    Point(car.transform.position + Vector3.up * 2.4f, "OTTO", true);
                    float gone = Metres(route, car.transform.position);
                    foreach (var c in cameras.Where(c => !c.unit.Broken && c.at > gone - Notices).Take(5)) Point(c.unit.Eye + Vector3.up * .6f, "FLOCK CAMERA");
                    if (!you.Dead && Off(car.transform.position) < 40) { home = Places.Floor(car.transform.position - car.transform.forward * 9) + Vector3.up * .1f; homeYaw = car.transform.eulerAngles.y; }

                    Vector3 load = car.transform.position + Vector3.up * 1.8f;    // on his roof
                    foreach (var (u, _) in cameras)
                    {
                        if (u.Broken || u.Reported) continue;
                        bool sees = Flat(u.Eye - car.transform.position).magnitude < Notices && flock.Sees(u, load);
                        u.InView = sees ? u.InView + Time.deltaTime : 0;
                        if (u.InView < TakesNote) continue;
                        u.Reported = true;
                        reports++;
                        StartCoroutine(flock.Blink(u, 1.6f));
                        if (reports >= most) { seen = u; break; }
                        if (reports % 5 == 1) StoryStage.Sound("camera-blink");
                    }

                    if (seen != null || there || !drive.Stuck) continue;
                    if (way.Count - drive.WaypointIndex < 5)
                    {
                        Debug.Log($"CAMPAIGN Otto was stuck at the end, {car.transform.position}");
                        drive.Release();
                        RallyCar.RamExempt(car, true);                            // still the story's
                        SetOn(car, new List<Vector3> { way[^1], way[^1] + (way[^1] - way[^2]) }, 0);
                        there = true;
                        continue;
                    }
                    // Something is in his way that he cannot get round: a little further on, then
                    int on = Mathf.Min(drive.WaypointIndex + 2, way.Count - 2);
                    Debug.Log($"CAMPAIGN Otto was stuck at {car.transform.position}");
                    drive.Release();
                    way = way.Skip(on).ToList();
                    SetOn(car, way, 0);                                           // Put alone would stand him under a bridge
                    drive = StoryDrive.Along(car, way, OttoSpeed);
                }
                Marks.Clear();
                if (seen == null)
                {
                    if (drive) drive.Release();
                    RallyCar.RamExempt(car, true);                                // still the story's
                    break;
                }

                Debug.Log($"CAMPAIGN a camera saw the gunpowder, {seen.Root.position}");
                if (drive) drive.Stop();
                Aim("Too many cameras saw the gunpowder");
                StoryStage.Sound("camera-blink");
                yield return flock.Blink(seen, 2.5f);
                while (you.Dead) yield return null;
                if (drive) drive.Release();
                // Back to the museum, the load still on his roof
                home = Places.Floor(Places.Beside(route[0], Heading(0), -2.6f)) + Vector3.up * .1f;
                homeYaw = Heading(0);
                you.Respawn(home, homeYaw);
                CampaignCars.Put(car, route[head], Heading(head));
                RallyCar.RamExempt(car, true);
                if (other) CampaignCars.Put(other, route[0], Heading(0));
            }
            Aim(null);
            for (float until = Time.time + 60; seasons && Time.time < until;) yield return null;   // they finish what they were saying
            if (seasons)
            {
                if (chat != null) StopCoroutine(chat);
                StoryTalk.Thinking("Camera 01", false);
                seasons = false;
            }
            StoryTalk.Hush();
            flock.RemoveExtra(you.Position, 220);                                 // the ones round the square stay until he is out of sight of them
            Done();
        }

        // How far along a way the spot nearest to this lies, m
        static float Metres(List<Vector3> way, Vector3 at)
        {
            float best = float.MaxValue, far = 0, found = 0;
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 leg = Flat(way[i] - way[i - 1]), off = Flat(at - way[i - 1]);
                float t = Mathf.Clamp01(Vector3.Dot(off, leg) / Mathf.Max(.01f, leg.sqrMagnitude)), d = (off - leg * t).sqrMagnitude;
                if (d < best) { best = d; found = far + leg.magnitude * t; }
                far += leg.magnitude;
            }
            return found;
        }

        // A crane beside the two cars lifts the load off the Jeep and sets it on the roof of his car
        IEnumerator Crane(RallyCar car)
        {
            const float Size = 1.25f, Roof = 1.35f, Clear = 3.4f, LeastReach = 4.5f, Over = 1.5f, Rope = 1.8f, Farthest = 30;   // times the model; m
            const float Fetch = 2.2f, Lift = 2.2f, Swing = 2.8f, Lower = 2.4f, LetGoFor = 1.4f;     // s
            if (!Load) yield break;
            // What the hook takes hold of: the middle of the top of the load
            Vector3 stands = Load.At;
            var package = Load.Deliver(stands);                                   // still up on the Jeep
            Load = null;
            RallyCar.RamExempt(jeep, false);                                      // nothing on it that could go off
            if (!package) yield break;
            powder = package;
            var seen = package.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
            if (seen.Length == 0) yield break;
            Bounds whole = seen[0].bounds;
            foreach (var r in seen) whole.Encapsulate(r.bounds);
            Vector3 topOfLoad = package.InverseTransformPoint(new Vector3(whole.center.x, whole.max.y, whole.center.z));
            float yaw = car.transform.eulerAngles.y;
            var turn = Quaternion.Euler(0, yaw, 0);
            Vector3 from = package.position, over = car.transform.position + Vector3.up * Roof;

            if (Flat(over - from).magnitude > Farthest)                           // the Jeep was left far off: the load is brought up
            {
                from = Places.Floor(car.transform.position - turn * Vector3.forward * 9) + Vector3.up * .05f;
                package.SetPositionAndRotation(from, turn);
            }

            // It stands off the line between them; its boom runs out as far as it has to
            Vector3 line = Flat(over - from), mid = (from + over) / 2;
            Vector3 aside = line.sqrMagnitude > .01f ? Vector3.Cross(Vector3.up, line).normalized : turn * Vector3.right;
            if (Vector3.Dot(aside, turn * Vector3.right) < 0) aside = -aside;
            float reach = Mathf.Max(LeastReach, Mathf.Sqrt(line.sqrMagnitude / 4 + Clear * Clear));
            Vector3 foot = mid + aside * Mathf.Sqrt(Mathf.Max(0, reach * reach - line.sqrMagnitude / 4));
            float heading = line.sqrMagnitude > .01f ? Quaternion.LookRotation(line).eulerAngles.y : yaw;
            if (Vector3.Dot(Quaternion.Euler(0, heading, 0) * Vector3.forward, turn * Vector3.forward) < 0) heading += 180;
            var crane = StoryStage.Prop("SmallCrane", foot, heading);
            Transform boom = StoryStage.Find(crane.transform, "Boom"), block = StoryStage.Find(crane.transform, "HookBlock");
            if (!boom || !block) yield break;
            crane.transform.localScale *= Size;
            crane.transform.position += Flat(foot - boom.position);               // the boom turns about this spot
            Quaternion rest = boom.rotation;
            Vector3 pivot = boom.position, tip = block.position - pivot;
            float length = tip.magnitude, raised = Mathf.Asin(tip.y / length) * Mathf.Rad2Deg;

            // The model's rope is one piece with its hook, so both are made here and the rope is as long as it has to be
            var made = block.GetComponentInChildren<Renderer>();
            var paint = made.sharedMaterials;
            made.enabled = false;
            var yellow = boom.GetComponentInChildren<Renderer>().sharedMaterial;
            Transform Part(PrimitiveType shape, string name, Material m)
            {
                var go = GameObject.CreatePrimitive(shape);
                go.name = name;
                Destroy(go.GetComponent<Collider>());
                go.GetComponent<Renderer>().sharedMaterial = m;
                go.transform.SetParent(crane.transform, true);
                return go.transform;
            }
            Transform rope = Part(PrimitiveType.Cylinder, "Crane rope", paint[0]), hook = Part(PrimitiveType.Cube, "Crane hook", paint[paint.Length - 1]),
                      jib = Part(PrimitiveType.Cube, "Crane jib", yellow);
            var size = new Vector3(.3f, .45f, .25f);                              // m
            float scale = crane.transform.lossyScale.x;
            hook.localScale = size / scale;
            float height = Mathf.Max(from.y, over.y) + Over + Vector3.Scale(topOfLoad, package.lossyScale).y + size.y + Rope - pivot.y;   // the boom's end over its foot

            // Points the boom so that its end stands over a spot, and hangs the hook's foot there
            void Hang(Vector3 at)
            {
                Vector3 to = Flat(at - pivot);
                float out_ = Mathf.Max(to.magnitude, .5f), up = Mathf.Atan2(height, out_) * Mathf.Rad2Deg;
                if (out_ * out_ + height * height < length * length) up = Mathf.Acos(out_ / length) * Mathf.Rad2Deg;   // near enough: raised higher instead
                float long_ = Mathf.Max(length, out_ / Mathf.Cos(up * Mathf.Deg2Rad));
                boom.rotation = Quaternion.AngleAxis(raised - up, Vector3.Cross(Vector3.up, to).normalized)
                              * Quaternion.AngleAxis(Vector3.SignedAngle(Flat(tip), to, Vector3.up), Vector3.up) * rest;
                Vector3 reachTo = (block.position - pivot).normalized, end = pivot + reachTo * long_, low = new Vector3(end.x, at.y, end.z);
                jib.gameObject.SetActive(long_ > length + .05f);                    // the second section, run out of the first
                jib.SetPositionAndRotation((block.position + end) / 2, Quaternion.LookRotation(reachTo));
                jib.localScale = new Vector3(.22f * Size, .24f * Size, Mathf.Max(.01f, long_ - length)) / scale;
                hook.SetPositionAndRotation(low + Vector3.up * size.y / 2, turn);
                float run = Mathf.Max(.02f, end.y - low.y - size.y);
                rope.SetPositionAndRotation(end + Vector3.down * run / 2, Quaternion.identity);
                rope.localScale = new Vector3(.05f, run / 2, .05f) / scale;
            }
            Vector3 idle = pivot + Flat(tip) + Vector3.up * (tip.y - 1.6f);
            Hang(idle);
            var sound = StoryStage.Loop(crane, "crane-lower-loop", .5f, 16);
            Vector3 eye = mid - aside * 15 - line.normalized * 2 + Vector3.up * 5.5f;
            scene.Look(eye, () => mid + Vector3.up * 4.8f);
            Vector3 top = package.TransformPoint(topOfLoad);
            float high = Mathf.Max(from.y, over.y) + Over, most = 0;
            for (float t = 0; t < Fetch; t += Time.deltaTime)                     // over to the Jeep and down onto the load
            {
                float a = Mathf.SmoothStep(0, 1, t / Fetch * 1.6f), b = Mathf.SmoothStep(0, 1, (t / Fetch - .5f) * 2);
                Vector3 at = Vector3.Lerp(idle, new Vector3(top.x, idle.y, top.z), a);
                at.y = Mathf.Lerp(Mathf.Max(idle.y, top.y + .6f), top.y, b);
                Hang(at);
                yield return null;
            }
            for (float t = 0; t < Lift + Swing + Lower; t += Time.deltaTime)
            {
                float a = Mathf.SmoothStep(0, 1, t / Lift), b = Mathf.SmoothStep(0, 1, (t - Lift) / Swing), c = Mathf.SmoothStep(0, 1, (t - Lift - Swing) / Lower);
                Vector3 at = Vector3.Lerp(from, over, b);
                at.y = Mathf.Lerp(Mathf.Lerp(from.y, high, a), over.y, c);
                package.SetPositionAndRotation(at, Quaternion.Slerp(package.rotation, turn, b));
                top = package.TransformPoint(topOfLoad);
                Hang(top);
                most = Mathf.Max(most, Vector3.Distance(hook.position - Vector3.up * size.y / 2, top));
                yield return null;
            }
            package.SetPositionAndRotation(over, turn);
            top = package.TransformPoint(topOfLoad);
            Hang(top);
            package.SetParent(car.transform, true);
            var body = car.GetComponent<Rigidbody>();
            body.linearVelocity += Vector3.down * 2.5f;
            StoryStage.Sound("car-suspension-bottom", car.transform.position, .9f);
            Debug.Log($"CAMPAIGN crane: from {from:0.00} to {over:0.00}, reach {reach:0.0} m, hook to load top in the air {most:0.000} m at most");
            yield return new WaitForSeconds(.6f);
            for (float t = 0; t < LetGoFor; t += Time.deltaTime)                  // and lets go
            {
                Hang(top + Vector3.up * 1.8f * Mathf.SmoothStep(0, 1, t / LetGoFor));
                yield return null;
            }
            if (sound) sound.Stop();
            yield return new WaitForSeconds(.8f);
            scene.Stop();
            crane.transform.position += aside * 2.5f;                             // out of the way he drives off
        }

        // Otto, camera 01 and he are on one channel
        IEnumerator Seasons(RallyCar car)
        {
            Vector3 from = car.transform.position;
            while (Flat(car.transform.position - from).magnitude < 50) yield return null;
            yield return StoryTalk.Run("drive_seasons", 1, 2);
            yield return new WaitForSeconds(1.5f);
            yield return StoryTalk.Run("drive_seasons", 3, 5);
            StoryTalk.Thinking("Camera 01", true);
            yield return new WaitForSeconds(3);
            StoryTalk.Thinking("Camera 01", false);
            yield return StoryTalk.Run("drive_seasons", 6, 7);
            StoryStage.Sound("fan-spin-up", null, .35f);
            yield return StoryTalk.Run("drive_seasons", 8, 10);
            yield return StoryTalk.Run("drive_seasons", 11, 12);
            yield return new WaitForSeconds(1);
            StoryStage.Sound("earpiece-off");
            seasons = false;
        }

        bool seasons;
    }
}
