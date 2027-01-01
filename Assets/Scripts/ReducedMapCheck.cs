using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    // Opt-in standalone smoke test. Add -wave4Check for the northeast expansion checks.
    public sealed class ReducedMapCheck : MonoBehaviour
    {
        bool failed;
        PlayableArea area;
        Player player;
        PlayerWalk walk;
        PlayerCamera view;
        Rect bounds;
        PlayableRegion.Edge[] edges;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!Environment.GetCommandLineArgs().Contains("-reducedMapCheck")) return;
            var check = new GameObject("Reduced map check");
            DontDestroyOnLoad(check);
            check.AddComponent<ReducedMapCheck>();
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Watchdog());
            yield return new WaitForSecondsRealtime(.7f);
            area = PlayableArea.Active;
            player = Player.Instance;
            if (!Check(area && player, "generated scene and player loaded"))
            {
                Finish();
                yield break;
            }
            bounds = PlayableArea.ReducedBounds;
            edges = area.Shape.Edges;
            player.keyboard = false;
            walk = player.GetComponent<PlayerWalk>();
            view = player.GetComponent<PlayerCamera>();
            var start = player.Position;
            int carCount = player.AllCars.Length;
            Check(PlayableArea.Contains(start) && Vector3.Distance(start, player.DowntownStart) < 2f, $"downtown start {start}");
            Check(carCount > 0 && player.AllCars.All(c => PlayableArea.Contains(c.transform.position)), $"in-bounds rally cars {carCount}");
            Check(player.TryTeleportTo(player.DowntownStart, 320f, nearLandmark: true), "valid Alliant Tower arrival");
            Vector3 before = player.Position;
            Check(!player.TryTeleportTo(new Vector3(bounds.xMax + 1f, 0, bounds.center.y)) &&
                  player.Position == before, "out-of-bounds travel rejected without movement");
            foreach (var edge in edges)
            {
                var past = edge.Point(edge.Middle, -3f);
                Check(!PlayableArea.Contains(past) && !player.TryTeleportTo(past) && player.Position == before &&
                      PlayableArea.Contains(PlayableArea.Clamp(past, 2.6f)), $"outside the {Name(edge)} edge is out of bounds");
            }
            Check(!player.TryTeleportTo(new Vector3(-20f, 0, -25f)) && player.Position == before,
                "roof pin rejected as an exact map click");
            Check(FindRiver(out var water) && !player.TryTeleportTo(water) && player.Position == before,
                $"Cedar River travel rejected at {water}");
            var pins = GameHUD.Landmarks.Where(l => PlayableArea.Contains(l.XZ.x, l.XZ.y)).ToArray();
            foreach (var pin in pins)
            {
                var p = pin.Name == "Alliant Tower" ? player.DowntownStart : new Vector3(pin.XZ.x, 0f, pin.XZ.y);
                Check(player.TryTeleportTo(p, pin.Yaw, nearLandmark: true), $"landmark arrival {pin.Name} at {player.Position}");
            }
            if (Environment.GetCommandLineArgs().Contains("-wave4Check"))
            {
                Check(pins.Length == 23, $"visible fast-travel destinations {pins.Length}");
                yield return Wave4();
                Finish();
                yield break;
            }
            player.TryTeleportTo(player.DowntownStart, 320f, nearLandmark: true);
            yield return CaptureMap();

            var contact = player.gameObject.AddComponent<ReducedMapContact>();
            foreach (var edge in edges)
                yield return WalkEdge(edge, contact);
            yield return DriveEdges();
            yield return CheckRooms();

            yield return SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().name);
            yield return new WaitForSecondsRealtime(.5f);
            var restarted = Player.Instance;
            Check(PlayableArea.Active && restarted && restarted != player &&
                  Vector3.Distance(restarted.Position, start) < 2f && restarted.AllCars.Length == carCount && !GameHUD.MapOpen,
                "restart restored downtown start, cars and map state");
            Finish();
        }

        IEnumerator Wave4()
        {
            var roots = SceneManager.GetActiveScene().GetRootGameObjects()
                .Where(g => g.name == "downtown_cedar_rapids" || g.name.StartsWith("CityTile_tile_")).ToArray();
            var land = new HashSet<Transform>(area.LandingSurfaces.Select(c => c.transform.root));
            Check(roots.Length == 23 && roots.Select(g => g.name).Distinct().Count() == 23 &&
                  roots.All(g => g.activeInHierarchy && land.Contains(g.transform)), $"tiles with landing surfaces {roots.Length}");
            double km2 = area.Shape.Rects.Sum(r => (double)r.width * r.height) / 1e6;
            Check(Math.Abs(km2 - 59.569727) < .00001, $"playable area {km2:F6} km2");
            // Counts in the last reduced scene before the perimeter was opened. Check each root separately:
            // a new building exposed by moving the perimeter must not mask a loss on another tile.
            var baseline = new (string tile, int count)[]
            {
                ("downtown", 523), ("west", 3300), ("east", 2609), ("south", 2546), ("southwest", 2600),
                ("southeast", 444), ("jonespark", 848), ("vanvechten", 249), ("prairiepark", 132),
                ("southridge", 129), ("moyna", 9), ("sacfox", 32), ("oldriver", 0), ("bowlingsw", 1456),
                ("us30west", 57), ("prairiecreek", 62), ("worthington", 12), ("collegefarms", 0), ("woodmoor", 0)
            };
            int Buildings(string tile)
            {
                string id = tile == "downtown" ? "downtown_cedar_rapids" : "CityTile_tile_" + tile;
                var root = roots.FirstOrDefault(g => g.name == id);
                return root ? root.GetComponentsInChildren<BreakableBuilding>(true).Length : -1;
            }
            foreach (var (tile, count) in baseline)
            {
                int actual = Buildings(tile);
                Check(actual >= count, $"{tile} buildings {actual} (previously {count})");
            }
            foreach (var tile in new[] { "vernonheights", "erskine", "lincolnheights", "moundview" })
            {
                int actual = Buildings(tile);
                Check(actual > 0, $"{tile} buildings {actual}");
            }

            // OSM road centre lines. Travel east along Mount Vernon Road, north on each side street.
            const float h = PlayableArea.HalfTile;
            var routes = new (string name, float x, float z, float yaw)[]
            {
                ("Mount Vernon Road at East", 3*h, 7.90f, 92.06f),
                ("Mount Vernon Road at Erskine", 5*h, -16.52f, 91.03f),
                ("Mount Vernon Road at Lincoln Heights", 7*h, -11.90f, 89.95f),
                ("1st Avenue West", -975f, -309.21f, 244.27f),
                ("F Avenue NW", -975f, 222.42f, 270.65f),
                ("E Avenue NW", -975f, 107.87f, 270.85f),
                ("8th Avenue SW", -975f, -954.15f, 270.86f),
                ("15th Avenue SW", -975f, -1570.81f, 270.79f),
                ("16th Avenue SW", -975f, -1688.61f, 90.93f),
                ("Wilson Avenue SW", -975f, -2325.68f, 271.01f),
                ("Rockford Road SW", -1306.83f, -h, 192.9f),
                ("15th Street SW", -1965.64f, -h, 180f),
                ("26th Street", 3060.65f, -h, -.3f),
                ("42nd Street", 4902.35f, -h, .02f),
                ("44th Street", 5699.15f, -h, .08f),
                ("12th Street SE at Mound View", 901.35f, h, 322.7f),
                ("3rd Avenue SE at Mound View", 1130.13f, h, 52.2f),
                ("15th Street SE at Mound View", 1445.5f, h, 359.4f),
                ("19th Street SE at Mound View", 2076.27f, h, 359.6f)
            };
            foreach (var route in routes)
                yield return Traverse(route.name, new Vector3(route.x, 0, route.z), route.yaw, null);
            var car = player.AllCars.FirstOrDefault(c => c && c.isActiveAndEnabled && !c.occupied);
            if (!Check(car, "available rally car for northeast drive")) yield break;
            player.SetSeat(car);
            foreach (var route in routes)
                yield return Traverse(route.name, new Vector3(route.x, 0, route.z), route.yaw, car);
        }

        IEnumerator Traverse(string road, Vector3 seam, float yaw, RallyCar car)
        {
            string mode = car ? "drive" : "walk";
            var heading = Quaternion.Euler(0, yaw, 0);
            var forward = heading * Vector3.forward;
            var start = seam - forward * (car ? 12f : 6f);
            if (!Check(area.TryLanding(start, heading, car, out var ground), $"{mode} approach to {road} at {start}")) yield break;
            var actor = car ? car.gameObject : player.gameObject;
            if (!actor.TryGetComponent(out ReducedMapContact contact)) contact = actor.AddComponent<ReducedMapContact>();
            contact.ResetContact();
            var body = car ? car.GetComponent<Rigidbody>() : null;
            if (car)
            {
                car.ResetState();
                body.position = ground + Vector3.up * (RallyCarSpawner.RideHeight + .03f);
                body.rotation = heading;
                body.linearVelocity = forward * 11f;
                body.angularVelocity = Vector3.zero;
                car.throttle = .6f;
                car.brake = car.steer = car.handbrake = 0f;
            }
            else
            {
                if (!Check(player.TryTeleportTo(ground, yaw), $"walk start on {road}")) yield break;
                walk.move = Vector2.up;
            }
            float stop = Time.time + 4f;
            var tick = new WaitForFixedUpdate();
            Vector3 position = ground;
            bool supported = false;
            while (Time.time < stop && !contact.Hit)
            {
                yield return car ? tick : null;
                position = car ? body.position : player.Position;
                if (!PlayableArea.Contains(position)) break;
                float distance = Vector3.Dot(position - seam, forward);
                if (Mathf.Abs(distance) < 1f)
                    supported |= car ? car.GroundedWheelCount >= 2 : walk.Grounded;
                if (distance >= 5f) break;
            }
            if (car) car.throttle = 0;
            else walk.move = Vector2.zero;
            Check(!contact.Hit && supported && PlayableArea.Contains(position) &&
                  Vector3.Dot(position - seam, forward) >= 5f &&
                  (car ? player.Car == car : player.Now == Player.State.OnFoot),
                  $"{mode} across {road} from {ground} to {position} supported={supported} barrier={contact.Hit}");
        }

        bool FindRiver(out Vector3 position)
        {
            var river = RiverPhysics.Instance;
            for (int x = -200; x < 350; x += 10)
            for (int z = -650; z < 50; z += 10)
            {
                var point = new Vector3(x, 0, z);
                if (!river || !river.SampleWaterY(point, out float waterY)) continue;
                var probe = point + Vector3.up * 200;
                if (Physics.Raycast(probe, Vector3.down, out var hit, 350f, Player.World) && hit.point.y > waterY + .1f)
                    continue;
                position = point;
                return true;
            }
            position = default;
            return false;
        }

        static IEnumerator CaptureMap()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-reducedMapOutput");
            if (index < 0 || index + 1 >= args.Length) yield break;
            string folder = args[index + 1];
            Directory.CreateDirectory(folder);
            yield return new WaitForEndOfFrame();
            Capture(Path.Combine(folder, "reduced-minimap.png"));
            yield return null;
            GameHUD.MapOpen = true;
            yield return new WaitForEndOfFrame();
            Capture(Path.Combine(folder, "reduced-full-map.png"));
            yield return null;
            GameHUD.MapOpen = false;
        }

        static void Capture(string path)
        {
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            try
            {
                tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally { Destroy(tex); }
        }

        static string Name(PlayableRegion.Edge edge) => $"{edge.Name.ToLowerInvariant()} ({edge.Plane:F0})";

        IEnumerator WalkEdge(PlayableRegion.Edge edge, ReducedMapContact contact)
        {
            float min = edge.Start, max = edge.End;
            var outward = -edge.InwardWay;
            var heading = Quaternion.LookRotation(outward);
            int attempts = 0;
            for (float along = min + 30f; along < max - 30f; along += 19f)
            {
                var boundary = edge.Point(along);
                if (!area.TryLanding(boundary - outward * 5f, heading, null, out var ground) ||
                    !area.TryLanding(boundary - outward * .8f, heading, null, out var rim) ||
                    Mathf.Abs(rim.y - ground.y) > 1.5f ||
                    Physics.Raycast(ground + Vector3.up, outward, 4.5f, Player.World)) continue;

                player.TryTeleportTo(ground, heading.eulerAngles.y);
                contact.ResetContact();
                view.Face(heading.eulerAngles.y);
                walk.move = Vector2.up;
                walk.run = true;
                float stop = Time.time + 2.3f;
                bool inside = true;
                while (Time.time < stop && !contact.Hit)
                {
                    yield return null;
                    inside &= PlayableArea.Contains(player.Position);
                }
                walk.move = Vector2.zero;
                walk.run = false;
                if (inside && contact.Hit && Vector3.Distance(player.Position, ground) > 2f)
                {
                    Check(true, $"walk {Name(edge)} physical contact with {contact.Hit.name} at {player.Position}");
                    yield break;
                }
                if (++attempts == 4) break;
            }
            Check(false, $"walk {Name(edge)} physical contact while staying inside");
        }

        IEnumerator DriveEdges()
        {
            var car = player.AllCars[0];
            var body = car.GetComponent<Rigidbody>();
            var contact = car.gameObject.AddComponent<ReducedMapContact>();
            player.TryTeleportTo(player.DowntownStart, 320f, nearLandmark: true);
            Vector3 carDoor = car.transform.TransformPoint(new Vector3(-1.5f, 0, 0));
            player.TryTeleportTo(carDoor, car.transform.eulerAngles.y);
            yield return null;
            player.UseCar();
            yield return new WaitForSeconds(1.3f);
            bool entered = Check(player.Car == car, "entered existing rally car");
            if (!entered) car.occupied = true;
            var closures = area.GetComponentsInChildren<BoxCollider>().Where(c => c.name.StartsWith("Road closure")).ToArray();
            bool interstate = false;
            foreach (var edge in edges)
            {
                var outward = -edge.InwardWay;
                bool upright = edge.Side < 2;
                bool On(Vector3 c) => Mathf.Abs((upright ? c.x : c.z) - edge.Plane) < 4f && (upright ? c.z : c.x) >= edge.Start && (upright ? c.z : c.x) <= edge.End;
                var exits = closures.Where(c => On(c.bounds.center))
                    .OrderBy(c => Mathf.Abs(c.bounds.center.x + 230f)).ToArray();
                if (exits.Length == 0) { Debug.Log($"REDUCED MAP NOTE no road leaves by the {Name(edge)} edge"); continue; }
                bool contacted = false;
                foreach (var closure in exits)
                {
                    Vector3 end = closure.bounds.center - Vector3.up * closure.bounds.extents.y;
                    bool i380 = edge.Side == 2 && end.x > -270f && end.x < -120f;
                    Quaternion heading = Quaternion.LookRotation(outward);
                    if (!area.TryLanding(end - outward * 15f, heading, car, out var ground) ||
                        !area.TryLanding(end - outward * 5f, heading, car, out var approach) ||
                        Mathf.Abs(approach.y - ground.y) > 1f ||
                        Physics.Raycast(ground + Vector3.up, outward, 11f, Player.World)) continue;

                    body.position = ground + Vector3.up * (RallyCarSpawner.RideHeight + .03f);
                    body.rotation = heading;
                    body.linearVelocity = outward * 32f;
                    body.angularVelocity = Vector3.zero;
                    car.throttle = 1f;
                    car.brake = car.steer = car.handbrake = 0f;
                    contact.ResetContact();
                    float stop = Time.time + 1.15f;
                    bool inside = true;
                    while (Time.time < stop)
                    {
                        yield return new WaitForFixedUpdate();
                        inside &= PlayableArea.Contains(body.position);
                    }
                    car.throttle = 0;
                    if (!inside || !contact.Hit || contact.Speed < 10f) continue;
                    Check(true, $"drive {Name(edge)} {(i380 ? "I-380 " : "")}contact with {contact.Hit.name} at {contact.Speed:F1} m/s");
                    interstate |= i380;
                    contacted = true;
                    break;
                }
                if (!contacted) Check(false, $"drive {Name(edge)} physical contact while staying inside");
            }
            Check(interstate, "I-380 exit contact at speed");
        }

        IEnumerator CheckRooms()
        {
            var building = FindObjectsByType<BreakableBuilding>()
                .Where(b => !b.core && b.interior && b.interior.at.Length > 0)
                .OrderBy(b => b.interior.at.Length)
                .FirstOrDefault();
            if (!Check(building, "retained furnished downtown building")) yield break;
            building.Prepare();
            float stop = Time.realtimeSinceStartup + 12f;
            while (!building.Ready && Time.realtimeSinceStartup < stop) yield return null;
            if (!Check(building.Ready && !building.interior.rooms.enabled, $"{building.name} split swapped to attached rooms")) yield break;

            var room = building.Graph.GetComponentsInChildren<MeshRenderer>()
                .FirstOrDefault(r => r.name == building.interior.rooms.name && r.GetComponentInParent<Piece>()?.kind == PieceKind.Slab);
            if (!Check(room, $"{building.name} room renderer attached to a slab")) yield break;
            var slab = room.GetComponentInParent<Piece>();
            Vector3 world = room.transform.position;
            Vector3 local = room.transform.localPosition;
            slab.Break(Vector3.up * 2f);
            yield return new WaitForSeconds(.25f);
            Check(slab.Body && room.GetComponentInParent<Piece>() == slab && room.transform.localPosition == local &&
                  Vector3.Distance(room.transform.position, world) > .05f, $"{building.name} rooms moved with the released floor");
        }

        bool Check(bool pass, string detail)
        {
            failed |= !pass;
            Debug.Log($"REDUCED MAP {(pass ? "PASS" : "FAIL")} {detail}");
            return pass;
        }

        void OnLog(string message, string trace, LogType type)
        {
            if (type == LogType.Exception) failed = true;
        }

        IEnumerator Watchdog()
        {
            float limit = 100f + 15f * Mathf.Max(0, PlayableArea.Region.Edges.Length - 4);
            yield return new WaitForSecondsRealtime(limit);
            Check(false, $"verification exceeded {limit:F0} seconds");
            Finish();
        }

        void Finish()
        {
            Application.logMessageReceived -= OnLog;
            Debug.Log($"REDUCED MAP RESULT {(failed ? "FAIL" : "PASS")}");
            Application.Quit(failed ? 1 : 0);
        }
    }
}
