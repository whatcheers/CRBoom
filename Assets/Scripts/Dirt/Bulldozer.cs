using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
/// <summary>A 20 tonne crawler. Unity moves the body; the tracks stand on the soil's heights at the digging site and on the city's ground elsewhere. The soil pushes back on the blade.</summary>
public sealed class Bulldozer : MonoBehaviour
{
    public static Bulldozer Active { get; private set; }
    const float Mass = 20000, Power = 160000, TopSpeed = 2.9f, Gauge = 2.05f, Contact = 3.0f, ShoeWidth = .62f, TrackHeight = .96f, BladeWidth = 2.3f, WingWidth = .55f, BladeHeight = 1.2f, BladeAhead = 2.55f, Reach = 2.5f;
    public float Throttle, Turn, Lift, Tilt;                       // -1..1, from the driver or a test
    public float BladeEdge { get; private set; } = .35f;           // m of the cutting edge over the track soles
    public float BeltL { get; private set; } public float BeltR { get; private set; } public float Slip { get; private set; } public float BladeLoad { get; private set; } public float Strain { get; private set; } public float Revs { get; private set; } = 700;
    public Rigidbody Body { get; private set; }
    public Player Driver { get; private set; }
    /// <summary>A test holds the levers.</summary>
    public bool Remote;
    public bool Driven => Driver || Remote;

    DirtSite site; BoxCollider hull, plate; Transform blade, armL, armR, stack; readonly List<(int side, float at)> shoes = new(); Mesh tracks; Vector3[] shoeP, shoeN, trackP, trackN; readonly List<Mesh> made = new(); readonly Dictionary<Color, Material> paints = new();
    readonly Vector3[] lastPos = new Vector3[5]; readonly Quaternion[] lastRot = new Quaternion[5]; readonly float[] trackRise = { .13f, .13f }; readonly RaycastHit[] hits = new RaycastHit[12];
    int filteredEpoch;
    HeavyEquipment equipment;
    bool placed, cab; float bladeTilt, rolledL, rolledR, wheel, yaw, pitch = 24, zoom = 11, usualView; Vector3 smoothPush, smoothTwist, eye;
    static readonly Color Yellow = new(.8f, .5f, .04f), Dark = new(.06f, .06f, .065f), Steel = new(.36f, .35f, .34f), Glass = new(.12f, .17f, .2f);

    public static Bulldozer Make(DirtSite site, Vector3 at, float yaw)
    {
        var d = new GameObject("Bulldozer").AddComponent<Bulldozer>(); d.site = site; d.transform.SetPositionAndRotation(at, Quaternion.Euler(0, yaw, 0)); Active = d;
        d.Model(); d.Weld(d.transform); d.Weld(d.blade);
        d.hull = d.gameObject.AddComponent<BoxCollider>(); d.hull.center = new Vector3(0, 1.75f, -.15f); d.hull.size = new Vector3(2.65f, 2.3f, 3.9f);
        d.plate = d.blade.gameObject.AddComponent<BoxCollider>(); d.plate.size = new Vector3(BladeWidth + 1.9f * WingWidth, BladeHeight * .85f, .3f); d.plate.center = new Vector3(0, .08f, .05f);
        d.Body = d.gameObject.AddComponent<Rigidbody>(); d.Body.mass = Mass; d.Body.centerOfMass = new Vector3(0, .95f, .1f); d.Body.inertiaTensor = new Vector3(52000, 58000, 26000); d.Body.inertiaTensorRotation = Quaternion.identity; d.Body.angularDamping = .3f; d.Body.interpolation = RigidbodyInterpolation.Interpolate; d.Body.sleepThreshold = 0;
        d.gameObject.AddComponent<BulldozerEngine>().dozer = d;
        d.equipment = d.gameObject.AddComponent<HeavyEquipment>();
        return d;
    }
    void OnDestroy() { if (Active == this) Active = null; foreach (var m in paints.Values) Destroy(m); foreach (var m in made) Destroy(m); }

    /// <summary>The tracks carry it, so its bodywork must not touch the ground as well.</summary>
    public void PassThrough(Collider ground) { Physics.IgnoreCollision(hull, ground); Physics.IgnoreCollision(plate, ground); }

    public void Put(Vector3 at, float heading)
    {
        Body.position = at; Body.rotation = Quaternion.Euler(0, heading, 0); transform.SetPositionAndRotation(at, Body.rotation); Body.linearVelocity = Body.angularVelocity = Vector3.zero;
        BeltL = BeltR = BladeLoad = 0; BladeEdge = .35f; bladeTilt = 0; placed = false; smoothPush = smoothTwist = Vector3.zero;
        site.Soil?.ForgetReactions();
    }

    // ---- the driver ----
    public static bool InReach(Player p) => Active && !Active.Driver && p && p.IsLocal && p.Aiming && !p.Dead && !SessionManager.Online && Vector3.Distance(Active.hull.ClosestPoint(p.transform.position + Vector3.up * .8f), p.transform.position + Vector3.up * .8f) < Reach;
    public void TakeSeat(Player p)
    {
        Driver = p; yaw = 25; pitch = 24; cab = false; eye = Vector3.zero; var lens = p.fly ? p.fly.GetComponentInChildren<Camera>() : null; if (lens) usualView = lens.fieldOfView;
    }
    public void LeaveSeat()
    {
        var lens = Driver && Driver.fly ? Driver.fly.GetComponentInChildren<Camera>() : null; if (lens && usualView > 0) lens.fieldOfView = usualView;
        Driver = null; Throttle = Turn = Lift = Tilt = 0;
    }
    /// <summary>Where the driver climbs down: the first side with room.</summary>
    public Vector3 DoorStep()
    {
        Physics.SyncTransforms();
        foreach (var way in new[] { new Vector3(-2.1f, 0, -.6f), new Vector3(2.1f, 0, -.6f), new Vector3(0, 0, -3.2f), new Vector3(-2.6f, 0, 2.5f), new Vector3(2.6f, 0, 2.5f) })
        {
            var from = transform.position + Quaternion.Euler(0, transform.eulerAngles.y, 0) * way + Vector3.up * 2.6f;
            if (PlayableArea.Contains(from) && Player.Ground(from, 6, out var ground) && Player.Clear(ground)) return ground + Vector3.up * .05f;
        }
        return transform.position + Vector3.up * 3.2f;                              // hemmed in: onto the roof
    }

    void Update()
    {
        float dt = Time.deltaTime; if (dt <= 0) return;
        if (Driver && Driver.keyboard && !GameMenu.Open && !GameHUD.BlocksGameplay)
        {
            float Key(KeyCode up, KeyCode down) => (Input.GetKey(up) ? 1 : 0) - (Input.GetKey(down) ? 1 : 0);
            Throttle = Mathf.MoveTowards(Throttle, Mathf.Clamp(Key(KeyCode.W, KeyCode.S) + Key(KeyCode.UpArrow, KeyCode.DownArrow), -1, 1), dt * 2.5f);
            Turn = Mathf.MoveTowards(Turn, Mathf.Clamp(Key(KeyCode.D, KeyCode.A) + Key(KeyCode.RightArrow, KeyCode.LeftArrow), -1, 1), dt * 3);
            wheel = Mathf.MoveTowards(Mathf.Clamp(wheel + Input.mouseScrollDelta.y * .16f, -.6f, .6f), 0, dt);
            Lift = Mathf.Clamp(Key(KeyCode.Space, KeyCode.LeftControl) + (wheel > .01f ? 1 : wheel < -.01f ? -1 : 0), -1, 1); Tilt = Key(KeyCode.X, KeyCode.Z);
            if (Input.GetKeyDown(KeyCode.C)) { cab = !cab; yaw = cab ? 0 : 25; pitch = cab ? 20 : 24; }
            if (Input.GetKeyDown(KeyCode.Backspace)) site.Restart();
            var look = Driver.Command.LookDelta; yaw += look.x * 2.4f; pitch = Mathf.Clamp(pitch - look.y * 1.8f, cab ? -30 : 4, 80);
        }
        else if (!Remote) Throttle = Turn = Lift = Tilt = 0;

        // Hydraulics slow down under load. The edge scrapes over road and kerb and does not cut them
        float ease = 1 - .6f * Mathf.Clamp01(BladeLoad / 200000);
        BladeEdge = Mathf.Clamp(BladeEdge + Lift * .55f * ease * dt, -.35f, 1.15f); bladeTilt = Mathf.Clamp(bladeTilt + Tilt * 9 * ease * dt, -9, 9);
        var (bp, br) = BladePose(); float raise = 0;
        for (int i = -2; i <= 2; i++) { var edge = bp + br * new Vector3(i * .7f, -BladeHeight / 2, 0); Under(edge, out float bed, out _); raise = Mathf.Max(raise, bed + .03f - edge.y); }
        if (raise > 0) BladeEdge = Mathf.Min(BladeEdge + Mathf.Min(raise, 1.5f * dt + .02f), 1.15f);
        rolledL += BeltL * dt; rolledR += BeltR * dt; Animate(); TellSoil(dt);
    }

    /// <summary>Height of the ground, and of what cannot be dug under it.</summary>
    float Under(Vector3 at, out float bed, out bool dirt)
    {
        dirt = false;
        if (site.Contains(at)) { bed = site.Soil.BedAt(at); float top = site.Soil.TopAt(at); dirt = top - bed > .06f; return top; }
        int n = Physics.RaycastNonAlloc(at + Vector3.up * 1.2f, Vector3.down, hits, 6, Player.World, QueryTriggerInteraction.Ignore); float best = float.MinValue;
        for (int i = 0; i < n; i++) if (hits[i].collider.attachedRigidbody != Body && hits[i].normal.y > .3f && hits[i].point.y > best) best = hits[i].point.y;
        return bed = best;
    }

    void FixedUpdate()
    {
        float h = Time.fixedDeltaTime; var soil = site.Soil; Vector3 push = Vector3.zero, twist = Vector3.zero, middle = Body.worldCenterOfMass;
        float weight = Body.mass * Physics.gravity.magnitude, support = 0;
        if (filteredEpoch != soil.ReactionEpoch)
        {
            filteredEpoch = soil.ReactionEpoch;
            smoothPush = smoothTwist = Vector3.zero;
        }
        if (placed && site.Awake_ && soil.HasReactions(3))
        {
            for (int i = 0; i < 3; i++) { var (f, t, centre) = soil.Force(i); push += f; twist += t + Vector3.Cross(centre - middle, f); }
            float blend = 1 - Mathf.Exp(-h / .08f);
            smoothPush = Vector3.Lerp(smoothPush, Vector3.ClampMagnitude(push, 2 * weight), blend);
            smoothTwist = Vector3.Lerp(smoothTwist, twist, blend);
        }
        else smoothPush = smoothTwist = Vector3.zero;
        BladeLoad = Mathf.Max(0, -Vector3.Dot(smoothPush, transform.forward));
        float drive = Mathf.Lerp(1, .15f, Mathf.InverseLerp(.65f * weight, 1.3f * weight, BladeLoad));
        float share = Mathf.Abs(Throttle) > .1f ? .6f : .55f, wantL = Mathf.Clamp(Throttle + Turn * share, -1, 1), wantR = Mathf.Clamp(Throttle - Turn * share, -1, 1), pull = 0;
        Vector3 ahead = Body.rotation * Vector3.forward; ahead.y = 0; ahead.Normalize(); var across = Vector3.Cross(Vector3.up, ahead);
        for (int side = -1; side <= 1; side += 2)
        {
            var at = new Vector3[6]; var load = new float[6]; var along = new float[6]; var grip = new float[6];
            for (int i = 0; i < 6; i++)
            {
                at[i] = Body.position + Body.rotation * new Vector3(side * Gauge / 2, 0, (i / 5f - .5f) * Contact);
                float under = Under(at[i], out _, out bool dirt), sink = under + .04f - at[i].y; if (sink <= 0) continue;
                var v = Body.GetPointVelocity(at[i]);
                // Loose ground yields before a delayed surface update can launch a track.
                float bearing = dirt && site.Soil.LooseAt(at[i]) ? weight * .2f : weight * .45f;
                load[i] = Mathf.Clamp(sink * 560000 - v.y * 62000, 0, bearing); along[i] = Vector3.Dot(v, ahead); grip[i] = dirt ? .9f : .72f;
                support += load[i];
                Body.AddForceAtPosition(Vector3.up * load[i] - across * (Mathf.Clamp(Vector3.Dot(v, across) / .15f, -1, 1) * .55f * load[i]), at[i] + Vector3.up * .1f);
            }
            // The belt is light and grips hard, so it takes smaller steps than the body
            const int Parts = 12; float belt = side < 0 ? BeltL : BeltR, want = (side < 0 ? wantL : wantR) * TopSpeed; var force = new float[6];
            for (int k = 0; k < Parts; k++)
            {
                float ground = 0; for (int i = 0; i < 6; i++) { float f = Mathf.Clamp((belt - along[i]) / .22f, -1, 1) * grip[i] * load[i]; ground += f; force[i] += f / Parts; }
                belt = Drive(belt, want, ground, h / Parts, drive);
            }
            for (int i = 0; i < 6; i++) { Body.AddForceAtPosition(ahead * force[i], at[i] + Vector3.up * .1f); pull += force[i]; }
            if (side < 0) BeltL = belt; else BeltR = belt;
        }
        // Limit the delayed blade moment about the tracks. Ground forces and gravity still act freely.
        float supported = Mathf.Min(weight, support);
        var torque = Quaternion.Inverse(Body.rotation) * smoothTwist;
        float pitchLimit = supported * Contact * .4f, rollLimit = supported * (Gauge + ShoeWidth) * .4f;
        torque.x = Mathf.Clamp(torque.x, -pitchLimit, pitchLimit);
        torque.z = Mathf.Clamp(torque.z, -rollLimit, rollLimit);
        torque.y = Mathf.Clamp(torque.y, -pitchLimit, pitchLimit);
        Body.AddForce(smoothPush); Body.AddRelativeTorque(torque);
        // Only the traction left after cutting soil can crush a solid obstacle.
        // PhysX supplies the opposing impulse on the blade.
        float available = Driven && Throttle > 0 ? Mathf.Max(0, pull - BladeLoad) : 0;
        equipment.Drive(plate, available);
        if (Driven)
            ParkedCarManager.PreparePush(plate, Body.GetPointVelocity(plate.transform.position) * h);
        float speed = Vector3.Dot(Body.linearVelocity, transform.forward), fastest = Mathf.Max(Mathf.Abs(BeltL), Mathf.Abs(BeltR));
        Slip = Mathf.Lerp(Slip, Mathf.Clamp01((fastest - Mathf.Abs(speed) - Mathf.Abs(Body.angularVelocity.y) * Gauge / 2) / Mathf.Max(fastest, .4f)), .15f);
        Strain = Mathf.Lerp(Strain, Mathf.Clamp01(Mathf.Abs(pull) / 160000), .1f);
        Revs = Mathf.Lerp(Revs, 750 + 1150 * Mathf.Max(Mathf.Abs(wantL), Mathf.Abs(wantR)) - 380 * Strain + Mathf.Abs(Lift) * 120, .07f);
        if (Body.position.y < -60) Put(site.StartSpot, site.StartYaw);
    }
    static float Drive(float belt, float want, float ground, float h, float drive)
    {
        // Half the engine and half the inertia for each track; brakes are strong
        float room = want == 0 || want * belt < 0 ? 130000 : Mathf.Min(Power / 2 / Mathf.Max(Mathf.Abs(belt), .25f), 130000);
        float motor = Mathf.Clamp((want - belt) * 160000, -room, room);
        if (want > 0 && belt >= 0 && motor > 0) motor *= drive;
        return belt + (motor - ground) / 5200 * h;
    }
    (Vector3, Quaternion) BladePose() => (transform.TransformPoint(new Vector3(0, BladeEdge + BladeHeight / 2, BladeAhead)), transform.rotation * Quaternion.Euler(-14, 0, bladeTilt));

    /// <summary>Middle of the blade, two wings turned ahead, two tracks.</summary>
    void TellSoil(float dt)
    {
        var soil = site.Soil; var (p, r) = BladePose(); var pos = new Vector3[5]; var rot = new Quaternion[5]; var ext = new Vector3[5];
        pos[0] = p; rot[0] = r; ext[0] = new Vector3(BladeWidth / 2, BladeHeight / 2, .16f);
        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1 : 1; var turnIn = r * Quaternion.Euler(0, -side * 25, 0);
            pos[1 + s] = p + r * new Vector3(side * BladeWidth / 2, 0, 0) + turnIn * new Vector3(side * WingWidth / 2, 0, 0); rot[1 + s] = turnIn; ext[1 + s] = new Vector3(WingWidth / 2 + .04f, BladeHeight / 2, .16f);
            // On loose dirt the tracks press in; firm lawn and road carry them
            int soft = 0; for (int i = -1; i <= 1; i++) { var q = transform.TransformPoint(new Vector3(side * Gauge / 2, 0, i * 1.2f)); if (site.Contains(q) && soil.LooseAt(q)) soft++; }
            trackRise[s] = Mathf.Lerp(trackRise[s], soft > 0 ? .03f : .13f, .15f);
            pos[3 + s] = transform.TransformPoint(new Vector3(side * Gauge / 2, TrackHeight / 2 + trackRise[s], 0)); rot[3 + s] = transform.rotation; ext[3 + s] = new Vector3(ShoeWidth / 2, TrackHeight / 2, Contact / 2 + TrackHeight / 2);
        }
        if ((pos[0] - lastPos[0]).sqrMagnitude > 1) placed = false;                // it was set down somewhere else
        if (!placed) { soil.ForgetReactions(); smoothPush = smoothTwist = Vector3.zero; BladeLoad = 0; }
        for (int i = 0; i < 5; i++)
        {
            if (!placed) { lastPos[i] = pos[i]; lastRot[i] = rot[i]; }
            var d = rot[i] * Quaternion.Inverse(lastRot[i]); if (d.w < 0) d = new Quaternion(-d.x, -d.y, -d.z, -d.w);
            soil.colliders[i] = new DirtSim.Collider { centre = lastPos[i], rotation = lastRot[i], extent = ext[i], velocity = (pos[i] - lastPos[i]) / dt, spin = new Vector3(d.x, d.y, d.z) * (2 / dt), shape = i < 3 ? (uint)DirtSim.Box : DirtSim.Track, friction = i < 3 ? .35f : .7f, belt = i < 3 ? 0 : i == 3 ? BeltL : BeltR };
            lastPos[i] = pos[i]; lastRot[i] = rot[i];
        }
        placed = true; soil.colliderCount = 5; soil.level = transform.position.y - .8f; soil.focus = transform.TransformPoint(new Vector3(0, 0, 1.6f));
    }

    // ---- camera and instruments ----
    void LateUpdate()
    {
        if (!Driver || !Driver.fly) return;
        var view = Driver.fly.transform; var lens = view.GetComponentInChildren<Camera>();
        if (cab)
        {
            view.SetPositionAndRotation(transform.TransformPoint(new Vector3(0, 2.76f, .12f)), transform.rotation * Quaternion.Euler(pitch, yaw, 0)); if (lens) lens.fieldOfView = 70; return;
        }
        var aim = transform.TransformPoint(new Vector3(0, 1.2f, 1)); var back = Quaternion.Euler(pitch, transform.eulerAngles.y + yaw, 0) * Vector3.back; float far = zoom;
        int n = Physics.SphereCastNonAlloc(aim, .3f, back, hits, zoom, Player.World, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (hits[i].collider.attachedRigidbody != Body && hits[i].distance > 0) far = Mathf.Min(far, hits[i].distance);
        far = Mathf.Max(far, 4); var want = aim + back * far; eye = eye == Vector3.zero ? want : Vector3.Lerp(eye, want, 1 - Mathf.Exp(-9 * Time.deltaTime));
        view.SetPositionAndRotation(eye, Quaternion.LookRotation(aim - eye)); if (lens) lens.fieldOfView = 55;
    }
    public void DrawHud(float sw, float sh)
    {
        float speed = Mathf.Abs(Vector3.Dot(Body.linearVelocity, transform.forward)) * 3.6f;
        Ui.Over(new Rect(0, sh - 112, sw, 36), $"{speed:0.0} km/h     Blade {BladeEdge * 100:+0;-0;0} cm     Pushing {BladeLoad / 9810:0.0} t     On the road {site.OnRoad:0.0} m\u00b3", Ui.Body, Ui.Cream, TextAnchor.MiddleCenter);
        Ui.Over(new Rect(0, sh - 70, sw, 36), "WASD drive     Wheel or Space / Ctrl blade     Z X tilt     C cab     Backspace new dirt     E climb out", Ui.Body, Ui.Fade(Ui.Cream, .75f), TextAnchor.MiddleCenter);
    }

    // ---- looks, plain for now ----
    Transform Part(string n, Transform parent, Vector3 at, Vector3 size, Color c, Quaternion? turned = null)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube); DestroyImmediate(g.GetComponent<Collider>()); g.name = n; g.transform.SetParent(parent, false); g.transform.localPosition = at; g.transform.localScale = size; g.transform.localRotation = turned ?? Quaternion.identity;
        if (!paints.TryGetValue(c, out var m)) paints[c] = m = new Material(Resources.Load<Shader>("Dirt/DirtPlain")) { color = c }; g.GetComponent<Renderer>().sharedMaterial = m; return g.transform;
    }
    void Model()
    {
        var t = transform; Part("Belly", t, new(0, .75f, -.1f), new(1.35f, .7f, 3.5f), Dark); Part("Hood", t, new(0, 1.36f, .95f), new(.95f, .58f, 1.75f), Yellow); Part("Nose", t, new(0, 1.33f, 1.86f), new(.88f, .52f, .1f), Dark);
        for (int i = 0; i < 5; i++) Part("Grille", t, new(0, 1.13f + i * .1f, 1.93f), new(.8f, .035f, .04f), Steel);
        Part("Tank", t, new(0, 1.5f, -1.65f), new(1.5f, .85f, .7f), Yellow); Part("Cab floor", t, new(0, 1.4f, -.65f), new(1.6f, .5f, 1.4f), Yellow);
        foreach (var x in new[] { -.72f, .72f }) foreach (var z in new[] { -1.28f, .02f }) Part("Post", t, new(x, 2.25f, z), new(.09f, 1.3f, .09f), Dark);
        Part("Windows", t, new(0, 2.25f, -.63f), new(1.38f, 1.2f, 1.24f), Glass); Part("Roof", t, new(0, 2.95f, -.63f), new(1.65f, .12f, 1.55f), Yellow);
        stack = Part("Exhaust", t, new(.38f, 1.98f, 1.2f), new(.07f, .7f, .07f), Dark); Part("Air filter", t, new(-.36f, 1.74f, 1.1f), new(.16f, .22f, .16f), Dark);
        foreach (var x in new[] { -.4f, .4f }) Part("Light", t, new(x, 3.05f, .1f), new(.22f, .13f, .08f), Color.white);
        for (int s = -1; s <= 1; s += 2)
        {
            Part("Frame", t, new(s * Gauge / 2, TrackHeight / 2, 0), new(.34f, .34f, Contact), Yellow); Part("Fender", t, new(s * Gauge / 2, 1.16f, -.6f), new(.66f, .06f, 1.9f), Yellow);
            for (int i = 0; i < 7; i++) Wheel(new(s * Gauge / 2, .24f, (i / 6f - .5f) * (Contact - .3f)), .2f); Wheel(new(s * Gauge / 2, TrackHeight / 2, Contact / 2), .4f); Wheel(new(s * Gauge / 2, TrackHeight / 2, -Contact / 2), .4f);
            for (int i = 0; i < 38; i++) shoes.Add((s, i / 38f));
        }
        blade = new GameObject("Blade").transform; blade.SetParent(t, false);
        // A curved plate from slats, hollow side ahead
        void Plate(Transform p, float width) { for (int i = 0; i < 8; i++) { float a = (i / 7f - .5f) * 1.15f; Part("Plate", p, new(0, Mathf.Sin(a) * 1.1f, .13f + (1 - Mathf.Cos(a)) * 1.0f - .1f), new(width, .185f, .05f), i == 0 ? Steel : Yellow, Quaternion.Euler(-a * Mathf.Rad2Deg, 0, 0)); } }
        Plate(blade, BladeWidth); foreach (var x in new[] { -.8f, 0, .8f }) Part("Rib", blade, new(x, 0, -.03f), new(.08f, 1, .2f), Yellow);
        for (int s = -1; s <= 1; s += 2) { var w = new GameObject("Wing").transform; w.SetParent(blade, false); var q = Quaternion.Euler(0, -s * 25, 0); w.localRotation = q; w.localPosition = new Vector3(s * BladeWidth / 2, 0, 0) + q * new Vector3(s * WingWidth / 2, 0, 0); Plate(w, WingWidth + .06f); }
        armL = Part("Arm", t, Vector3.zero, Vector3.one, Yellow); armR = Part("Arm", t, Vector3.zero, Vector3.one, Yellow); Animate();
    }
    // Both tracks are one mesh, bent anew every frame
    void MakeTracks()
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); var m = cube.GetComponent<MeshFilter>().sharedMesh; DestroyImmediate(cube); var p = m.vertices; var n = m.normals; var tri = m.triangles; int c = p.Length;
        shoeP = new Vector3[c * 2]; shoeN = new Vector3[c * 2]; var one = new int[tri.Length * 2];
        for (int i = 0; i < c; i++) { shoeP[i] = Vector3.Scale(p[i], new(ShoeWidth, .05f, .2f)); shoeP[c + i] = new Vector3(0, .045f, -.07f) + Vector3.Scale(p[i], new(ShoeWidth, .07f, .03f)); shoeN[i] = shoeN[c + i] = n[i]; }
        for (int i = 0; i < tri.Length; i++) { one[i] = tri[i]; one[tri.Length + i] = tri[i] + c; }
        trackP = new Vector3[shoes.Count * c * 2]; trackN = new Vector3[trackP.Length]; var all = new int[shoes.Count * one.Length]; for (int k = 0; k < shoes.Count; k++) for (int i = 0; i < one.Length; i++) all[k * one.Length + i] = one[i] + k * c * 2;
        tracks = new Mesh { name = "Tracks", vertices = trackP, normals = trackN, triangles = all, bounds = new Bounds(new Vector3(0, .5f, 0), new Vector3(3, 1.2f, 4.5f)) }; tracks.MarkDynamic(); made.Add(tracks);
        var g = new GameObject("Tracks"); g.transform.SetParent(transform, false); g.AddComponent<MeshFilter>().sharedMesh = tracks; g.AddComponent<MeshRenderer>().sharedMaterial = paints[Steel];
    }
    // Everything that moves together becomes one mesh per colour
    void Weld(Transform root)
    {
        var groups = new Dictionary<Material, List<CombineInstance>>(); var gone = new List<GameObject>();
        foreach (var f in root.GetComponentsInChildren<MeshFilter>())
        {
            if (f.sharedMesh == tracks || f.transform == armL || f.transform == armR || root != blade && f.transform.IsChildOf(blade)) continue;
            var mat = f.GetComponent<MeshRenderer>().sharedMaterial; if (!groups.TryGetValue(mat, out var list)) groups[mat] = list = new(); list.Add(new CombineInstance { mesh = f.sharedMesh, transform = root.worldToLocalMatrix * f.transform.localToWorldMatrix }); gone.Add(f.gameObject);
        }
        foreach (var (mat, list) in groups)
        {
            var m = new Mesh { name = "Bulldozer part" }; m.CombineMeshes(list.ToArray(), true, true); made.Add(m); var g = new GameObject(mat.color == Dark ? "Dark parts" : "Parts"); g.transform.SetParent(root, false); g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        foreach (var g in gone) if (g) DestroyImmediate(g);
    }
    void Wheel(Vector3 at, float r) { var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder); DestroyImmediate(g.GetComponent<Collider>()); g.transform.SetParent(transform, false); g.transform.localPosition = at; g.transform.localRotation = Quaternion.Euler(0, 0, 90); g.transform.localScale = new Vector3(r * 2, .2f, r * 2); Part("x", g.transform, Vector3.zero, Vector3.zero, Dark); g.GetComponent<Renderer>().sharedMaterial = paints[Dark]; }
    void Animate()
    {
        var (p, r) = BladePose(); blade.SetPositionAndRotation(p, r);
        for (int s = 0; s < 2; s++) { float x = (s == 0 ? -1 : 1) * 1.42f; Vector3 a = new(x, .5f, -.2f), b = transform.InverseTransformPoint(p + r * new Vector3(x * .85f, -.25f, -.12f)); var arm = s == 0 ? armL : armR; arm.localPosition = (a + b) / 2; arm.localRotation = Quaternion.LookRotation(b - a); arm.localScale = new Vector3(.14f, .24f, (b - a).magnitude); }
        const float R = TrackHeight / 2 - .05f, Bend = Mathf.PI * R, Round = 2 * (Contact + Bend);
        if (!tracks) MakeTracks();
        for (int k = 0; k < shoes.Count; k++)
        {
            var (side, at) = shoes[k];
            float w = Mathf.Repeat(at * Round - (side < 0 ? rolledL : rolledR), Round); Vector3 q; float a;       // backwards along the ground, up behind, forwards on top
            if (w < Contact) { q = new(0, -R, w - Contact / 2); a = 180; }
            else if (w < Contact + Bend) { float c = (w - Contact) / R; q = new(0, -Mathf.Cos(c) * R, Contact / 2 + Mathf.Sin(c) * R); a = 180 - c * Mathf.Rad2Deg; }
            else if (w < 2 * Contact + Bend) { q = new(0, R, Contact / 2 - (w - Contact - Bend)); a = 0; }
            else { float c = (w - 2 * Contact - Bend) / R; q = new(0, Mathf.Cos(c) * R, -Contact / 2 - Mathf.Sin(c) * R); a = -c * Mathf.Rad2Deg; }
            Vector3 spot = new Vector3(side * Gauge / 2, TrackHeight / 2 + .02f, 0) + q; var turned = Quaternion.Euler(a, 0, 0);
            for (int v = 0, to = k * shoeP.Length; v < shoeP.Length; v++, to++) { trackP[to] = spot + turned * shoeP[v]; trackN[to] = turned * shoeN[v]; }
        }
        tracks.SetVertices(trackP); tracks.SetNormals(trackN);
    }
}
}
