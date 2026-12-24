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
        BreakableBuilding blocker, centre;

        void FindBuildings()
        {
            penford.Clear();
            blocker = centre = null;
            float a = 15, b = 15;
            foreach (var x in FindObjectsByType<BreakableBuilding>())
            {
                Vector3 middle = x.GetComponent<MeshRenderer>().bounds.center;
                if (Places.InPenford(middle)) penford.Add(x);
                float da = Flat(middle - Places.Blocker).magnitude, db = Flat(middle - Places.Centre).magnitude;
                if (da < a) { a = da; blocker = x; }
                if (db < b) { b = db; centre = x; }
            }
            Debug.Log($"CAMPAIGN Penford {penford.Count} buildings, obstruction {(blocker ? blocker.name : "none")}, data center {(centre ? centre.name : "none")}");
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
            Brief("CAMBOT V3", "A Flock camera got an AI chip. It will flatten the Tree of Five Seasons.");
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
                    Aim("Get to the other side.", near < -26 ? "SPACE  Jump the gap" : near < -1 ? "SHIFT + SPACE  Running jump" : "W + SPACE  Climb the fence");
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
                    Aim("Get behind the wheel.", "E  Get in");
                    if (Driving(jeep)) yield break;
                }
                else Aim(!HasCharges ? "Pick up the explosives." : "Find the launcher.");
            }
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
            Brief("01  CONTROLLED DEMOLITION", "\"It's free real estate.\"");
            home = Places.Floor(Places.OnCourse(1, Places.JeepAlong)) + Vector3.up * .1f;
            BreakableBuilding last = null;
            float next = 0;
            while (true)
            {
                yield return null;
                if (you.Dead) { yield return Restarting("Back to Penford."); yield break; }
                if (Time.time < next) continue;
                next = Time.time + .25f;
                Settle();
                var up = penford.Where(b => !Rubble.Fallen(b)).OrderBy(b => Flat(Top(b) - you.Position).sqrMagnitude).ToList();
                Marks.Clear();
                if (up.Count == 0) break;
                last = up[0];
                foreach (var b in up.Take(up.Count <= 6 ? 6 : 3)) Point(Top(b), "STILL STANDING");
                Aim("Level the Penford complex with C4.", $"{penford.Count - up.Count} of {penford.Count} down.   2  C4    LMB  Place    F  Detonate");
            }
            Aim("Penford is down.");
            float until = Time.time + 5;                                          // the last of it is still landing
            while (Time.time < until)
            {
                if (you.Dead) { yield return Restarting("Back to Penford."); yield break; }
                if (Time.time > next) { next = Time.time + .5f; Settle(); }
                yield return null;
            }
            // On the player's side of the last one, on top of the debris
            Vector3 middle = last ? last.GetComponent<MeshRenderer>().bounds.center : you.Position;
            Vector3 at = middle + Vector3.ClampMagnitude(Flat(you.Position - middle), last ? last.GetComponent<MeshRenderer>().bounds.extents.magnitude * .7f : 0);
            var chip = Chip.Drop(at);
            Aim("There is something in the debris.", "Pick up the chip.");
            while (!chip.Taken)
            {
                if (you.Dead) { yield return Restarting("Back to Penford."); yield break; }
                Marks.Clear();
                Point(chip.transform.position + Vector3.up * .6f, "AI CHIP", true);
                yield return null;
            }
            C5 = true;
            Done();
            Settle();
            Marks.Clear();
            Say("C5 now recognizes its owner.");
            yield return new WaitForSeconds(3);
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
        const string Dispatcher = "Quaker here. We've got another one. Dust yourself off and get back here.";
        /// <summary>Packages lost since the briefing.</summary>
        public static int Failures { get; private set; }

        IEnumerator Delivery()
        {
            Brief("02  WORLD'S WORST DELIVERY DRIVER", "\"Pick up at Quaker. Deliver to the Czech Museum. Keep upright.\"");
            Failures = 0;
            var route = Way("delivery_route");
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(route, 4.2f);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(route, 2);
            while (true)
            {
                // To the plant, in the Jeep
                Load = null;
                Route = null;
                while (true)
                {
                    yield return null;
                    Marks.Clear();
                    if (you.Dead) continue;
                    if (!Driving(jeep)) { Aim("Take the old Jeep to Quaker Oats.", "E  Get in"); Point(jeep.transform.position + Vector3.up * 2, "JEEP"); continue; }
                    bool there = Flat(jeep.transform.position - Places.Pickup).magnitude < 7;
                    Aim("Pick up at Quaker Oats.", there ? "Stop here." : "Stop at the loading spot.");
                    Point(Places.Pickup + Vector3.up * 2, "QUAKER OATS", true);
                    if (there && jeep.GetComponent<Rigidbody>().linearVelocity.magnitude < .8f) break;
                }
                home = Places.Floor(Places.Beside(Places.Pickup, Places.PickupYaw, -2.6f)) + Vector3.up * .1f;
                homeYaw = Places.PickupYaw;
                CampaignCars.Put(jeep, Places.Pickup, Places.PickupYaw);
                Load = TallLoad.On(jeep);
                Route = route;
                Say("Loaded. It leans before it goes. It just fits under I-380. Keep it clear of signals, street lights and skywalks.");
                bool lost = false;
                float still = 0;
                while (true)
                {
                    yield return null;
                    Marks.Clear();
                    if (!Load || Load.Lost) { lost = true; break; }
                    Point(Places.Dropoff + Vector3.up * 2, "CZECH MUSEUM", true);
                    if (!Driving(jeep)) Point(jeep.transform.position + Vector3.up * 2, "JEEP");
                    Aim("Deliver to the Czech Museum. Keep upright.", Driving(jeep) ? null : "E  Get in");
                    bool there = Flat(jeep.transform.position - Places.Dropoff).magnitude < 9;
                    still = there && !Load.Tipped && jeep.GetComponent<Rigidbody>().linearVelocity.magnitude < .8f ? still + Time.deltaTime : 0;
                    if (there) Aim("Stop here.");
                    if (still > 1) break;
                }
                Route = null;
                if (!lost) break;

                Failures++;
                Debug.Log($"CAMPAIGN package lost, failure {Failures}");
                yield return Launch();
                if (Failures > Tries) { Say(Dispatcher, true, 7); yield return new WaitForSeconds(4); Restart(Mission.Delivery); yield return null; yield break; }
            }
            Load.Deliver(Places.Floor(Places.Beside(jeep.transform.position, jeep.transform.eulerAngles.y, 2.6f)));
            Load = null;
            Done();
            Aim("Delivered.");
            Say("A Bomb Jeep is waiting at Quaker.");
            BombJeep.Supply(true);
            yield return new WaitForSeconds(6);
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
            if (Failures > Tries) yield break;                                    // still immune: the block is still coming down
            Say(Dispatcher, true, 7);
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
        const float LaneStep = 2.5f, LaneSweep = 9;
        static readonly float[] Offsets = { 0, 1, -1, 2, -2, 3, -3 };
        readonly List<Vector3> lane = new();                                      // the middle, every LaneStep
        readonly List<Vector3> open = new();                                      // the way through, once there is one
        readonly Collider[] inTheWay = new Collider[256];

        void MakeLane()
        {
            lane.Clear();
            for (int i = 1; i < Places.Lane.Length; i++)
            {
                Vector3 a = Places.Lane[i - 1], b = Places.Lane[i];
                float length = (b - a).magnitude;
                for (float s = 0; s < length; s += LaneStep) lane.Add(Vector3.Lerp(a, b, s / length));
            }
            lane.Add(Places.Lane[^1]);
        }

        Vector3 Side(int i)
        {
            Vector3 way = lane[Mathf.Min(i + 1, lane.Count - 1)] - lane[Mathf.Max(i - 1, 0)];
            return Vector3.Cross(Vector3.up, way).normalized;
        }

        bool Clear(int i, float offset, out Vector3 at)
        {
            at = Places.Floor(lane[i] + Side(i) * offset);
            int n = Physics.OverlapBoxNonAlloc(at + Vector3.up * 1.55f, new Vector3(1.25f, .95f, 1.2f), inTheWay, Quaternion.LookRotation(Vector3.Cross(Side(i), Vector3.up)), Player.World, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
                if (inTheWay[k].GetComponent<Piece>() || inTheWay[k].GetComponent<BreakableBuilding>()) return false;
            return true;
        }

        // How many of the stations are clear. All of them, each next to the last: open holds the way
        int Survey()
        {
            int clear = 0;
            var from = new int[lane.Count, Offsets.Length];
            var spots = new Vector3[lane.Count, Offsets.Length];
            bool through = true;
            for (int i = 0; i < lane.Count; i++)
            {
                bool any = false, joined = false;
                for (int k = 0; k < Offsets.Length; k++)
                {
                    from[i, k] = -1;
                    if (!Clear(i, Offsets[k], out spots[i, k])) continue;
                    any = true;
                    if (i == 0) { from[0, k] = k; joined = true; continue; }
                    for (int j = 0; j < Offsets.Length; j++)
                        if (from[i - 1, j] >= 0 && Mathf.Abs(Offsets[j] - Offsets[k]) <= 1.01f) { from[i, k] = j; joined = true; break; }
                }
                if (any) clear++;
                through &= joined;
            }
            open.Clear();
            if (!through) return Mathf.Min(clear, lane.Count - 1);
            int at = 0;
            while (from[lane.Count - 1, at] < 0) at++;
            for (int i = lane.Count - 1; i >= 0; i--) { open.Insert(0, spots[i, at]); at = from[i, at]; }
            return lane.Count;
        }

        // A blast in the lane turns the loose rubble round it to dust, so that it can be cleared
        void Sweep(Vector3 at, float radius)
        {
            if (lane.Count == 0 || !Rubble.Fallen(blocker)) return;
            foreach (var hit in Physics.OverlapSphere(at, radius, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit is MeshCollider || !hit.TryGetComponent(out Piece p) || !p.IsBroken || p.IsLatched) continue;
                Vector3 where = Flat(hit.bounds.center);
                foreach (var s in lane) if ((where - s).sqrMagnitude < LaneSweep * LaneSweep) { Explosive.Crumble(p); break; }
            }
        }

        const float Over = 2;                                                     // m its pieces must travel towards the data center, on average

        // The building in the way takes the data center with it if it goes over that way. Any other way and he has to finish the job himself
        IEnumerator Topple()
        {
            while (blocker && !blocker.Ready && !blocker.Collapsed) yield return null;
            if (!blocker || !blocker.Graph || !centre) yield break;
            var pieces = blocker.Graph.pieces.Where(p => p).ToArray();
            var stood = pieces.Select(p => p.Box.bounds.center).ToArray();
            Vector3 to = Flat(centre.GetComponent<MeshRenderer>().bounds.center - blocker.GetComponent<MeshRenderer>().bounds.center).normalized;
            while (!Rubble.Fallen(blocker)) yield return null;
            float gone = 0;
            for (float until = Time.time + 5; Time.time < until && gone < Over;)
            {
                yield return new WaitForSeconds(.2f);
                float sum = 0;
                int n = 0;
                for (int i = 0; i < pieces.Length; i++)
                    if (pieces[i]) { sum += Vector3.Dot(pieces[i].Box.bounds.center - stood[i], to); n++; }
                if (n > pieces.Length / 5) gone = Mathf.Max(gone, sum / n);
            }
            Debug.Log($"CAMPAIGN the building went {gone:0.0} m towards the data center");
            if (gone < Over || Rubble.Fallen(centre)) yield break;
            centre.Prepare();
            while (centre && !centre.Ready) yield return null;
            for (int i = 0; i < 12 && !Rubble.Fallen(centre); i++)
            {
                var hit = centre.Graph.pieces.Where(p => p && !p.IsBroken).OrderBy(p => p.kind == PieceKind.Column ? 0 : 1).ThenBy(p => p.floor)
                    .ThenBy(p => Vector3.Dot(p.Box.bounds.center, to)).FirstOrDefault();
                if (!hit) yield break;
                Explosive.Damage(hit.Box.bounds.center, 14, 1200, 4, centre.Graph, to);
                yield return new WaitForSeconds(.45f);
            }
        }

        static IEnumerator Arrival(Ambulance a)
        {
            while (a && !a.There) yield return null;
            if (a) Say("The ambulance has reached Mercy hospital.");
        }

        IEnumerator Renewal()
        {
            Brief("03  URBAN RENEWAL", "\"Clear a route for emergency vehicles. Take out a data center.\"");
            home = Places.Floor(Places.Beside(Places.Site, Places.SiteYaw, -2.6f)) + Vector3.up * .1f;
            homeYaw = Places.SiteYaw;
            MakeLane();
            // On from the blocked block, by the streets, to the doors of Mercy
            var onward = Way("ambulance_route");
            Route = lane.TakeWhile(p => Flat(p - onward[0]).magnitude > 4).Concat(onward).ToList();
            StartCoroutine(Topple());
            var ambulance = Ambulance.Wait(Places.Floor(lane[0]), Quaternion.LookRotation(lane[1] - lane[0]));
            Vector3 debris = Places.Centre;
            float extent = centre ? Flat(centre.GetComponent<MeshRenderer>().bounds.extents).magnitude * .6f : 0;
            while (true)
            {
                yield return new WaitForSeconds(.5f);
                Marks.Clear();
                bool a = Rubble.Fallen(blocker), b = Rubble.Fallen(centre);
                if (!a) Point(Top(blocker), "IN THE WAY");
                if (!b) Point(Top(centre), "DATA CENTER");
                if (!a) { Aim(b ? "Bring down the building in the way." : "Drop the building in the way onto the data center.", "It falls towards the side you blow out."); continue; }
                int clear = Survey();
                bool way = clear == lane.Count;
                if (way && b) break;
                if (!way) Point(ambulance.transform.position + Vector3.up * 3, "AMBULANCE", true);
                Aim(b ? "Clear the street. The ambulance has to get to Mercy hospital." : way ? "The route is clear. Finish the data center." : "Finish the data center and clear the street.",
                    $"Route {clear * 100 / lane.Count}% clear.   Blast the loose rubble with C5 or a Bomb Jeep to clear it.");
            }
            Marks.Clear();
            Route = null;
            Aim("The route is clear.", "The ambulance is on its way to Mercy hospital.");
            ambulance.Go(open, onward);
            StartCoroutine(Arrival(ambulance));
            yield return new WaitForSeconds(6);
            var chips = new List<Chip>();
            Vector3 near = debris + Vector3.ClampMagnitude(Flat(you.Position - debris), extent);
            for (int i = 0; i < 5; i++) chips.Add(Chip.Drop(near + Quaternion.Euler(0, i * 72, 0) * Vector3.forward * (1.2f + i * .5f)));
            while (!chips.Any(c => c.Taken))
            {
                yield return null;
                Marks.Clear();
                if (you.Dead) continue;
                Aim("Search the data center wreckage.", "Pick up the chips.");
                Point(near + Vector3.up * 2, "AI CHIPS", true);
            }
            foreach (var c in chips) if (c && !c.Taken) Destroy(c.gameObject);      // a handful
            endless = HasLauncher = true;
            Done();
            Marks.Clear();
            you.Loadout.Select(Weapon.Rockets);
            Aim("Hold the mouse button.");
            Say("AI has determined that you still have rockets.");
            yield return new WaitForSeconds(8);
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
                Brief("04  A SMALL DEMONSTRATION", "\"Find the nuke cannon on Mount Trashmore.\"");
                yield return ClarionSite.Build();
                shellAt = null;
                while (shellAt == null)
                {
                    yield return null;
                    Marks.Clear();
                    if (you.Dead) continue;
                    if (you.Now == Player.State.Artillery)
                    {
                        Aim("Fire at the area around the old Clarion.", "It is far to the left, past the end of the map.");
                        Point(Places.Clarion + Vector3.up * 40, "OLD CLARION");
                        continue;
                    }
                    bool close = Off(Places.HillPin) < 170;
                    Aim("Find the nuke cannon on Mount Trashmore.", close ? "It is somewhere near the top." : null);
                    if (!close) Point(Places.Floor(Places.HillPin) + Vector3.up * 20, "MOUNT TRASHMORE");
                }
                Aim(null);
                Marks.Clear();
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
                Say("He walks to the Tree of Five Seasons.", false, 9);
                while (!CamBotRaid.Arrived && !CamBotRaid.Won && CamBotRaid.Bot)
                {
                    yield return null;
                    Aim("Get ready: a Bomb Jeep, a rigged building or a rooftop.", $"He is {CamBotRaid.ToTree:0} m from the tree.");
                    Marks.Clear();
                    Point(FiveSeasonsTree.Position + Vector3.up * 14, "TREE OF FIVE SEASONS", true);
                    if (BombJeep.All.Count > 0 && BombJeep.All[0]) Point(BombJeep.All[0].transform.position + Vector3.up * 3, "BOMB JEEP", true);
                    if (CamBotRaid.Bot) Point(CamBotRaid.Bot.Position + Vector3.up * 100, "CAMBOT");
                }
                prepared = Save();
            }
            Marks.Clear();
            Aim("Break his eye three times before he reaches the tree.", "Drop a building on him, or strip his armor and hit a bare knee. When the eye opens, hold the mouse.");
            while (!CamBotRaid.Won && !CamBotRaid.TreeDown && CamBotRaid.Bot) yield return null;
            if (!CamBotRaid.Won)
            {
                Aim("The tree is down.");
                yield return new WaitForSeconds(6);
                Restart(Mission.Demonstration);
                yield return null;
                yield break;
            }
            Aim(null);
            yield return new WaitForSeconds(6);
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
