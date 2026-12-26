using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // What comes up through the roof of the data center, Otto's objection, and six seconds by the river
    public partial class Campaign
    {
        // Greene Square to the Tree, measured in downtown-walk/fixes_staging/cambot_draft1/greenesquare
        static readonly Vector3[] CamBotWay =
        {
            new(415, 0, 205), new(385, 0, 186), new(330, 0, 151), new(290, 0, 128), new(190, 0, 122), new(105, 0, 122), new(20, 0, 132), new(-60, 0, 121), new(-135, 0, 118)
        };
        static readonly Vector3 OttoHits = new(379.5f, 2.29f, 195.5f);
        const float CenterYaw = 232.6f, CenterWide = 33, CenterDeep = 31, CenterHigh = 17;   // m; its front is on 5th Street
        const float Deep = 92, RoofFor = 3.2f, RiseFor = 10, RoofOpen = 78;       // m he starts under the ground; s; s; degrees
        const float OttoRun = 250, OttoSpeed2 = 23, Yells = 85;                   // m; m/s; m from the foot
        const float ClearBy = 5, PushIn = 5;                                      // m either side of Otto's way; s on what is left of him
        const float PullFor = 12, PullHigh = 200;                                 // s from the bench to the view; m up
        static readonly Vector3 ViewFrom = new(-330, PullHigh, -230), ViewOf = new(220, 0, 30);   // over the river, looking at downtown
        // Paving behind City Hall, level to 4 cm, the river 5 m in front and nothing in between
        static readonly Vector3 BenchAt = new(-163.45f, .64f, 39.34f);
        const float BenchYaw = 232.6f, Peace = 6;                                 // s

        // ---------------------------------------------------------------- The data centers
        sealed class Site { public Transform root, left, right; public readonly List<Transform> walls = new(); public bool down; }
        Site site;
        bool risen;

        // One on every lot he cleared. Only the one at Greene Square opens
        void BuildCenters()
        {
            if (site != null && site.root) return;
            ClearLot();
            site = Center(Places.Church, CenterYaw);
            OtherCenters();
        }

        void OtherCenters()
        {
            if (others) return;
            others = Center(Places.Floor(new Vector3(190, 0, -930)), 200).root;
            Center(Places.Clarion, 40);
        }
        Transform others;                                                         // gone with the stage

        // Nothing of the church is left on its lot
        void ClearLot()
        {
            var church = FindObjectsByType<BreakableBuilding>().FirstOrDefault(b => b.name == "First Presbyterian Church");
            if (church && !church.Started && !church.Collapsed) Rubble.Flatten(church);
            Physics.SyncTransforms();
            var gone = new HashSet<GameObject>();
            if (church && church.Graph && church.Graph.pieces != null)
                foreach (var p in church.Graph.pieces) if (p && Flat(p.transform.position - Places.Church).magnitude < 40) gone.Add(p.gameObject);
            var lot = Quaternion.Euler(0, CenterYaw, 0);
            foreach (var hit in Physics.OverlapBox(Places.Church + Vector3.up * 12, new Vector3(25, 14, 23), lot, Player.World, QueryTriggerInteraction.Ignore))
                if (hit.GetComponent<Piece>() || hit.name == "Old rubble") gone.Add(hit.gameObject);
            foreach (var x in gone) x.SetActive(false);
            Vector3 along = lot * Vector3.right * 20;
            ClearStreet(new[] { Places.Church - along, Places.Church + along }, 17);
        }

        Site Center(Vector3 at, float yaw)
        {
            var turn = Quaternion.Euler(0, yaw, 0);
            var s = new Site { root = new GameObject("Finished data center").transform };
            StoryStage.Keep(s.root.gameObject);
            s.root.SetPositionAndRotation(at, turn);
            Material panel = blockMaterial(new Color(.77f, .79f, .8f)), dark = blockMaterial(new Color(.16f, .18f, .2f)), fin = blockMaterial(new Color(.62f, .65f, .67f)), roof = blockMaterial(new Color(.42f, .44f, .45f)), lit = blockMaterial(new Color(.35f, .8f, .9f));
            lit.EnableKeyword("_EMISSION");
            lit.SetColor("_EmissionColor", new Color(.3f, 1.3f, 1.6f));
            for (int side = 0; side < 4; side++)
            {
                bool front = side % 2 == 0;
                float wide = front ? CenterWide : CenterDeep, away = (front ? CenterDeep : CenterWide) / 2;
                var wall = new GameObject("Wall").transform;
                wall.SetParent(s.root, false);
                wall.localRotation = Quaternion.Euler(0, side * 90, 0);
                s.walls.Add(wall);
                void Put(Vector3 p, Vector3 size, Material ink) => Bare(Block(wall, "Part", wall.TransformPoint(p + Vector3.forward * away), wall.rotation, size, ink));
                Put(new(0, CenterHigh / 2 - .4f, -.25f), new(wide, CenterHigh + .8f, .5f), panel);
                Put(new(0, 1, .06f), new(wide + .15f, 2, .2f), dark);
                Put(new(0, CenterHigh - .2f, .1f), new(wide + .5f, 1, .5f), dark);
                foreach (float y in new[] { 5.2f, 11.4f }) Put(new(0, y, .03f), new(wide - 3, .45f, .1f), lit);
                int fins = Mathf.RoundToInt(wide / 3.3f);
                for (int i = 0; i <= fins; i++) Put(new((i / (float)fins - .5f) * (wide - .5f), CenterHigh / 2 + .8f, .14f), new(.28f, CenterHigh - 2.2f, .28f), fin);
                if (side == 0) { Put(new(0, 1.9f, .18f), new(4.4f, 3.6f, .2f), dark); Put(new(0, 3.85f, .5f), new(5.2f, .18f, 1.1f), lit); }
            }
            Transform Half(int side)
            {
                var hinge = new GameObject("Roof half").transform;
                hinge.SetParent(s.root, false);
                hinge.localPosition = new Vector3(side * CenterWide / 2, CenterHigh, 0);
                void Put(Vector3 p, Vector3 size, Material ink) => Bare(Block(hinge, "Part", hinge.TransformPoint(p), hinge.rotation, size, ink));
                Put(new(-side * CenterWide / 4, .1f, 0), new(CenterWide / 2, .5f, CenterDeep), roof);
                for (int i = 0; i < 4; i++)
                    foreach (float x in new[] { 4.4f, 11.4f })
                    {
                        Vector3 p = new(-side * x, 1.3f, (i - 1.5f) * 6.6f);
                        Put(p, new(4.6f, 2, 3.4f), fin);
                        Put(p + Vector3.up * 1.05f, new(3.9f, .14f, 2.8f), dark);
                    }
                return hinge;
            }
            s.left = Half(-1);
            s.right = Half(1);
            return s;
        }

        // Its walls go down round his feet, and the roof lands on what is left
        IEnumerator Wreck()
        {
            if (site == null || site.down || !site.root) yield break;
            site.down = true;
            Vector3 lot = site.root.position;
            StoryStage.Sound("roof-split", lot + Vector3.up * 6, 1, 160);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(lot, 60000);
            for (int i = 0; i < 5; i++) Dust(lot + site.root.right * (i - 2) * 7 + Vector3.up * 4, 16);
            Quaternion a = site.left.localRotation, b = site.right.localRotation;
            for (float t = 0; t < 1; t += Time.deltaTime / 1.7f)
            {
                if (!site?.root) yield break;
                float s = t * t;
                for (int i = 0; i < site.walls.Count; i++) site.walls[i].localScale = new Vector3(1, Mathf.Lerp(1, .06f + .03f * i, s), 1);
                site.left.localPosition = new Vector3(-CenterWide / 2, Mathf.Lerp(CenterHigh, .5f, s), 0);
                site.right.localPosition = new Vector3(CenterWide / 2, Mathf.Lerp(CenterHigh, .9f, s), 0);
                site.left.localRotation = Quaternion.Slerp(a, Quaternion.Euler(3, 0, -5), s);
                site.right.localRotation = Quaternion.Slerp(b, Quaternion.Euler(-4, 0, 6), s);
                yield return null;
            }
            var heap = site.root.gameObject.AddComponent<BoxCollider>();
            heap.center = Vector3.up * .8f;
            heap.size = new Vector3(CenterWide, 1.6f, CenterDeep);
        }

        static void Dust(Vector3 at, float size)
        {
            SummitDust.Emit(at, size);
            if (DustEmitter.Instance) DustEmitter.Instance.Explosion(at, size);
        }

        // ---------------------------------------------------------------- CamBot
        IEnumerator Risen()
        {
            BuildCenters();
            Vector3 lot = Places.Church;
            StartCoroutine(Rise());
            // First on the middle screen
            var screen = feeds ? feeds.Screen(1) : null;
            if (screen)
            {
                feeds.Live = 1;
                Vector3 glass = screen.TryGetComponent(out MeshRenderer r) ? r.bounds.center + Vector3.up * .06f : screen.position + Vector3.up * .25f;
                Shot(glass + Way(52.6f) * .62f + Vector3.up * .03f, () => glass, 34);
                yield return new WaitForSeconds(3.2f);
                feeds.Live = -1;
            }

            // Then from the street, beside Otto's crooked sign
            var sign = GameObject.Find("Museum sign");
            if (!sign)
            {
                sign = StoryStage.Prop("MuseumSign", Places.SignLands, SignYaw);
                sign.name = "Museum sign";
                sign.transform.rotation = Quaternion.Euler(0, sign.transform.eulerAngles.y, 6);
            }
            Vector3 toLot = Flat(lot - Places.SignLands).normalized, side = Vector3.Cross(Vector3.up, toLot);
            Vector3 street = Places.Floor(Places.SignLands) - toLot * 4.4f + side * 1.6f + Vector3.up * 1.5f;
            if (CamBotRaid.Bot) CamBotRaid.Bot.Watch = null;
            Shot(street, () => lot + Vector3.up * Mathf.Lerp(15, 46, risenBy), 72);
            for (float t = 0; risenBy < .45f && t < 8; t += Time.deltaTime) yield return null;
            StoryTalk.Play("cambot_rises", 1, 1);
            yield return Until(() => risen && !StoryTalk.Talking, 25);

            // The Tree
            Vector3 tree = FiveSeasonsTree.Position;
            Shot(tree + new Vector3(15, 4.5f, -13), () => tree + Vector3.up * 6.5f);
            yield return new WaitForSeconds(.6f);
            yield return StoryTalk.Run("cambot_rises", 2, 2);
            yield return new WaitForSeconds(.5f);

            // Its lens, from below, and it steps out into the street
            var bot = CamBotRaid.Bot;
            if (bot)
            {
                bot.WalkTo(Places.Floor(CamBotWay[1]));
                StartCoroutine(Wreck());
                Vector3 low = Places.Floor(OttoHits + Way(CenterYaw) * 42) + Vector3.up * 3;
                Shot(low, () => CamBotFight.Now ? CamBotFight.Now.Eye - Vector3.up * 14 : bot.Position + Vector3.up * 60, 58);
            }
            yield return StoryTalk.Run("cambot_rises", 3, 4);
            yield return new WaitForSeconds(.4f);
        }

        float risenBy;                                                            // 0 under the ground to 1

        IEnumerator Rise()
        {
            risen = false;
            risenBy = 0;
            CamBotRaid.StoryWay = CamBotWay;
            CamBotRaid.FromAfar = false;
            CamBotRaid.Hold = true;
            CamBotFight.EyeHealth = Eye;
            CamBotRaid.Begin();
            var bot = CamBotRaid.Bot;
            var crush = bot ? bot.GetComponent<CamBotCrush>() : null;
            if (crush) crush.enabled = false;                                     // under the ground he would break what stands above him
            if (bot) bot.Sunk = Deep;
            else Debug.LogError("CAMPAIGN CamBot could not start");

            Vector3 lot = Places.Church, top = lot + Vector3.up * CenterHigh;
            StoryStage.Sound("roof-split", top, 1, 220);
            float next = 0;
            for (float t = 0; t < 1.6f + RiseFor; t += Time.deltaTime)
            {
                if (site?.root && !site.down)
                {
                    float open = RoofOpen * Mathf.SmoothStep(0, 1, t / RoofFor);
                    site.left.localRotation = Quaternion.Euler(0, 0, open);
                    site.right.localRotation = Quaternion.Euler(0, 0, -open);
                }
                risenBy = Mathf.SmoothStep(0, 1, (t - 1.6f) / RiseFor);
                if (bot) bot.Sunk = Deep * (1 - risenBy);
                if (t > next)
                {
                    next = t + .5f;
                    Vector2 off = Random.insideUnitCircle * 13;
                    Dust(top + new Vector3(off.x, 1, off.y), t < 5 ? 12 : 8);
                    if (CameraShake.Instance) CameraShake.Instance.Shake(.4f, lot, .55f);
                }
                yield return null;
            }
            risenBy = 1;
            if (bot) bot.Sunk = 0;
            if (crush) crush.enabled = true;
            risen = true;
        }

        // A car goes well off the road, on its wheels, and stays one he can use. A Bomb Jeep is done away with
        void Aside(RallyCar car, List<Vector3> road)
        {
            if (car.GetComponent<BombJeep>())
            {
                you.RemoveCar(car);
                car.gameObject.SetActive(false);
                Destroy(car.gameObject);
                return;
            }
            Vector3 at = car.transform.position;
            int i = 0;
            for (int k = 1; k < road.Count; k++) if (Flat(road[k] - at).sqrMagnitude < Flat(road[i] - at).sqrMagnitude) i = k;
            Vector3 along = Flat(road[Mathf.Min(i + 1, road.Count - 1)] - road[Mathf.Max(i - 1, 0)]).normalized, across = Vector3.Cross(Vector3.up, along);
            float side = Vector3.Dot(at - road[i], across) < 0 ? -1 : 1, yaw = Quaternion.LookRotation(along).eulerAngles.y;
            Vector3 spot = road[i] + across * (side * 26);
            foreach (float far in new[] { 10f, -10, 14, -14, 19, -19 })
            {
                var tried = road[i] + across * (side * far);
                if (Places.Along(road, tried) < ClearBy + 3 || Physics.CheckBox(Places.Floor(tried) + Vector3.up * 1.6f, new Vector3(1.2f, .8f, 2.6f), Quaternion.Euler(0, yaw, 0), Player.World, QueryTriggerInteraction.Ignore)) continue;
                spot = tried;
                break;
            }
            CampaignCars.Put(car, spot, yaw);
            Physics.SyncTransforms();                                             // the next one must find it there
        }

        // ---------------------------------------------------------------- IT'S A DISCREPANCY
        IEnumerator Discrepancy()
        {
            var bot = CamBotRaid.Bot;
            var way = StoryRoute.LoadResource("Campaign/route_otto_charge");
            if (!bot || way.Count < 8)
            {
                Debug.LogError("CAMPAIGN no charge for Otto");
                yield return StoryTalk.Run("otto_charge");
                yield break;
            }
            // CamBot has to stand in the street before the Jeep gets there
            StoryTalk.Play("otto_charge", 1, 1);
            for (float t = 0; (bot.Busy || !Still(bot)) && t < 16; t += Time.deltaTime)
            {
                if (t > 1 && !bot.Busy) bot.Stand();
                yield return null;
            }
            yield return Until(() => !StoryTalk.Talking, 10);                     // heard before he is seen
            var tail = Last(way, OttoRun);
            // The solid one, which the Jeep can run into, not the bone that leads it
            var foot = bot.Limbs.Where(l => l.name == "foot_R" && l.body).Select(l => l.body.transform).FirstOrDefault();
            var stone = foot ? foot.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).ToArray() : new Collider[0];
            Vector3 stood = stone.Length > 0 ? stone.Aggregate(Vector3.zero, (sum, c) => sum + c.bounds.center) / stone.Length : OttoHits;
            stood.y = tail[^1].y;
            var road = Every(tail.Append(stood).ToList(), 3);                     // all the way to the middle of the foot
            ClearStreet(tail, ClearBy);
            ClearProps(road);
            var car = CampaignCars.Bomb(tail[0], 0);                              // no BombJeep on it: this one does not go off
            loose.Add(car.gameObject);
            ClearPath(road, road, car.transform);
            car.topSpeed = 26;
            car.power = 1;
            SetOn(car, tail, 13);
            var otto = StoryPerson.Spawn("OttoGown", "Otto", car.transform.position, car.transform.eulerAngles.y, 1.03f);
            Seat(otto, car.transform, RallyCarSpawner.RideHeight);
            Vector3 Nearest(Vector3 p)
            {
                Vector3 best = foot ? foot.position : OttoHits;
                float least = float.MaxValue;
                foreach (var c in stone)
                {
                    if (!c) continue;
                    var on = c is MeshCollider { convex: false } ? c.bounds.ClosestPoint(p) : c.ClosestPoint(p);
                    float far = Flat(on - p).magnitude;
                    if (far < least) { least = far; best = on; }
                }
                return best;
            }
            var drive = StoryDrive.Ram(car, tail, foot ? foot : bot.transform, OttoSpeed2);
            bool hit = false;
            drive.OnImpact += c => hit |= c != null && c.rigidbody && foot && c.rigidbody.transform == foot;
            var jeepAt = car.transform;
            Vector3 heading = Flat(tail[^1] - tail[^2]).normalized, across = Way(CenterYaw);

            // Along with him: his face first, then over his shoulder with CamBot at the end of the street
            Vector3 last = jeepAt.position, way2 = Flat(jeepAt.forward).normalized;
            Vector3 On(float right, float up, float ahead)
            {
                if (jeepAt) { last = jeepAt.position; way2 = Vector3.Slerp(way2, Flat(jeepAt.forward).normalized, 1 - Mathf.Exp(-5 * Time.deltaTime)); }
                return last + Vector3.Cross(Vector3.up, way2) * right + Vector3.up * up + way2 * ahead;
            }
            Shot(() => On(-2.3f, 1.65f, 1.5f), () => otto ? otto.Head : last + Vector3.up * 1.4f, 42);
            bool behind = false, yelled = false, guided = false;
            var frame = car.GetComponent<Rigidbody>();
            float slow = 0, swept = 0;
            for (float t = 0; !hit && t < 60; t += Time.deltaTime)
            {
                if (!car) break;
                Vector3 pos = car.transform.position;
                if (t > swept)                                                    // and again just ahead of him
                {
                    swept = t + .25f;
                    ClearPath(road.Where(p => Flat(p - pos).magnitude < 20 && Vector3.Dot(p - pos, car.transform.forward) > -1), road, car.transform);
                }
                // Something still has him: from here he is led to the foot, through whatever it is
                slow = t > 2.5f && frame.linearVelocity.magnitude < 6 ? slow + Time.deltaTime : 0;
                if (!guided && (slow > .6f || drive.Arrived || drive.Stuck || car.transform.up.y < .8f || Places.Along(road, pos) > ClearBy || t > 18))
                {
                    guided = true;
                    Debug.Log($"CAMPAIGN Otto is led to the foot from {pos}");
                    drive.Release();
                    car.enabled = false;
                    frame.isKinematic = true;
                }
                if (guided)
                {
                    Vector3 end = Nearest(pos), aim = Flat(end - pos).magnitude < 14 ? end : PointAt(road, Reached(road, pos) + 6);
                    Vector3 on = Vector3.MoveTowards(Flat(pos), Flat(aim), OttoSpeed2 * .75f * Time.deltaTime);
                    on.y = Mathf.MoveTowards(pos.y, Places.Floor(on).y + RallyCarSpawner.RideHeight, 8 * Time.deltaTime);
                    var turn = Flat(aim - pos).sqrMagnitude > .04f ? Quaternion.Slerp(car.transform.rotation, Quaternion.LookRotation(Flat(aim - pos)), 1 - Mathf.Exp(-8 * Time.deltaTime)) : car.transform.rotation;
                    car.transform.SetPositionAndRotation(on, turn);
                    frame.position = on;
                    frame.rotation = turn;
                }
                Vector3 to = Nearest(car.transform.position);
                float left = Flat(to - car.transform.position).magnitude;
                if (!behind && (t > 3.2f || left < Yells + 25))
                {
                    behind = true;
                    float since = Time.time;
                    Shot(() => On(1.1f, 2.7f, -6.2f), () => Vector3.Lerp(On(0, 2.2f, 14), foot ? foot.position + Vector3.up * 13 : On(0, 6, 14), Mathf.SmoothStep(0, .55f, (Time.time - since) / 5)), 62);
                }
                if (!yelled && left < Yells) { yelled = true; StoryTalk.Play("otto_charge", 2, 2, 3); }
                if (left < car.vehicleBounds.z * .5f + .35f) hit = true;
                yield return null;
            }
            if (!yelled) StoryTalk.Play("otto_charge", 2, 2);
            Debug.Log($"CAMPAIGN Otto {(hit ? "hit the foot" : "did not reach the foot")}, {(car ? Flat(Nearest(car.transform.position) - car.transform.position).magnitude : -1):0.0} m from it");
            // From here on it is only the shape of a Jeep, with nothing left in it to push back
            Vector3 at = car ? car.transform.position : OttoHits - heading * 2;
            float yaw = car ? car.transform.eulerAngles.y : Quaternion.LookRotation(heading).eulerAngles.y;
            at = Places.Floor(at);
            var shape = CampaignCars.Model("bomb_jeep");
            if (shape)
            {
                CampaignCars.Forward(shape);
                foreach (var t in shape.GetComponentsInChildren<Transform>()) if (t.name.StartsWith("COL_")) t.gameObject.SetActive(false);
                shape.transform.SetPositionAndRotation(at, Quaternion.Euler(0, yaw, 0));
                StoryStage.Keep(shape);
                jeepAt = shape.transform;
            }
            if (otto && shape) Seat(otto, shape.transform, 0);
            if (car) { drive.Release(); loose.Remove(car.gameObject); you.RemoveCar(car); Destroy(car.gameObject); }
            StoryStage.Sound("toy-horn", at, .8f, 40);
            StoryStage.Sound("tiny-damage", at, .7f, 40);
            // From the side, low: the Jeep, the ankle, and what it did to it
            Vector3 ankle = Nearest(at + Vector3.up * 2);
            Shot(at - heading * 6.5f + across * 8.5f + Vector3.up * 2, () => Vector3.Lerp(at, ankle, .6f) + Vector3.up * 2.6f, 50);
            FloatingNumber.Show("1", Vector3.Lerp(ankle, at, .25f) + across * 2.2f + Vector3.up * 3.2f, 2.4f);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(at + Vector3.up, 6);
            yield return Until(() => !StoryTalk.Talking, 8);
            yield return new WaitForSeconds(1.2f);

            // It looks down
            bot.Watch = at;
            Shot(at + across * 15 - heading * 3 + Vector3.up * 1.6f, () => CamBotFight.Now ? CamBotFight.Now.Eye : bot.Position + Vector3.up * 70, 50);
            yield return new WaitForSeconds(2.2f);
            Shot(at - heading * 17 + across * 14 + Vector3.up * 3.2f, () => at + Vector3.up * 6, 56);
            StoryStage.Sound("giant-foot-lift", at, 1, 60);
            bool landed = false;
            void Down(Vector3 where, float radius) => landed = true;
            bot.Footfall += Down;
            for (float t = 0; !bot.Stomp(1, at) && t < 4; t += Time.deltaTime) yield return null;
            yield return Until(() => landed || !bot, 5);
            if (bot) bot.Footfall -= Down;
            if (otto) Destroy(otto.gameObject);
            if (shape)
            {
                shape.transform.localScale = new Vector3(1.12f, .09f, 1.1f);
                shape.transform.position = OnTop(at, yaw);
            }
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, 12000);
            yield return new WaitForSeconds(1.2f);

            // The foot comes off it again, well clear, and only then is what is left looked at
            var soles = new[] { "CamBot_foot_L", "CamBot_foot_R" }.Select(n => bot ? StoryStage.Find(bot.transform, n) : null)
                .Where(t => t && t.GetComponent<Renderer>()).Select(t => t.GetComponent<Renderer>()).ToArray();
            float wide = soles.Length > 0 ? Mathf.Max(soles[^1].bounds.extents.x, soles[^1].bounds.extents.z) : 8;
            Vector3 off = Flat(stood - at).sqrMagnitude > .1f ? Flat(stood - at).normalized : heading, back = at + off * (wide + 9);
            back.y = stood.y;
            if (bot)
            {
                bot.Footfall += Down;
                bool went = false;                                                // refused until the step he is on is over
                for (float t = 0; bot && !(went = bot.Stomp(1, back)) && t < 10; t += Time.deltaTime) yield return null;
                landed = false;                                                   // that step's footfall is not this one's
                yield return Until(() => landed || !bot || !went, 5);
                if (bot) bot.Footfall -= Down;
            }
            Vector3 flat = shape ? shape.transform.position : at, eye = Vantage(flat, yaw, -off, soles);
            float began = Time.time;
            Shot(() => Vector3.Lerp(eye, flat, .2f * Mathf.SmoothStep(0, 1, (Time.time - began) / PushIn)), () => flat, 46);
            yield return new WaitForSeconds(PushIn);
            if (bot) bot.Watch = null;
        }

        // The four corners of a Jeep that stands here
        static IEnumerable<Vector3> Corners(Vector3 at, float yaw)
        {
            foreach (float x in new[] { -.9f, .9f })
                foreach (float z in new[] { -1.8f, 1.8f }) yield return at + Quaternion.Euler(0, yaw, 0) * new Vector3(x, 0, z);
        }

        // On top of the road: Floor gives the lowest surface, and pressed flat the Jeep is thinner than what can lie over that
        static Vector3 OnTop(Vector3 at, float yaw)
        {
            float top = at.y;
            foreach (var spot in Corners(at, yaw).Append(at))
                foreach (var hit in Physics.RaycastAll(spot + Vector3.up * 1.2f, Vector3.down, 2, Player.World, QueryTriggerInteraction.Ignore))
                    if (!hit.rigidbody && !hit.collider.GetComponent<Piece>()) top = Mathf.Max(top, hit.point.y);
            return new Vector3(at.x, top + .03f, at.z);
        }

        // Where round it most of it is seen, the side away from the foot first. A ray from inside a foot meets nothing, so the feet's boxes count too
        static Vector3 Vantage(Vector3 jeep, float yaw, Vector3 away, Renderer[] feet)
        {
            Vector3 best = jeep + away * 11 + Vector3.up * 7;
            int most = -1;
            foreach (float turn in new[] { 0f, 45, -45, 90, -90, 135, -135, 180 })
                foreach (float far in new[] { 10f, 14 })
                {
                    Vector3 eye = jeep + Quaternion.Euler(0, turn, 0) * away * far + Vector3.up * 7;
                    if (feet.Any(f => f.bounds.SqrDistance(eye) < 9)) continue;
                    int seen = Corners(jeep, yaw).Count(c =>
                    {
                        Vector3 from = c + Vector3.up * .25f, to = eye - from;
                        return !Physics.Linecast(from, eye, Player.World, QueryTriggerInteraction.Ignore)
                            && !feet.Any(f => f.bounds.IntersectRay(new Ray(from, to.normalized), out float d) && d < to.magnitude);
                    });
                    if (seen > most) { most = seen; best = eye; }
                }
            Debug.Log($"CAMPAIGN {most} corners of the flat Jeep seen");
            return best;
        }

        static Vector3 PointAt(IReadOnlyList<Vector3> way, float metres)
        {
            for (int i = 1; i < way.Count; i++)
            {
                float leg = Flat(way[i] - way[i - 1]).magnitude;
                if (metres <= leg) return Vector3.Lerp(way[i - 1], way[i], metres / Mathf.Max(.01f, leg));
                metres -= leg;
            }
            return way[^1];
        }

        static List<Vector3> Every(IReadOnlyList<Vector3> way, float metres)
        {
            var points = new List<Vector3>();
            float whole = Length(way);
            for (float s = 0; s < whole; s += metres) points.Add(PointAt(way, s));
            points.Add(way[^1]);
            return points;
        }

        // Story props and fences that stand in his way are taken away, all but the data centers
        static void ClearProps(IReadOnlyList<Vector3> road)
        {
            foreach (var name in new[] { "Story stage", "Story props", "Story aftermath" })
            {
                var root = GameObject.Find(name);
                if (!root) continue;
                foreach (Transform t in root.transform)
                    if (t.name != "Finished data center" && Places.Along(road, t.position) < ClearBy) t.gameObject.SetActive(false);
            }
        }

        // Loose rubble goes to dust, wrecks, cars and fence lines are taken off the way. What stands, stands
        void ClearPath(IEnumerable<Vector3> where, List<Vector3> road, Transform mine)
        {
            var moved = new HashSet<RallyCar>();
            foreach (var p in where)
                foreach (var hit in Physics.OverlapSphere(p + Vector3.up * 2, ClearBy, Player.World, QueryTriggerInteraction.Ignore))
                {
                    if (!hit || !hit.enabled || hit.transform.IsChildOf(mine) || hit.GetComponentInParent<Player>() || hit.GetComponentInParent<CamBotRig>()) continue;
                    if (hit.TryGetComponent(out Piece x)) { if (hit is not MeshCollider && x.IsBroken && !x.IsLatched) Explosive.Crumble(x); continue; }
                    var car = hit.GetComponentInParent<RallyCar>();
                    var body = hit.attachedRigidbody;
                    if (car) { if (car != you.Car && moved.Add(car)) Aside(car, road); }
                    else if (body) { if (!body.isKinematic) body.gameObject.SetActive(false); }
                    else if (hit.transform.root.name == "Story stage") hit.enabled = false;
                }
            Physics.SyncTransforms();
        }

        static bool Still(CamBotRig bot) => Flat(bot.Velocity).sqrMagnitude < .01f;

        // Behind the wheel of something whose ground is this far under its middle
        static void Seat(StoryPerson who, Transform car, float ground)
        {
            if (!who) return;
            who.Now = StoryPerson.Pose.Drive;
            who.transform.SetParent(car, true);
            who.transform.SetPositionAndRotation(car.position + car.rotation * new Vector3(-.36f, .25f - ground, -.25f), car.rotation);
        }

        // ---------------------------------------------------------------- Six seconds
        IEnumerator Bench()
        {
            Immune = true;
            treeSafe = true;                                                      // the story is told
            var bench = StoryStage.Prop("RiverBench", BenchAt, BenchYaw + 180).transform;   // its back to the city
            Vector3 river = Way(BenchYaw), side = Way(BenchYaw + 90);
            var seat = bench.position;
            home = Places.Floor(seat + side * 2.2f - river * .9f) + Vector3.up * .1f;   // on the path beside the bench, and along it
            homeYaw = BenchYaw + 90;
            float held = 0;
            while (true)
            {
                Marks.Clear();
                bool near = !you.Dead && you.Now == Player.State.OnFoot && Off(seat) < 2.2f && Mathf.Abs(you.Position.y - seat.y) < 2;
                Aim("Sit down by the river", near ? "Hold E" : null);
                Point(seat + Vector3.up * 1.6f, "BENCH", true);
                held = near && Use(you) ? held + Time.deltaTime : 0;
                if (held >= .5f) break;
                yield return null;
            }
            Marks.Clear();
            Aim(null);
            Hush();
            yield return Black(true);
            yield return Stow();
            you.Respawn(seat - river * 1.6f + Vector3.up * .1f, BenchYaw);
            yield return null;
            body = FinaleBody.On(you, true);
            body.Now = FinaleBody.Legs.Sit;
            var at = you.transform;
            at.SetPositionAndRotation(seat + side * .42f + Vector3.up * .02f - river * .02f, Quaternion.Euler(0, BenchYaw, 0));
            body.Hands = () => (at.position + river * .34f - side * .15f + Vector3.up * .62f, at.position + river * .34f + side * .15f + Vector3.up * .62f);
            var water = StoryStage.Loop(bench.gameObject, "river-loop", .55f, 24);
            Vector3 eye = seat - river * 2.7f + side * 1.7f + Vector3.up * 1.55f;
            void Riverside() => Shot(eye, () => seat + river * 5 - side * .9f + Vector3.up * .55f);
            Riverside();
            Vector3 hers = seat - side * .42f;
            PlaceMayor(seat - side * 7 - river * 1.5f, BenchYaw + 90);
            mayor.Look(null);
            yield return Black(false);
            mayor.WalkTo(seat - side * 1.9f + river * .55f, hers + river * .5f);
            yield return Until(() => !mayor.Walking, 12);
            mayor.WalkTo();
            mayor.Face(BenchYaw);
            yield return new WaitForSeconds(.5f);
            mayor.Now = StoryPerson.Pose.Sit;
            Vector3 stood = mayor.transform.position;
            Quaternion turned = mayor.transform.rotation;
            for (float t = 0; t < 1; t += Time.deltaTime / .7f)
            {
                mayor.transform.SetPositionAndRotation(Vector3.Lerp(stood, new Vector3(hers.x, seat.y + .02f, hers.z), Mathf.SmoothStep(0, 1, t)), Quaternion.Slerp(turned, Quaternion.Euler(0, BenchYaw, 0), t));
                yield return null;
            }
            yield return new WaitForSeconds(Peace);

            PlayerPrefs.SetInt(SavedKey, 0);
            PlayerPrefs.Save();
            Accomplished = true;
            AccomplishedAt = Time.unscaledTime;
            yield return PullBack(eye, seat + river * 5 - side * .9f + Vector3.up * .55f, water);
            if (water) water.Stop();

            // The camera is his, to see what he has done: the fly camera by itself, so that he stays on the bench
            Cut();
            view.Clear = true;
            var fly = you.fly;
            var shoulder = you.GetComponent<PlayerCamera>();
            shoulder.enabled = false;
            fly.enabled = true;
            fly.SendMessage("Start");                                             // yaw and pitch from where the shot left it
            MayLeave = true;
            Debug.Log("CAMPAIGN over");
            while (!Input.GetKeyDown(KeyCode.Return) || GameMenu.Open)
            {
                yield return null;
                shoulder.enabled = false;
                fly.enabled = true;
                // The mouse looks by itself. With the right button held the fly camera does it
                var command = you.Command;
                if (command.Zoom || GameMenu.Open || GameHUD.BlocksGameplay) continue;
                var angles = fly.transform.eulerAngles;
                float pitch = Mathf.Clamp(Mathf.DeltaAngle(0, angles.x) - command.LookDelta.y * fly.lookSpeed, -89, 89);
                fly.transform.rotation = Quaternion.Euler(pitch, angles.y + command.LookDelta.x * fly.lookSpeed, 0);
                fly.SendMessage("Start");                                         // it takes over from here
            }
            fly.enabled = you.Flying;
            shoulder.enabled = !you.Flying;
            view.Clear = false;
            SkyBack();
        }

        // Up first and then away, so that nothing is cut through, turning slowly round to the city
        IEnumerator PullBack(Vector3 from, Vector3 at, AudioSource water)
        {
            Vector3 end = PlayableArea.Active ? PlayableArea.Clamp(ViewFrom, 1) : ViewFrom;
            Vector3 first = Quaternion.LookRotation(at - from).eulerAngles, last = Quaternion.LookRotation(ViewOf - end).eulerAngles;
            float loud = water ? water.volume : 0;
            // Past the edge of the map the sky's ground colour shows: in this view it is the haze of the horizon
            var sky = RenderSettings.skybox;
            Color ground = default;
            if (sky && sky.HasProperty("_GroundColor"))
            {
                usualSky = sky;
                RenderSettings.skybox = hazeSky = new Material(sky);
                ground = sky.GetColor("_GroundColor");
            }
            Vector3 eye = from;
            Quaternion look = Quaternion.LookRotation(at - from);
            Shot(() => eye, () => eye + look * Vector3.forward);
            view.Clear = true;
            for (float t = 0; t < PullFor;)
            {
                t += Time.deltaTime;
                float u = Mathf.SmoothStep(0, 1, t / PullFor);
                eye = Vector3.Lerp(from, end, Mathf.SmoothStep(0, 1, (u - .25f) / .75f));
                eye.y = Mathf.Lerp(from.y, end.y, Mathf.SmoothStep(0, 1, u / .75f));
                look = Quaternion.Euler(Mathf.LerpAngle(first.x, last.x, u), Mathf.LerpAngle(first.y, last.y, u), 0);
                if (water) water.volume = loud * (1 - u);
                if (hazeSky) hazeSky.SetColor("_GroundColor", Color.Lerp(ground, RenderSettings.fogColor, Mathf.Clamp01(u * 3)));
                yield return null;
            }
        }
    }
}
