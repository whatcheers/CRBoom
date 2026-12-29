using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // Greene Square: Otto's groundbreaking, the building across the road, the ambulance, and what falls out of his pocket at Mercy
    public partial class Campaign
    {
        const float Clearance = 34, Flight = 2.3f, Settles = 6.5f;                // m from the church; s Otto is in the air; s the fallen building is watched
        const float SignYaw = 232.6f;                                             // out from the church to the road. The lettering is on the model's local front, and Prop turns it round once more
        // On the way to Mercy: the user's three marks and 21 more (Resources/Campaign/route_debris.json, from fixes_staging/dec26b/job_b)
        [System.Serializable] class DebrisSpot { public float x, y, z; public string size; }
        [System.Serializable] class DebrisSpots { public DebrisSpot[] debris; }
        const int DebrisMarks = 4;                                                // the nearest heaps that are pointed at
        const float FallenHalf = 27;                                              // m of the street each way that the neighbour lies on
        GameObject hidden;                                                        // Building 019, while the story's building stands in for it
        BreakableBuilding neighbour;
        Blockage fallen;                                                          // the stretch of street under it
        bool tipped;

        void LeaveGreene()
        {
            if (hidden)
            {
                hidden.SetActive(true);
                if (tipped && hidden.TryGetComponent(out BreakableBuilding own)) Rubble.Flatten(own);   // it did come down
            }
            hidden = null;
            if (neighbour) TakeAway(neighbour.Graph, neighbour.name + " (pieces)");
            neighbour = null;
            fallen = null;
            RestoreShadows();
            tipped = false;
        }

        // Its rubble goes too. What came to rest was drawn as one mesh for many pieces, and has to be taken out of that first
        static void TakeAway(StructureGraph graph, string name)
        {
            foreach (var root in graph ? new[] { graph.transform } : FindObjectsByType<Transform>().Where(t => !t.parent && t.name == name).ToArray())   // no graph: it was still being cut up
            {
                if (DebrisManager.Instance)
                    foreach (var p in root.GetComponentsInChildren<Piece>(true)) { DebrisManager.Instance.Unbatch(p); DebrisManager.Instance.Forget(p); }
                Destroy(root.gameObject);
            }
        }

        IEnumerator Renewal()
        {
            // He may come straight from the drive, or start here
            if (Off(Places.AmbulanceJeep) > 60)
            {
                if (you.Now == Player.State.InCar) you.Eject(Vector3.zero);
                CampaignCars.Put(jeep, Places.AmbulanceJeep, 322.9f);
                you.Respawn(Places.Floor(Places.Beside(Places.AmbulanceJeep, 322.9f, -2.6f)) + Vector3.up * .1f, 52.6f);
            }
            List<Vector3> direct = StoryRoute.LoadResource("Campaign/route_direct"), arrive = StoryRoute.LoadResource("Campaign/route_otto_charge");
            if (direct == null || arrive == null) { Debug.LogError("CAMPAIGN no way to Mercy"); yield break; }
            foreach (var way in new[] { direct, arrive.Skip(Mathf.Max(0, arrive.Count - 40)).ToList() })
            {
                if (ParkedCarManager.Instance) ParkedCarManager.Instance.Clear(way, 4.2f);
                if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Clear(way, 2);
            }
            home = Places.Floor(Places.SafeSpot) + Vector3.up * .1f;
            homeYaw = 38;
            var church = FindObjectsByType<BreakableBuilding>().FirstOrDefault(b => b.name == "First Presbyterian Church");
            bool blown = At(Act.Mercy);
            if (blown) Rubble.Flatten(church);
            else if (church && !Rubble.Fallen(church)) church.Prepare();               // cut now, so that nothing stutters at the bang
            Neighbour();

            // The groundbreaking
            var otto = StoryPerson.Spawn("Otto", "Otto", Places.Floor(Places.MuseumSign + Quaternion.Euler(0, SignYaw, 0) * new Vector3(1.9f, 0, 1.2f)), 52.6f, 1.03f);
            if (!otto) yield break;
            var sign = StoryStage.Prop("MuseumSign", Places.MuseumSign, SignYaw + 180);
            sign.name = "Data center sign";
            if (blown)
            {
                foreach (var c in sign.GetComponentsInChildren<Collider>()) Destroy(c);
                sign.transform.SetPositionAndRotation(Places.Floor(Places.SignLands), Quaternion.Euler(0, SignYaw + 180, 6));      // from over there the road is the other way
                otto.transform.SetPositionAndRotation(Places.Floor(Places.OttoLands), Quaternion.Euler(0, 100, 0));
                otto.Now = StoryPerson.Pose.Lie;
                StandAt(Places.SafeSpot, 38);
            }
            else yield return Groundbreaking(church, otto, sign);

            // The ambulance, the building, and the heaps on the one way through
            var ambulance = Ambulance.Wait(Places.Floor(arrive[Mathf.Max(0, arrive.Count - 24)]), Quaternion.LookRotation(Flat(arrive[^1] - arrive[Mathf.Max(0, arrive.Count - 24)])));
            var last = arrive.Skip(Mathf.Max(0, arrive.Count - 24)).Where(p => Flat(p - Places.AmbulanceSpot).magnitude > 9).ToList();
            last.Add(Places.AmbulanceSpot);
            ambulance.Go(last, new[] { Places.AmbulanceSpot });
            StoryTalk.Play("ceremony_wait");
            for (float until = Time.time + 45; !ambulance.There && Time.time < until;) yield return null;
            ambulance.transform.SetPositionAndRotation(Places.Floor(Places.AmbulanceSpot), Quaternion.Euler(0, Places.AmbulanceYaw, 0));
            var medic = StoryPerson.Spawn("Medic", "Medic", Places.Floor(Places.Beside(Places.AmbulanceSpot, Places.AmbulanceYaw, 1.8f)), 200);
            yield return Aboard(otto, medic, ambulance.transform);
            ClearRoad(direct.Take(24));                                           // the church's rubble, before this one comes down on the same street
            yield return TipOver(direct);
            medic.Face(you.Position);
            medic.LookAtPlayer();
            blockages.Clear();
            blockages.Add(fallen);
            var spots = Resources.Load<TextAsset>("Campaign/route_debris");
            if (!spots) Debug.LogError("CAMPAIGN no debris list");
            else
                foreach (var at in JsonUtility.FromJson<DebrisSpots>(spots.text).debris)
                {
                    var spot = new Vector3(at.x, at.y, at.z);
                    var size = at.size == "large" ? Blockage.Size.Large : at.size == "medium" ? Blockage.Size.Medium : Blockage.Size.Small;
                    if (fallen.Off(spot) > 14 && Off(spot) > 14) blockages.Add(Blockage.Make(direct, spot, blockages.Count - 1, size));
                    if (blockages.Count % 4 == 0) yield return null;
                }
            Debug.Log($"CAMPAIGN {blockages.Count} things to clear on the way to Mercy");
            if (ParkedCarManager.Instance)
                foreach (var x in blockages) ParkedCarManager.Instance.Clear(new[] { x.At - x.Across * (x.half > 11 ? 36 : 10), x.At + x.Across * (x.half > 11 ? 36 : 10) }, 2.5f);
            Fence();
            Physics.SyncTransforms();
            // Where on the route the ambulance has to stop for each thing in its way
            int[] heapAt = blockages.Select(x => Mathf.Max(0, direct.FindIndex(p => x.Off(p) < 6))).ToArray();
            var slow = blockages.Select(x => x.At).ToArray();
            yield return StoryTalk.Run("medic");
            medic.WalkTo(Places.Beside(Places.AmbulanceSpot, Places.AmbulanceYaw, 1.3f));
            bool aboard = false;
            int next = 0;                                                         // how much of the route the ambulance has been given
            int turn = 0;
            while (next < direct.Count)
            {
                yield return new WaitForSeconds(.4f);
                if (!aboard && !medic.Walking) { aboard = true; Destroy(medic.gameObject); }
                Marks.Clear();
                turn++;
                int done = 0, limit = direct.Count;
                for (int i = 0; i < blockages.Count; i++)
                {
                    var x = blockages[i];
                    // Looked at after a blast, and otherwise now and then
                    if (!x.Cleared && (Time.time - x.touched < 9 || turn % blockages.Count == i) && Survey(x.lane, x.open)) { x.Cleared = true; x.OpenWings(); }
                    if (x.Cleared) done++;
                    else limit = Mathf.Min(limit, heapAt[i]);
                }
                foreach (var x in blockages.Where(x => !x.Cleared).OrderBy(x => Off(x.At)).Take(DebrisMarks))
                    Point(x.At + Vector3.up * (x == fallen ? 9 : 3), x == fallen ? "FALLEN BUILDING" : "DEBRIS");
                Aim(StoryTalk.Aim("medic", 1), $"{done} of {blockages.Count} cleared");
                // It moves up to whatever is next, once it has stopped at the last
                if (ambulance.There && limit > next)
                {
                    ambulance.Go(Through(direct.GetRange(next, limit - next)), slow);
                    next = limit;
                }
            }
            if (!aboard) Destroy(medic.gameObject);
            Route = direct;
            bool told = false;
            Vector3 left = Places.AmbulanceSpot;
            while (!ambulance.There || you.Dead || Off(ambulance.transform.position) > 18)
            {
                Marks.Clear();
                Aim(StoryTalk.Aim("medic", 2), ambulance.There && you.Now == Player.State.InCar && Off(ambulance.transform.position) < 40 ? "Park behind it and get out" : null);
                Point(ambulance.transform.position + Vector3.up * 3, "AMBULANCE", true);
                if (!told && Flat(ambulance.transform.position - left).magnitude > 260)
                {
                    told = true;
                    StoryStage.Sound("earpiece-on");
                    StoryTalk.Play("impaired");
                }
                yield return null;
            }
            Route = null;
            home = Places.Floor(ambulance.transform.position - ambulance.transform.forward * 9) + Vector3.up * .1f;
            homeYaw = ambulance.transform.eulerAngles.y;
            while (you.Dead || you.Now != Player.State.OnFoot || StoryTalk.Talking)
            {
                Marks.Clear();
                Aim(StoryTalk.Aim("medic", 2), you.Now == Player.State.InCar ? "Get out" : null);
                yield return null;
            }
            yield return ToEmergency(ambulance.transform);
        }

        IEnumerator Groundbreaking(BreakableBuilding church, StoryPerson otto, GameObject sign)
        {
            otto.Look(() => sign.transform.position + Vector3.up * 1.5f);
            otto.Now = StoryPerson.Pose.Hold;
            while (you.Dead || Off(otto.transform.position) > 16)
            {
                Marks.Clear();
                Aim("Join Otto at the groundbreaking", you.Now == Player.State.InCar && Off(otto.transform.position) < 40 ? "Get out" : null);
                Point(otto.transform.position + Vector3.up * 2.1f, "OTTO", true);
                yield return null;
            }
            // Steps back to see whether it is straight, then the C4
            otto.Now = StoryPerson.Pose.Stand;
            otto.WalkTo(Places.MuseumSign + Quaternion.Euler(0, SignYaw, 0) * new Vector3(0, 0, 4.2f));
            while (otto.Walking) yield return null;
            otto.Face(sign.transform.position);
            yield return new WaitForSeconds(1.4f);
            var packs = new List<GameObject>();
            otto.Look(null);
            for (int i = 0; i < Places.ChurchC4.Length; i++)
            {
                var (at, yaw) = Places.ChurchC4[i];
                if (i < 3)
                {
                    otto.Walk(3.2f, Places.Floor(at + Quaternion.Euler(0, yaw, 0) * Vector3.back * -.9f));
                    for (float until = Time.time + 8; otto.Walking && Time.time < until;) { Marks.Clear(); Point(Places.SafeSpot + Vector3.up * 2, "STAND BACK", true); Aim("Back away from the church"); yield return null; }
                }
                packs.Add(StoryStage.Prop("C4Box", at, yaw, true));
                StoryStage.Sound("button-press", at, .4f);
            }
            otto.Walk(3.2f, Places.Floor(Places.OttoDigs));
            while (you.Dead || Off(Places.Church) < Clearance || otto.Walking)
            {
                Marks.Clear();
                Point(Places.SafeSpot + Vector3.up * 2, "STAND BACK", true);
                Aim("Back away from the church");
                yield return null;
            }
            Marks.Clear();
            Aim(null);
            otto.Face(you.Position);
            otto.LookAtPlayer();
            // Everything the blast reaches is cut into its pieces while he talks, not in the frame it goes off
            if (church) church.Prepare();
            foreach (var charge in Places.ChurchC4)
                foreach (var hit in Physics.OverlapSphere(charge.at, BlastReach))
                    if (hit.TryGetComponent(out BreakableBuilding beside)) beside.Prepare();
            yield return StoryTalk.Run("ceremony_before");
            foreach (var x in packs) Destroy(x);
            yield return Bang(church, otto, sign.transform);
            yield return StoryTalk.Run("ceremony_after");
            yield return Straighten(sign.transform);
        }

        // Building 019 cannot tip whole: a building of its own size on the street stands in for it, with the rest behind
        void Neighbour()
        {
            hidden = GameObject.Find("Building 019");
            if (hidden)
            {
                if (hidden.TryGetComponent(out BreakableBuilding neighbour))
                {
                    var floor = Rubble.Floor(neighbour);
                    if (floor) StoryStage.Keep(floor);
                }
                hidden.SetActive(false);
            }
            else Debug.LogError("CAMPAIGN no Building 019");
            // Real buildings of the city stand on its lot, and come apart like any other: a tall one on the street, a low one behind it
            Vector3 out_ = Quaternion.Euler(0, Places.TipsToward, 0) * Vector3.forward, face = Flat(Places.HingeA + Places.HingeB) / 2;
            neighbour = Copy("Building 099", "Neighbour", face - out_ * 9.6f, (Places.HingeA.y + Places.HingeB.y) / 2);
            if (neighbour) neighbour.sturdy = neighbour.whole = true;             // until its moment
        }

        /// <summary>Another of a building that stands elsewhere, whole, even if that one has come down. Its long side keeps its direction.</summary>
        static BreakableBuilding Copy(string of, string name, Vector3 middle, float street)
        {
            var from = FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).FirstOrDefault(b => b.name == of);
            if (!from) { Debug.LogError("CAMPAIGN no " + of); return null; }
            Vector3 stood = from.transform.TransformPoint(from.GetComponent<MeshFilter>().sharedMesh.bounds.center);   // its renderer may be off by now
            Vector3 by = new(middle.x - stood.x, street - from.streetY, middle.z - stood.z);
            T Twin<T>(T part, Transform into) where T : Component
            {
                if (!part || into && part.transform.IsChildOf(into)) return part;
                var twin = Instantiate(part, part.transform.parent, true);
                twin.transform.position += by;
                if (into) twin.transform.SetParent(into, true);
                return twin;
            }
            var made = Twin(from, null);
            made.name = name;
            made.gameObject.SetActive(true);
            foreach (var x in made.GetComponentsInChildren<Explosive>()) Destroy(x.gameObject);
            made.details = Twin(made.details, made.transform);
            made.interior = Twin(made.interior, made.transform);
            if (made.interior && made.interior.rooms && made.interior.furniture)
            {
                made.interior.rooms = Twin(made.interior.rooms, made.transform);
                made.interior.furniture = Twin(made.interior.furniture, made.transform);
                made.interior.enabled = made.interior.rooms.enabled = made.interior.furniture.enabled = true;
                for (int i = 0; i < made.interior.at.Length; i++) made.interior.at[i] += by;
            }
            made.GetComponent<MeshRenderer>().enabled = made.GetComponent<MeshCollider>().enabled = true;
            if (made.details) made.details.enabled = true;
            if (made.ground != null) for (int i = 0; i < made.ground.Length; i++) made.ground[i] += by;
            made.streetY += by.y;
            StoryStage.Keep(made.gameObject);
            return made;
        }

        // The church goes up, and Otto with it
        IEnumerator Bang(BreakableBuilding church, StoryPerson otto, Transform sign)
        {
            Immune = true;
            foreach (var c in sign.GetComponentsInChildren<Collider>()) Destroy(c);
            Vector3 from = otto.transform.position, to = Places.Floor(Places.OttoLands), signFrom = sign.position, signTo = Places.Floor(Places.SignLands);
            Quaternion signTurn = sign.rotation;
            // Less moves at once and the shadows are drawn in two steps instead of four, while this much is in the air
            DebrisManager.Ease(14);
            usualCascades = QualitySettings.shadowCascades;
            QualitySettings.shadowCascades = Mathf.Min(usualCascades, 2);
            for (int i = 0; i < Places.ChurchC4.Length; i++)                   // one charge a frame
            {
                CampaignCars.Explode(Places.ChurchC4[i].at, BlastReach, 2400, null);
                yield return null;
            }
            if (church) church.Hit(Places.Church + Vector3.up * 3, 34, 2400, 14);
            otto.enabled = false;                                                 // stiff as a board
            float t = 0;
            while (t < Flight)
            {
                t += Time.deltaTime;
                float s = Mathf.Clamp01(t / Flight), lift = Mathf.Sin(s * Mathf.PI);
                otto.transform.SetPositionAndRotation(Vector3.Lerp(from, to, s) + Vector3.up * (lift * 13), Quaternion.Euler(-720 * s, 100, 0));
                sign.SetPositionAndRotation(Vector3.Lerp(signFrom, signTo, s) + Vector3.up * (lift * 9), Quaternion.Euler(-450 * s, 0, 200 * s) * signTurn);
                yield return null;
            }
            otto.enabled = true;
            otto.transform.SetPositionAndRotation(to, Quaternion.Euler(0, 100, 0));
            otto.Now = StoryPerson.Pose.Lie;
            sign.SetPositionAndRotation(signTo + Vector3.up * .1f, Quaternion.Euler(0, SignYaw + 180, 0) * Quaternion.Euler(86, 0, 0));
            if (GameAudio.Instance) GameAudio.Instance.Rubble(to, 9000);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.5f, to);
            yield return new WaitForSeconds(2.2f);
            for (float until = Time.time + 6; church && !Rubble.Fallen(church) && Time.time < until;) yield return new WaitForSeconds(.5f);
            if (church && !Rubble.Fallen(church)) church.Hit(Places.Church + Vector3.up * 6, 48, 4000, 10);
            yield return new WaitForSeconds(2);
            Immune = false;
            Invoke(nameof(RestoreShadows), 8);                                     // once it has mostly come down
        }

        const float BlastReach = 14;                                              // m round each charge
        int usualCascades;
        void RestoreShadows() { if (usualCascades > 0) QualitySettings.shadowCascades = usualCascades; usualCascades = 0; }

        // It never ends up quite straight
        IEnumerator Straighten(Transform sign)
        {
            float held = 0;
            for (float until = Time.time + 60; held < 1 && Time.time < until;)
            {
                Marks.Clear();
                Point(sign.position + Vector3.up * 1.5f, "DATA CENTER SIGN", true);
                bool near = !you.Dead && you.Now == Player.State.OnFoot && Off(sign.position) < 3.2f;
                held = near && (Input.GetKey(KeyCode.E) || you.Command.Use || held > 0 && !you.keyboard) ? held + Time.deltaTime : 0;
                Aim("Straighten the sign", near ? "Hold E" : null);
                yield return null;
            }
            Marks.Clear();
            Aim(null);
            Quaternion down = sign.rotation, up = Quaternion.Euler(0, SignYaw + 180, 6);
            Vector3 foot = Places.Floor(Places.SignLands);
            for (float t = 0; t < 1; t += Time.deltaTime * 1.6f)
            {
                sign.SetPositionAndRotation(foot, Quaternion.Slerp(down, up, Mathf.SmoothStep(0, 1, t)));
                yield return null;
            }
            sign.SetPositionAndRotation(foot, up);
        }

        // Onto the stretcher and in at the back
        IEnumerator Aboard(StoryPerson otto, StoryPerson medic, Transform ambulance)
        {
            Vector3 back = ambulance.position - ambulance.forward * 4.2f, side = otto.transform.position + Quaternion.Euler(0, 100, 0) * new Vector3(1.1f, 0, 0);
            medic.Walk(3, side);
            for (float until = Time.time + 25; medic.Walking && Time.time < until;) yield return null;
            var bed = StoryStage.Prop("Stretcher", otto.transform.position, 100);
            Lay(otto, bed.transform);
            yield return new WaitForSeconds(.8f);
            yield return Wheel(bed.transform, medic, back, 3);
            Destroy(bed);                                                         // Otto lies on it
        }

        static void Lay(StoryPerson who, Transform bed)
        {
            who.Now = StoryPerson.Pose.Lie;
            who.transform.SetParent(bed, true);
            who.transform.SetPositionAndRotation(bed.position + Vector3.up * .72f, bed.rotation);
        }

        IEnumerator Wheel(Transform bed, StoryPerson by, Vector3 to, float speed)
        {
            by.Now = StoryPerson.Pose.Drive;
            for (float until = Time.time + 25; bed && by && Flat(to - bed.position).magnitude > .2f && Time.time < until;)
            {
                Vector3 way = Flat(to - bed.position).normalized;
                bed.rotation = Quaternion.RotateTowards(bed.rotation, Quaternion.LookRotation(way), 200 * Time.deltaTime);
                var at = bed.position + way * Mathf.Min(speed * Time.deltaTime, Flat(to - bed.position).magnitude);
                bed.position = Places.Floor(at);
                if (by.Now != StoryPerson.Pose.Stand) by.Now = StoryPerson.Pose.Stand;
                by.Walk(speed + .6f, bed.position - way * 1.5f);
                yield return null;
            }
            if (by) by.Now = StoryPerson.Pose.Stand;                            // the bed and he may be gone before it gets there
        }

        // The blast next door was too much for it: the street side of its ground floor goes, and it comes down over the street as any building here does
        IEnumerator TipOver(List<Vector3> direct)
        {
            Immune = true;
            Vector3 axis = Flat(Places.HingeB - Places.HingeA).normalized, down = Quaternion.Euler(0, Places.TipsToward, 0) * Vector3.forward, foot = (Places.HingeA + Places.HingeB) / 2;
            Vector3 eye = Places.Floor(Places.AmbulanceSpot + Quaternion.Euler(0, Places.AmbulanceYaw, 0) * new Vector3(-3, 0, -9)) + Vector3.up * 3.2f, watched = foot + Vector3.up * 11;
            scene.Look(eye, () => watched);
            StoryStage.Sound("roof-split", foot, .6f, 40);
            if (neighbour)
            {
                neighbour.sturdy = neighbour.whole = false;
                neighbour.Prepare();
                for (float until = Time.time + 12; !neighbour.Ready && Time.time < until;) yield return null;
                yield return new WaitForSeconds(.6f);
                for (int go = 0; go < 5 && !Rubble.Fallen(neighbour, .7f); go++)
                {
                    StoryStage.Sound("roof-split", foot, .6f, 40);
                    for (int i = -2; i <= 2; i++) neighbour.Hit(foot + axis * (i * 8.5f) + Vector3.up * 2 - down * go * 1.5f, 6 + go, 2600, 5, -down);
                    yield return new WaitForSeconds(.9f);
                }
                if (!Rubble.Fallen(neighbour, .7f)) Debug.LogError("CAMPAIGN the neighbour did not come down");
            }
            for (float t = 0; t < Settles; t += Time.deltaTime)                   // the view goes down with it
            {
                watched = Vector3.Lerp(foot + Vector3.up * 11, foot + down * 8 + Vector3.up * 3, Mathf.SmoothStep(0, 1, t / 2.5f));
                yield return null;
            }
            fallen = Blockage.Stretch(direct, foot + down * 11, FallenHalf, "Fallen building");
            if (Survey(fallen.lane, fallen.open))                                 // it left a way through
            {
                Debug.Log("CAMPAIGN the neighbour left a way through: more of it on the road");
                Destroy(fallen.gameObject);
                fallen = Blockage.Make(direct, foot + down * 11, 90);
            }
            tipped = true;
            scene.Stop();
            Immune = false;
        }

        // The church came down by the road: what lies loose on it goes to dust
        static void ClearRoad(IEnumerable<Vector3> road)
        {
            foreach (var p in road)
                foreach (var hit in Physics.OverlapSphere(p, 6, Player.World, QueryTriggerInteraction.Ignore))
                    if (hit is not MeshCollider && hit.TryGetComponent(out Piece x) && x.IsBroken && !x.IsLatched) Explosive.Crumble(x);
            Physics.SyncTransforms();
        }

        // Nobody drives round it through the park
        void Fence()
        {
            Vector3 way = Places.FenceB - Places.FenceA;
            float yaw = Quaternion.LookRotation(Flat(way)).eulerAngles.y;
            int n = Mathf.CeilToInt(Flat(way).magnitude / 2.6f);
            for (int i = 0; i <= n; i++) StoryStage.Prop("TempFence", Vector3.Lerp(Places.FenceA, Places.FenceB, i / (float)n), yaw + 90);
            var stop = new GameObject("Fence line").AddComponent<BoxCollider>();
            StoryStage.Keep(stop.gameObject);
            stop.transform.SetPositionAndRotation((Places.FenceA + Places.FenceB) / 2 + Vector3.up * 1.1f, Quaternion.Euler(0, yaw, 0));
            stop.size = new Vector3(.2f, 2.2f, Flat(way).magnitude + 3);
        }

        // ---------------------------------------------------------------- Upgrade 02
        IEnumerator ToEmergency(Transform ambulance)
        {
            Marks.Clear();
            Aim(null);
            Vector3 door = Places.Floor(Places.MercyDoor + Quaternion.Euler(0, Places.MercyDoorYaw, 0) * Vector3.forward * .6f), back = Places.Floor(ambulance.position - ambulance.forward * AmbulanceRear);
            Vector3 outward = Quaternion.Euler(0, Places.MercyDoorYaw, 0) * Vector3.forward, path = Flat(door - back).normalized;
            var leaf = StoryStage.Find(StoryStage.Prop("OfficeDoor", Places.MercyDoor + outward * .12f, Places.MercyDoorYaw).transform, "DoorLeaf");
            Quaternion shut = leaf ? leaf.rotation : default;
            float swing = 95;
            if (leaf && leaf.TryGetComponent(out MeshRenderer pane))
            {
                Vector3 free = pane.bounds.center - leaf.position, size = pane.bounds.size;
                if (Vector3.Dot(Quaternion.Euler(0, -95, 0) * free, outward) > Vector3.Dot(Quaternion.Euler(0, 95, 0) * free, outward)) swing = -95;
                // It is dark in there
                var hall = new GameObject("Mercy hall");
                StoryStage.Keep(hall);
                Bare(Block(hall.transform, "Dark", pane.bounds.center - outward * .07f, Quaternion.Euler(0, Places.MercyDoorYaw, 0), new Vector3(new Vector2(size.x, size.z).magnitude, size.y, .02f), blockMaterial(new Color(.02f, .02f, .03f))));
            }
            IEnumerator Doors(bool open)
            {
                for (float t = 0; t < 1 && leaf; t += Time.deltaTime / .7f)
                {
                    leaf.rotation = Quaternion.AngleAxis(swing * Mathf.SmoothStep(open ? 0 : 1, open ? 1 : 0, t), Vector3.up) * shut;
                    yield return null;
                }
                if (leaf && !open) leaf.rotation = shut;
            }

            var bed = StoryStage.Prop("Stretcher", back, Quaternion.LookRotation(Flat(door - back)).eulerAngles.y);
            var otto = StoryPerson.Spawn("Otto", "Otto", back, 0, 1.03f);
            Lay(otto, bed.transform);
            var medic = StoryPerson.Spawn("Medic", "Medic", Places.Floor(back - path * 1.6f), bed.transform.eulerAngles.y);
            if (!otto || !medic) yield break;

            // Past him to the doors. What falls out of the pocket lies a step in front of him
            Immune = StoryTalk.Steady = true;
            Vector3 beside = Vector3.Cross(Vector3.up, path), middle = Places.Floor(Vector3.Lerp(back, door, .45f));
            float side = Vector3.Dot(you.Position - middle, beside) >= 0 ? 1 : -1;
            Vector3 stand = Places.Floor(middle + beside * (side * 3.2f));
            you.Respawn(stand + Vector3.up * .1f, Quaternion.LookRotation(-beside * side).eulerAngles.y);
            home = stand + Vector3.up * .1f;
            homeYaw = Quaternion.LookRotation(-beside * side).eulerAngles.y;
            float back2 = Quaternion.LookRotation(path).eulerAngles.y;
            scene.Look(SeatFor(middle + Vector3.up * 1.1f, back2 - 35 * side, 5.5f, .9f), () => bed ? Vector3.Lerp(bed.transform.position, middle, .5f) + Vector3.up * .9f : middle);
            var rolling = StartCoroutine(Wheel(bed.transform, medic, door + outward * .6f, 1.5f));
            for (float until = Time.time + 12; bed && Vector3.Dot(bed.transform.position - middle, path) < -.2f && Time.time < until;) yield return null;
            Vector3 lands = Vector3.Lerp(middle, stand, .2f);
            var chip = Chip.Spill((bed ? bed.transform.position : middle) + Vector3.up * .8f, lands);
            scene.Look(SeatFor(lands + Vector3.up * .75f, back2 + 125 * side, .65f, 1.6f), () => chip ? chip.transform.position : lands);
            yield return new WaitForSeconds(1.3f);
            StoryTalk.Play("stretcher", 1, 1, 3.8f);
            StartCoroutine(Doors(true));
            yield return new WaitForSeconds(1.9f);
            scene.Look(SeatFor(door + outward * 2 + Vector3.up * 1.1f, back2 + 180 + 25 * side, 5, .8f), () => otto ? otto.transform.position + Vector3.up * .5f : door + Vector3.up);
            yield return rolling;
            // In at the doors
            for (float t = 0; t < 1.9f && bed; t += Time.deltaTime)
            {
                bed.transform.position -= outward * (1.7f * Time.deltaTime);
                if (medic) { medic.WalkTo(); medic.transform.position = bed.transform.position - path * 1.5f; }
                yield return null;
            }
            while (StoryTalk.Talking) yield return null;
            if (bed) Destroy(bed);
            if (medic) Destroy(medic.gameObject);
            yield return Doors(false);
            StoryStage.Sound("chime", Places.MercyDoor, .3f);
            yield return new WaitForSeconds(.6f);
            scene.Stop();
            Immune = StoryTalk.Steady = false;
            bool told = false;
            while (chip && !chip.Taken)
            {
                told = true;
                Marks.Clear();
                Aim(StoryTalk.Aim("stretcher"));
                Point(chip.transform.position + Vector3.up * .8f, "OTTO'S CHIP", true);
                yield return null;
            }
            if (!told) { Aim(StoryTalk.Aim("stretcher")); yield return new WaitForSeconds(2.5f); }   // he had it before the line was up
            endless = HasLauncher = true;
            StoryStage.Sound("chip-insert");
            you.Loadout.Select(Weapon.Rockets);
            Marks.Clear();
            Done();
            yield return new WaitForSeconds(2);
        }
    }
}
