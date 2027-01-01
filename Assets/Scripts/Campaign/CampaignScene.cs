using System;
using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Takes the camera for a moment, and gives it back.</summary>
    [DefaultExecutionOrder(500)]
    public sealed class CampaignCamera : MonoBehaviour
    {
        public bool On { get; private set; }
        Func<Vector3> from, to;
        Pose? flew;                                                               // where a flying developer goes back to

        public void Look(Vector3 eye, Func<Vector3> at) => Look(() => eye, at);
        /// <summary>From something that moves.</summary>
        public void Look(Func<Vector3> eye, Func<Vector3> at) { if (!On && Player.Instance && Player.Instance.Flying) flew = new Pose(Player.Instance.fly.transform.position, Player.Instance.fly.transform.rotation); from = eye; to = at; On = true; }
        public void Stop() { On = false; to = null; if (flew is { } back && Player.Instance && Player.Instance.Flying) Player.Instance.fly.transform.SetPositionAndRotation(back.position, back.rotation); flew = null; }

        void LateUpdate()
        {
            if (!On || !Player.Instance || !Player.Instance.fly) return;
            Vector3 eye = from(), way = to() - eye;
            if (way.sqrMagnitude > .01f) Player.Instance.fly.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(way));
        }
    }

    /// <summary>Black plastic, two letters.</summary>
    public sealed class Chip : MonoBehaviour
    {
        const float Reach = 2.2f;
        public bool Taken { get; private set; }
        bool shown;
        Light glow;
        float spin;

        static Chip Make(Vector3 at)
        {
            var go = CampaignCars.Model("ai_chip");
            if (!go) { go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.transform.localScale = new Vector3(.3f, .05f, .3f); Destroy(go.GetComponent<Collider>()); }
            go.name = "AI chip";
            go.transform.position = at;
            var c = go.AddComponent<Chip>();
            c.glow = new GameObject("Glow").AddComponent<Light>();
            c.glow.transform.SetParent(go.transform, false);
            c.glow.transform.localPosition = Vector3.up * .5f;
            c.glow.color = new Color(1, .55f, .15f);
            c.glow.range = 5;
            c.glow.intensity = 2;
            return c;
        }

        const float Falls = .8f;                                                  // s from the doors to the road
        Vector3 from, to;
        float fell = Falls;
        /// <summary>It is still in the air.</summary>
        public bool Falling => fell < Falls;

        /// <summary>Out of the back of something, and down onto the road.</summary>
        public static Chip Spill(Vector3 from, Vector3 behind)
        {
            var c = Make(from);
            c.from = from;
            c.to = Places.Floor(behind) + Vector3.up * .75f;
            c.fell = 0;
            return c;
        }

        /// <summary>On top of whatever lies here, loose or not, but not up on something that stands.</summary>
        public static Chip Drop(Vector3 at)
        {
            Vector3 floor = Places.Floor(at);
            float y = floor.y;
            foreach (var hit in Physics.RaycastAll(floor + Vector3.up * 4, Vector3.down, 5, Player.World, QueryTriggerInteraction.Ignore)) y = Mathf.Max(y, hit.point.y);
            floor.y = y + .75f;
            return Make(floor);
        }

        public static Chip Show(Vector3 at)
        {
            var c = Make(at);
            c.shown = true;
            c.glow.enabled = false;
            c.transform.rotation = Quaternion.Euler(0, 200, 0);                          // to be read from where the story looks
            return c;
        }

        public void Light()
        {
            glow.enabled = true;
            glow.intensity = 1.2f;
            glow.range = 1.4f;
            foreach (var r in GetComponentsInChildren<Renderer>())
                foreach (var m in r.materials)
                    if (m.name.StartsWith("Chip_White")) { m.color = new Color(1, .5f, .1f); m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(3, 1.2f, .2f)); }   // the two letters
        }

        void Update()
        {
            if (shown) return;
            spin += Time.deltaTime * 70;
            transform.rotation = Quaternion.Euler(28, spin, 0);
            if (Falling)
            {
                fell += Time.deltaTime;
                float t = Mathf.Clamp01(fell / Falls);
                Vector3 at = Vector3.Lerp(from, to, t);
                at.y = Mathf.Lerp(from.y, to.y, t * t) + Mathf.Sin(t * Mathf.PI) * .5f;
                transform.position = at;
                return;
            }
            var you = Player.Instance;
            if (Taken || !you || you.Dead || you.Now != Player.State.OnFoot || (you.Position + Vector3.up - transform.position).sqrMagnitude > Reach * Reach) return;
            Taken = true;
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), transform.position, .5f, 1.9f, 10);
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            glow.enabled = false;
            Destroy(gameObject, 1);
        }
    }

    /// <summary>Comes for Otto at Greene Square, and drives to Mercy once there is a way.</summary>
    public sealed class Ambulance : MonoBehaviour
    {
        const float Pace = 8, StreetPace = 11, Near = 20;                         // m/s; m/s; m round a blockage it goes slowly
        List<Vector3> way;
        Vector3[] slow;
        float along;
        /// <summary>It has reached the hospital.</summary>
        public bool There { get; private set; }
        static readonly Collider[] ahead = new Collider[64];
        AudioSource siren;
        Light lamp;

        public static Ambulance Wait(Vector3 at, Quaternion turn)
        {
            var go = CampaignCars.Model("emergency_vehicle");
            if (!go)
            {
                go = new GameObject("Ambulance");
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(box.GetComponent<Collider>());
                box.transform.SetParent(go.transform, false);
                box.transform.localPosition = Vector3.up * 1.5f;
                box.transform.localScale = new Vector3(2.1f, 2.3f, 6);
            }
            else CampaignCars.Forward(go);
            foreach (Transform t in go.transform) if (t.name.StartsWith("COL_")) t.gameObject.SetActive(false);
            go.transform.SetPositionAndRotation(at, turn);
            var a = go.AddComponent<Ambulance>();
            a.lamp = new GameObject("Lamp").AddComponent<Light>();
            a.lamp.transform.SetParent(go.transform, false);
            a.lamp.transform.localPosition = new Vector3(0, 3.2f, 1);
            a.lamp.range = 16;
            a.lamp.intensity = 3;
            return a;
        }

        /// <summary>Along this way, slowly past the places where the rubble was. It stays where the way ends.</summary>
        public void Go(IReadOnlyList<Vector3> path, Vector3[] rubble)
        {
            way = new List<Vector3> { transform.position };
            way.AddRange(path);
            slow = rubble;
            along = 0;
            There = false;
            if (!siren) siren = GameAudio.Source(gameObject);
            siren.clip = GameAudio.Clip("campaign-ambulance-siren");
            siren.loop = true;
            siren.volume = .25f;
            siren.minDistance = 14;
            siren.Play();
        }

        void Update()
        {
            lamp.color = Time.time * 2.5f % 1 < .5f ? Color.red : new Color(.2f, .4f, 1);
            if (way == null || There) return;
            bool near = false;
            foreach (var p in slow) near |= new Vector2(p.x - transform.position.x, p.z - transform.position.z).sqrMagnitude < Near * Near;
            along += (near ? Pace : StreetPace) * Time.deltaTime;
            float left = along;
            for (int i = 1; i < way.Count; i++)
            {
                float leg = Vector3.Distance(way[i - 1], way[i]);
                if (left > leg) { left -= leg; continue; }
                transform.position = Vector3.Lerp(way[i - 1], way[i], left / leg);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(way[i] - way[i - 1]), 1 - Mathf.Exp(-6 * Time.deltaTime));
                Plough();
                return;
            }
            There = true;
            siren.Stop();
        }

        // Rubble that rolled back onto the road after the way was found open, and wrecked cars: pushed out of the way instead of driven through
        void Plough()
        {
            int n = Physics.OverlapBoxNonAlloc(transform.position + transform.forward * 2.2f + Vector3.up * 1.5f, new Vector3(1.35f, 1.25f, 3.2f), ahead,
                transform.rotation, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = ahead[i];
                if (c is MeshCollider || c.transform.IsChildOf(transform) || c.GetComponentInParent<Player>() || c.GetComponentInParent<RallyCar>()) continue;
                var heap = c.GetComponentInParent<Blockage>();
                if (c.TryGetComponent(out Piece piece))
                {
                    if (piece.IsBroken && !piece.IsLatched && (!heap || heap.Cleared)) Explosive.Crumble(piece);
                    continue;
                }
                var body = c.attachedRigidbody;
                if (!body && heap && heap.Cleared) body = c.gameObject.AddComponent<Rigidbody>();   // a flung piece that had come to rest
                if (!body || body.isKinematic) continue;
                float side = Vector3.Dot(c.bounds.center - transform.position, transform.right) < 0 ? -1 : 1;
                body.WakeUp();
                body.linearVelocity = transform.right * (side * 6) + transform.forward * 4 + Vector3.up * 2.5f;
            }
        }
    }

    /// <summary>The old Clarion and its neighbours, 3 km southwest of the gun and past the end of the map. Scenery that falls when the shell lands.</summary>
    public sealed class ClarionSite : MonoBehaviour
    {
        const float Wave = 210, Reach = 700, Takes = 1.6f;                        // m/s; m; s to come down
        static ClarionSite here;
        public static int Buildings { get; private set; }
        public static double Volume { get; private set; }
        readonly List<Transform> blocks = new();

        public static IEnumerator Build()
        {
            Buildings = 0;
            Volume = 0;
            if (here) yield break;
            var town = Resources.LoadAsync<GameObject>("Campaign/clarion_area");
            yield return town;
            var land = Resources.LoadAsync<GameObject>("Campaign/south");
            yield return land;
            here = new GameObject("South of the map").AddComponent<ClarionSite>();
            if (land.asset) here.Add((GameObject)land.asset, Vector3.zero, 0, true);
            yield return null;
            if (town.asset) here.Add((GameObject)town.asset, Places.Clarion, 180);   // Unity reads the file facing back: its signs showed their backs
            Debug.Log($"CAMPAIGN Clarion {here.blocks.Count} buildings, backdrop {(bool)land.asset}");
        }

        void Add(GameObject prefab, Vector3 at, float yaw = 0, bool trimPlayable = false)
        {
            var go = Instantiate(prefab, at, Quaternion.Euler(0, yaw, 0) * prefab.transform.rotation, transform);
            foreach (var f in go.GetComponentsInChildren<MeshFilter>())
            {
                if (trimPlayable && f.name.StartsWith("Trees") && f.sharedMesh)
                {
                    var m = Instantiate(f.sharedMesh);
                    var verts = m.vertices;
                    var world = new Vector3[verts.Length];
                    for (int i = 0; i < verts.Length; i++) world[i] = f.transform.TransformPoint(verts[i]);
                    int dropped = 0;
                    for (int s = 0; s < m.subMeshCount; s++)
                    {
                        var tris = m.GetTriangles(s);
                        var kept = new List<int>(tris.Length);
                        for (int i = 0; i < tris.Length; i += 3)
                        {
                            Vector3 c = (world[tris[i]] + world[tris[i + 1]] + world[tris[i + 2]]) / 3f;
                            if (AlliantTower.PlayableArea.Contains(c.x, c.z)) { dropped++; continue; }
                            kept.Add(tris[i]); kept.Add(tris[i + 1]); kept.Add(tris[i + 2]);
                        }
                        m.SetTriangles(kept, s);
                    }
                    f.sharedMesh = m;
                    Debug.Log($"CAMPAIGN trimmed {dropped} backdrop tree triangles inside playable tiles from {f.name}");
                }
                if (f.name.StartsWith("Building_")) blocks.Add(f.transform);
                if (f.name.StartsWith("Building_") || f.name == "Ground") f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
                f.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // 3 km from anyone
            }
        }

        public static void Fall(Vector3 at)
        {
            if (!here) return;
            foreach (var b in here.blocks)
            {
                var r = b.GetComponent<MeshRenderer>().bounds;
                float d = Vector3.Distance(r.center, at);
                if (d > Reach) continue;
                Buildings++;
                Volume += r.size.x * r.size.y * r.size.z * .6;
                here.StartCoroutine(here.Down(b, d / Wave));
            }
            foreach (Transform part in here.GetComponentsInChildren<Transform>())
                if (part.name.StartsWith("Detail") || part.name.StartsWith("Sign") || part.name.StartsWith("Trees") && part.root != part.parent) here.StartCoroutine(here.Hide(part, .6f));
        }

        IEnumerator Hide(Transform t, float wait)
        {
            yield return new WaitForSeconds(wait);
            if (t && t.TryGetComponent(out MeshRenderer r) && Vector3.Distance(r.bounds.center, Places.Clarion) < Reach) r.enabled = false;
        }

        IEnumerator Down(Transform b, float wait)
        {
            yield return new WaitForSeconds(wait);
            var skin = b.GetComponent<MeshRenderer>();
            var box = skin.bounds;
            SummitDust.Emit(box.center, box.size.magnitude);
            Vector3 size = b.localScale, at = b.position;
            float foot = box.min.y;
            for (float t = 0; t < 1; t += Time.deltaTime / Takes)
            {
                float share = Mathf.Lerp(1, .12f, t * t);
                b.localScale = new Vector3(size.x, size.y * share, size.z);
                b.position = new Vector3(at.x, foot + (at.y - foot) * share, at.z);
                yield return null;
            }
        }
    }

    /// <summary>A red crowbar with worn steel ends: what he has when he has nothing else, or has put the rest away.</summary>
    [DefaultExecutionOrder(80)]                                                   // after the launcher has posed his arms
    public sealed class Crowbar : MonoBehaviour
    {
        const float Swing = .42f, Lands = .45f, Reach = 2.7f, Damage = 150;       // s; share of the swing; m from the shoulder
        Player player;
        PlayerCamera view;
        Transform bar, hand, upper, fore;
        float started = -9;
        bool struck = true;

        public static bool Out => Player.Instance && Player.Instance.TryGetComponent(out Crowbar c) && c.InHand;
        bool InHand => Campaign.Active && !Campaign.Watching && player.Aiming && player.Loadout && player.Loadout.IsHolstered && !player.Dead;

        void Awake()
        {
            player = GetComponent<Player>();
            view = GetComponent<PlayerCamera>();
            var rig = GetComponent<Animator>();
            hand = rig.GetBoneTransform(HumanBodyBones.RightHand);
            upper = rig.GetBoneTransform(HumanBodyBones.RightUpperArm);
            fore = rig.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var go = CampaignCars.Model("crowbar");
            if (!go) return;
            bar = go.transform;
            foreach (var t in go.GetComponentsInChildren<Transform>()) t.gameObject.layer = Player.Layer;
        }

        void OnDestroy() { if (bar) Destroy(bar.gameObject); }

        void LateUpdate()
        {
            bool on = InHand;
            if (bar && bar.gameObject.activeSelf != on) bar.gameObject.SetActive(on);
            if (!on) return;
            float t = (Time.time - started) / Swing;
            if (player.Command.Fire && t > 1 && !player.Climbing) { started = Time.time; struck = false; t = 0; }
            Vector3 look = Quaternion.Euler(0, view.Yaw, 0) * Vector3.forward, right = Vector3.Cross(Vector3.up, look);
            if (t < 1)
            {
                // Up over the shoulder, then down in front
                float lift = t < .35f ? Mathf.SmoothStep(-55, 95, t / .35f) : Mathf.SmoothStep(95, -35, (t - .35f) / .4f);
                Vector3 arm = Quaternion.AngleAxis(-lift, right) * look;
                Turn(upper, fore, arm);
                Turn(fore, hand, Quaternion.AngleAxis(-18, right) * arm);
                Hold(Quaternion.AngleAxis(-38, right) * arm);
                if (!struck && t > Lands) { struck = true; Strike(); }
            }
            else Hold((transform.forward * .8f + Vector3.up * .75f).normalized);
        }

        static void Turn(Transform bone, Transform next, Vector3 way)
        {
            if (bone && next) bone.rotation = Quaternion.FromToRotation(next.position - bone.position, way) * bone.rotation;
        }

        void Hold(Vector3 way)
        {
            if (!bar || !hand) return;
            Vector3 palm = hand.position + (hand.position - fore.position).normalized * .07f;
            bar.SetPositionAndRotation(palm, Quaternion.LookRotation(way, transform.up));
        }

        void Strike()
        {
            Vector3 from = player.Position + Vector3.up * 1.45f;
            if (!Physics.SphereCast(from - view.Look * .2f, .18f, view.Look, out var hit, Reach, Player.World, QueryTriggerInteraction.Ignore)) return;
            if (hit.collider.GetComponent<Piece>()) Explosive.Damage(hit.point, .9f, Damage, 3, null);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(hit.point, 4);
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("metal-2"), hit.point, .6f, UnityEngine.Random.Range(1.3f, 1.55f), 12);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.12f, hit.point);
        }
    }
}
