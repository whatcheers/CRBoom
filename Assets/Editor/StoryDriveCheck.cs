using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace CedarRally.EditorTools
{
    /// <summary>
    /// Headless check of the cars that drive themselves, and of the seat beside the driver, on the real streets.
    /// Unity -batchmode -projectPath (project) -executeMethod CedarRally.EditorTools.StoryDriveCheck.Batch -logFile (log). It ends by itself: 0 if every test passed.
    /// </summary>
    public static class StoryDriveCheck
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        const float MostSeconds = 85;                                             // of real time for all tests, the loading of the scene not counted
        const int StraightFrom = 28, StraightTo = 62;                             // points of the delivery route with no bend between them

        static RallyCar car;
        static Rigidbody body;
        static List<Vector3> route;
        static Action step;
        static Action<float> eachStep;                                            // what else moves in this test
        static readonly List<GameObject> props = new();
        static readonly Stopwatch watch = new();
        static int failed, passed;

        [MenuItem("Tools/Cedar Rally/Check Story Drive")]
        public static void Run()
        {
            failed = passed = 0;
            EditorSceneManager.OpenScene("Assets/Generated/Reduced/DowntownWalk.unity", OpenSceneMode.Single);
            route = StoryRoute.LoadResource("Campaign/delivery_route");
            if (route.Count < StraightTo) throw new Exception($"delivery_route has only {route.Count} points");
            car = null;
            foreach (var c in Object.FindObjectsByType<RallyCar>())
                if (!car && c.gameObject.activeInHierarchy) car = c; else c.gameObject.SetActive(false);
            if (!car) throw new Exception("No RallyCar in the scene");
            body = car.GetComponent<Rigidbody>();
            typeof(RallyCar).GetMethod("Start", Private).Invoke(car, null);
            // A delegate, so that an exception in it comes out as it is
            step = (Action)typeof(RallyCar).GetMethod("FixedUpdate", Private).CreateDelegate(typeof(Action), car);
            float power = car.power, top = car.topSpeed;

            var oldMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            watch.Restart();
            try
            {
                Test("route file", RouteFile);
                Test("arrival as the delivery Jeep", () => { car.power = .42f; car.topSpeed = 11; return Arrival(10); });
                car.power = power;
                car.topSpeed = top;
                Test("round a car in the lane", Round);
                Test("shut in", ShutIn);
                Test("wait for the follower", Follower);
                Test("ram a moving target", Ramming);
                Test("stop on impact", Impact);
                Test("release and drive", Released);
                Test("passenger", Passenger);
            }
            finally
            {
                Clean();
                car.power = power;
                car.topSpeed = top;
                Physics.simulationMode = oldMode;
            }
            Debug.Log($"[StoryDriveCheck] {passed} passed, {failed} failed, {watch.Elapsed.TotalSeconds:F0} s of real time");
            if (failed > 0) throw new Exception($"StoryDriveCheck: {failed} of {passed + failed} tests failed");
        }

        public static void Batch()
        {
            try { Run(); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }

        // ---------------------------------------------------------------- The frame round a test
        static void Test(string name, Func<string> what)
        {
            string says;
            bool ok = true;
            double from = watch.Elapsed.TotalSeconds;
            try { says = what(); }
            catch (Exception e) { ok = false; says = e is Failed ? e.Message : e.ToString(); }
            try { Clean(); }
            catch (Exception e) { ok = false; says += " | cleaning up: " + e; }
            if (ok) passed++; else failed++;
            Debug.Log($"[StoryDriveCheck] {(ok ? "PASS" : "FAIL")} {name}: {says} ({watch.Elapsed.TotalSeconds - from:F1} s)");
        }

        sealed class Failed : Exception { public Failed(string why) : base(why) { } }
        static void Need(bool ok, string why) { if (!ok) throw new Failed(why); }

        static void Clean()
        {
            eachStep = null;
            foreach (var d in car.GetComponents<StoryDrive>()) d.Release();
            foreach (var p in props) if (p) Object.DestroyImmediate(p);
            props.Clear();
            car.occupied = car.playerControl = car.reverse = false;
            car.throttle = car.brake = car.steer = car.handbrake = 0;
        }

        // Runs until this is true or the time is up, and says how long it took
        static float Go(float most, Func<bool> until = null)
        {
            float dt = Time.fixedDeltaTime, t = 0;
            while (t < most && (until == null || !until()))
            {
                if (watch.Elapsed.TotalSeconds > MostSeconds) throw new Failed($"out of real time after {t:F1} s of the drive, at {Here()}");
                eachStep?.Invoke(dt);
                step();
                Physics.Simulate(dt);
                t += dt;
            }
            return t;
        }

        static string Here() => $"({car.transform.position.x:F1}, {car.transform.position.y:F1}, {car.transform.position.z:F1})";
        static float Speed => Vector3.Dot(body.linearVelocity, car.transform.forward);
        static float Tilt => Vector3.Angle(car.transform.up, Vector3.up);
        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        static float Turn(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        static Vector3 Road(Vector3 at)
        {
            if (!Physics.Raycast(at + Vector3.up * 3, Vector3.down, out var hit, 10, Player.World, QueryTriggerInteraction.Ignore))
                throw new Failed($"no road under ({at.x:F1}, {at.y:F1}, {at.z:F1})");
            return hit.point;
        }

        static void Put(Vector3 at, Vector3 ahead)
        {
            Vector3 to = Road(at) + Vector3.up * (RallyCarSpawner.RideHeight + .1f);
            var turn = Quaternion.Euler(0, Turn(ahead), 0);
            car.transform.SetPositionAndRotation(to, turn);
            body.position = to;
            body.rotation = turn;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            car.ResetState();
            car.currentGear = 1;
            car.clutch = 1;
            Physics.SyncTransforms();
            car.brake = 1;
            Go(.6f);                                                              // down on its springs
            car.brake = 0;
        }

        static List<Vector3> Straight(int from = StraightFrom, int to = StraightTo) => route.GetRange(from, to - from + 1);
        static void PutAtStart(List<Vector3> way) => Put(way[0], way[1] - way[0]);

        static float Length(List<Vector3> way)
        {
            float far = 0;
            for (int i = 1; i < way.Count; i++) far += Flat(way[i] - way[i - 1]).magnitude;
            return far;
        }

        // How far to the side of the way
        static float Off(List<Vector3> way, Vector3 at)
        {
            float best = float.MaxValue;
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 leg = Flat(way[i] - way[i - 1]), off = Flat(at - way[i - 1]);
                best = Mathf.Min(best, (off - leg * Mathf.Clamp01(Vector3.Dot(off, leg) / Mathf.Max(.01f, leg.sqrMagnitude))).magnitude);
            }
            return best;
        }

        static (Vector3 at, Vector3 ahead) On(List<Vector3> way, float along)
        {
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 leg = way[i] - way[i - 1];
                float far = Flat(leg).magnitude;
                if (along <= far || i == way.Count - 1) return (way[i - 1] + leg * (along / far), Flat(leg).normalized);
                along -= far;
            }
            return default;
        }

        static GameObject Box(string name, Vector3 at, Vector3 ahead, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.localScale = size;
            go.transform.SetPositionAndRotation(Road(at) + Vector3.up * (size.y * .5f + .05f), Quaternion.LookRotation(ahead));
            props.Add(go);
            Physics.SyncTransforms();
            return go;
        }

        // ---------------------------------------------------------------- The tests
        static string RouteFile()
        {
            var a = StoryRoute.ParseJson("{\"points\": [[1, 2, 3], [-4.5, 5e0, 6]]}");
            var b = StoryRoute.ParseJson("[[1,2,3],\n[4,5,6],\n[7,8,9]]");
            Need(a.Count == 2 && Mathf.Approximately(a[1].x, -4.5f) && Mathf.Approximately(a[1].y, 5), $"points object read as {a.Count}");
            Need(b.Count == 3 && Mathf.Approximately(b[2].z, 9), $"list read as {b.Count}");
            Need(StoryRoute.ParseJson("").Count == 0, "nothing should give no points");
            return $"json 2 and 3 points, delivery route {route.Count} points, {Length(route):F0} m";
        }

        static string Arrival(float speed)
        {
            var way = new List<Vector3>();
            foreach (var p in route) { way.Add(p); if (way.Count > 1 && Length(way) >= 420) break; }
            PutAtStart(way);
            int told = 0, impacts = 0, stuck = 0;
            var d = StoryDrive.Along(car, way, speed);
            d.OnArrived += () => told++;
            d.OnImpact += _ => impacts++;
            d.OnStuck += () => stuck++;
            float off = 0, fastest = 0, tilt = 0;
            eachStep = _ =>
            {
                off = Mathf.Max(off, Off(way, car.transform.position));
                fastest = Mathf.Max(fastest, Speed);
                tilt = Mathf.Max(tilt, Tilt);
            };
            float took = Go(100, () => d.Arrived || d.Stuck);
            Go(1.5f);
            float gap = Flat(way[^1] - car.transform.position).magnitude;
            string says = $"{Length(way):F0} m in {took:F1} s, fastest {fastest:F1} m/s, at most {off:F1} m beside the points, tilt {tilt:F0} deg, "
                + $"stands {gap:F1} m from the end at {Speed:F2} m/s, point {d.WaypointIndex} of {way.Count - 1}, impacts {impacts}, stuck {stuck}, at {Here()}";
            Need(d.Arrived && told == 1 && gap < 2.5f && Mathf.Abs(Speed) < .3f && off < 4.5f && impacts == 0 && stuck == 0
                && d.WaypointIndex == way.Count - 1 && d.Progress == 1 && !d.Driving, says);
            return says;
        }

        static string Round()
        {
            var way = Straight(StraightFrom, StraightFrom + 8);
            PutAtStart(way);
            var (at, ahead) = On(way, 45);
            Box("Car in the lane", at, ahead, new Vector3(1.8f, 1.4f, 4.4f));
            int impacts = 0;
            var d = StoryDrive.Along(car, way, 9);
            string where = "";
            d.OnImpact += _ => { impacts++; where += $" [impact at {Here()}, {Flat(at - car.transform.position).magnitude:F1} m from the car in the lane, {Speed:F1} m/s]"; };
            float off = 0;
            eachStep = _ => off = Mathf.Max(off, Off(way, car.transform.position));
            float took = Go(35, () => d.Arrived || d.Stuck);
            string says = $"{Length(way):F0} m in {took:F1} s, went {off:F1} m to the side, impacts {impacts}, arrived {d.Arrived}, at {Here()}" + where;
            Need(d.Arrived && impacts == 0 && off > 1, says);
            return says;
        }

        static string ShutIn()
        {
            var way = Straight(StraightFrom, StraightFrom + 8);
            PutAtStart(way);
            var (at, ahead) = On(way, 22);
            Box("Wall across", at, ahead, new Vector3(30, 3, .6f));
            int stuck = 0;
            float back = 0;
            var d = StoryDrive.Along(car, way, 8);
            d.OnStuck += () => stuck++;
            eachStep = _ => back = Mathf.Min(back, Speed);
            float took = Go(35, () => d.Stuck);
            string says = $"stuck after {took:F1} s, backed off at up to {-back:F1} m/s first, told {stuck} times, at {Here()}";
            Need(d.Stuck && stuck == 1 && back < -.5f, says);
            return says;
        }

        static string Follower()
        {
            const float Gap = 25;
            var way = Straight();
            PutAtStart(way);
            var follower = new GameObject("Follower").transform;
            props.Add(follower.gameObject);
            follower.position = way[0];
            var d = StoryDrive.Along(car, way, 10);
            d.Follow(follower, Gap);
            float to() => Flat(car.transform.position - follower.position).magnitude;
            float began = Go(20, () => d.WaitingForFollower), at = to();
            float stood = began + Go(8, () => Mathf.Abs(Speed) < .3f), waits = to();
            Vector3 spot = car.transform.position;
            Go(3);
            float crept = Flat(car.transform.position - spot).magnitude;
            bool still = d.WaitingForFollower && d.Driving && !d.Stuck;
            eachStep = _ => follower.position = car.transform.position - car.transform.forward * 9;   // he has caught up, and stays close
            spot = car.transform.position;
            Go(5);
            float went = Flat(car.transform.position - spot).magnitude;
            string says = $"waits from {at:F1} m on (allowed {Gap}), stands after {stood:F1} s with him {waits:F1} m behind, crept {crept:F2} m in 3 s, then {went:F1} m in 5 s with him close";
            Need(at < Gap + 1 && waits < Gap + 25 && crept < .5f && still && !d.WaitingForFollower && went > 12, says);
            return says;
        }

        static string Ramming()
        {
            var way = Straight(StraightFrom, StraightFrom + 9);
            PutAtStart(way);
            var (at, ahead) = On(Straight(), Length(way) + 6);
            var target = Box("Target", at, ahead, new Vector3(1.8f, 1.5f, 4.2f));
            var rb = target.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            Vector3 from = target.transform.position, runs = ahead * 4 + Vector3.Cross(Vector3.up, ahead) * .8f;
            int told = 0;
            float ran = 0;
            var d = StoryDrive.Ram(car, way, target.transform, 15);
            d.OnArrived += () => told++;
            var recent = new Queue<float>();
            eachStep = dt =>
            {
                if (!d.Arrived) { recent.Enqueue(Speed); if (recent.Count > 10) recent.Dequeue(); }
                if (d.Progress < .5f || d.Arrived) return;                        // it drives off when it sees the car come
                ran += dt;
                target.transform.position = from + runs * ran;
                rb.position = target.transform.position;
            };
            float hit = 0;
            float took = Go(35, () => d.Arrived || d.Stuck);
            foreach (var x in recent) hit = Mathf.Max(hit, x);
            float far = Flat(target.transform.position - car.transform.position).magnitude;
            Go(3);
            string says = $"reached it after {took:F1} s at {hit:F1} m/s, {far:F1} m between the middles, it had run {(runs * ran).magnitude:F1} m, told {told} times, afterwards {Speed:F1} m/s and tilt {Tilt:F0} deg";
            Need(d.Arrived && told == 1 && hit > 7 && far < 6 && ran > .5f && Tilt < 40, says);
            return says;
        }

        static string Impact()
        {
            var way = Straight(StraightFrom, StraightFrom + 9);
            PutAtStart(way);
            var (at, ahead) = On(way, 60);
            var wall = Box("Wall", at, ahead, new Vector3(9, 4, .6f));
            var (hits, given) = (0, 0);
            float before = 0;
            bool ramBefore = car.GetComponent<CarRam>();
            var d = StoryDrive.Along(car, way, 12, false);
            d.StopOnImpact = true;
            d.OnImpact += c => { hits++; if (c != null) given++; };
            float took = Go(20, () => { if (hits == 0) before = Mathf.Max(before, Speed); return hits > 0; });
            bool ramGone = !car.GetComponent<CarRam>();
            Go(3);
            float front = Vector3.Dot(wall.transform.position - car.transform.position, ahead);
            float speed = body.linearVelocity.magnitude;
            string says = $"hit after {took:F1} s at {before:F1} m/s, stands at {speed:F2} m/s, {front:F1} m before the wall, tilt {Tilt:F0} deg, told {hits} times ({given} with a collision)";
            Need(hits == 1 && before > 8 && speed < .3f && front > 1 && front < 5 && Tilt < 15 && !d.Driving && !d.Arrived, says);
            Need(!ramBefore || ramGone, "CarRam stayed on, the wall would break: " + says);

            // The same car has to be of use afterwards
            d.Release();
            Need(!ramBefore || car.GetComponent<CarRam>(), "CarRam did not come back");
            string after = ByHand();
            return says + "; then " + after;
        }

        // Backwards and forwards by the pedals, the way a player's car goes
        static string ByHand()
        {
            Need(!car.GetComponent<StoryDrive>(), "the drive still holds the car");
            Need(!car.occupied && !car.playerControl, "the car is not empty");
            car.occupied = true;
            Vector3 spot = car.transform.position;
            car.reverse = true;
            car.throttle = .8f;
            Go(3);
            float back = Vector3.Dot(car.transform.position - spot, car.transform.forward);
            car.reverse = false;
            car.throttle = 0;
            car.brake = .4f;
            Go(1.5f);
            foreach (var p in props) if (p && p.name == "Wall") Object.DestroyImmediate(p);
            spot = car.transform.position;
            float yaw = car.transform.eulerAngles.y;
            car.brake = 0;
            car.throttle = 1;
            Go(3);
            float forward = Flat(car.transform.position - spot).magnitude;
            car.throttle = .2f;
            car.steer = .25f;
            Go(1);
            float turned = Mathf.DeltaAngle(yaw, car.transform.eulerAngles.y);
            string says = $"by hand {back:F1} m back in 3 s, {forward:F1} m forward in 3 s, {turned:F0} deg to the right in 1 s";
            Need(back < -1.5f && forward > 10 && turned > 5, says);
            return says;
        }

        static string Released()
        {
            var way = Straight(StraightFrom, StraightFrom + 12);
            PutAtStart(way);
            var d = StoryDrive.Along(car, way, 10);
            Go(6);
            float speed = Speed;
            Need(speed > 6, $"only {speed:F1} m/s after 6 s");
            d.Release();
            Need(!car.occupied, "still held after Release");
            car.occupied = true;
            car.brake = .3f;
            Go(4);
            Need(Mathf.Abs(Speed) < .5f, $"the brake did not stop it: {Speed:F1} m/s");
            car.brake = 0;
            car.occupied = false;                                                 // ByHand takes it over from empty
            return $"let go at {speed:F1} m/s, then " + ByHand();
        }

        // ---------------------------------------------------------------- The passenger
        static string Passenger()
        {
            var player = Object.FindAnyObjectByType<Player>();
            Need(player, "no Player in the scene");
            var walk = player.GetComponent<PlayerWalk>();
            foreach (var part in new MonoBehaviour[] { walk, player.GetComponent<PlayerRagdoll>(), player.GetComponent<PlayerCamera>(), player })
                part.GetType().GetMethod("Awake", Private).Invoke(part, null);
            typeof(Player).GetField("cars", Private).SetValue(player, new[] { car });
            player.keyboard = false;
            Need(Player.Instance == player, "the scene's player is not the local one");
            var stepToDoor = (Action<float>)typeof(PlayerWalk).GetMethod("Step", Private).CreateDelegate(typeof(Action<float>), walk);
            var die = (Action)typeof(Player).GetMethod("Die", Private).CreateDelegate(typeof(Action), player);
            var respawn = (Action<Vector3, float>)typeof(Player).GetMethod("Respawn", Private).CreateDelegate(typeof(Action<Vector3, float>), player);
            var keepSeat = (Action)typeof(Player).GetMethod("KeepSeat", Private).CreateDelegate(typeof(Action), player);

            var way = Straight();
            PutAtStart(way);
            var d = StoryDrive.Along(car, way, 0);
            Vector3 Beside(float side) => Road(car.transform.position + car.transform.right * side) + Vector3.up * .05f;
            void Stand(float side) { walk.Place(Beside(side), Vector3.zero); Physics.SyncTransforms(); }
            float Halt() { d.TargetSpeed = 0; return Go(8, () => Mathf.Abs(Speed) < .2f); }

            // Not asked in: the car is taken
            Stand(1.7f);
            player.UseCar();
            Need(player.Now == Player.State.OnFoot, "got into a car that did not ask him in");

            // Asked in, by the right door
            car.passengerInvite = true;
            player.UseCar();
            Need(player.Now == Player.State.GettingIn, $"did not go to the door: {player.Now}");
            Go(2.5f, () => { if (player.Now == Player.State.GettingIn) stepToDoor(Time.fixedDeltaTime); return player.Now != Player.State.GettingIn; });
            Need(player.IsPassenger && player.PassengerLocked && player.Car == car, $"not in the seat: {player.Now}, passenger {player.IsPassenger}, locked {player.PassengerLocked}");
            Need(car.occupied && !car.playerControl, "the car went to the passenger");
            Need(!player.chase || player.chase.passenger && player.chase.enabled && player.chase.car == car, "the camera does not sit beside the driver");

            // Under way: he goes along, cannot get out and cannot steer
            d.TargetSpeed = 9;
            Vector3 spot = car.transform.position;
            Go(4);
            player.UseCar();
            float rode = Flat(player.Position - spot).magnitude;
            Need(player.IsPassenger && rode > 10 && player.Position == car.transform.position, $"rode {rode:F1} m, passenger {player.IsPassenger}");
            Need(!player.TryTeleportTo(way[0]) && Flat(car.transform.position - way[0]).magnitude > 10, "he took the car along on a fast travel");
            Need(car.occupied && !car.playerControl, "the car went to the passenger under way");

            // Let out
            Halt();
            player.UseCar();
            Need(player.IsPassenger, "got out while locked");
            player.UnlockPassenger();
            player.UseCar();
            Need(player.Now == Player.State.OnFoot && !player.Car && !player.IsPassenger, $"did not get out: {player.Now}");
            float right = car.transform.InverseTransformPoint(player.transform.position).x;
            Need(car.occupied && !car.playerControl && d.Driving, "the car lost its driver when he got out");

            // Dead in the seat
            Need(player.BoardPassenger(car), "could not board again");
            d.TargetSpeed = 9;
            Go(3);
            die();
            Need(!player.IsPassenger && !player.PassengerLocked && !player.Car && player.Now != Player.State.InCar, $"still in the seat when dead: {player.Now}");
            spot = car.transform.position;
            Go(2);
            float alone = Flat(car.transform.position - spot).magnitude;
            Need(alone > 8 && car.occupied, $"the car did not drive on without him: {alone:F1} m in 2 s");
            Halt();
            respawn(Beside(-2.2f), 0);
            Need(player.Now == Player.State.OnFoot, $"not on his feet again: {player.Now}");

            // The driver lets go with him in it
            Need(player.BoardPassenger(car), "could not board a third time");
            d.Release();
            Need(player.IsPassenger && !player.PassengerLocked && !car.occupied && !car.passengerInvite, "Release left him locked in");
            player.UseCar();
            Need(player.Now == Player.State.OnFoot, "did not get out after Release");

            // The car goes, the way a new scene takes it
            Need(player.BoardPassenger(car), "could not board a fourth time");
            car.gameObject.SetActive(false);
            keepSeat();
            bool stands = player.Now == Player.State.OnFoot && !player.Car && !player.IsPassenger;
            car.gameObject.SetActive(true);
            Need(stands, $"left in a car that is gone: {player.Now}");
            return $"walked to the right door and sat, rode {rode:F1} m locked, got out {right:F1} m to the right, the car went on {alone:F1} m in 2 s after he died, let out by Release and by a car that vanished";
        }
    }
}
