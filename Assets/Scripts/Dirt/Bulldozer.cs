using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
/// <summary>D8H 46A with a straight 8S blade. Unity moves the body; the tracks stand on the soil's heights at the digging site and on the city's ground elsewhere. The soil pushes back on the blade.</summary>
public sealed partial class Bulldozer : MonoBehaviour
{
    public static Bulldozer Active { get; private set; }
    // TractorData D8H 46A, seven-roller frame. Approximate working mass includes canopy and blade.
    const float Mass = 26000, Power = 201340, TopSpeed = 2.8f;
    const float Gauge = 2.1336f, Contact = 3.1496f, ShoeWidth = .5588f, TrackHeight = 1.25f;
    const float BladeWidth = 3.9878f, BladeHeight = 1.331f, BladeAhead = 3.65f, Reach = 2.5f;
    public float HydraulicLoad => Mathf.Max(Mathf.Abs(Lift), Mathf.Abs(Tilt));
    public float Throttle, Turn, Lift, Tilt;                       // -1..1, from the driver or a test
    public float BladeEdge { get; private set; } = .35f;           // m of the cutting edge over the track soles
    public float BeltL { get; private set; } public float BeltR { get; private set; } public float Slip { get; private set; } public float BladeLoad { get; private set; } public float Strain { get; private set; } public float Revs { get; private set; } = 550;
    public Rigidbody Body { get; private set; }
    public Player Driver { get; private set; }
    /// <summary>A test holds the levers.</summary>
    public bool Remote;
    public bool Driven => Driver || Remote;

    DirtSite site; BoxCollider hull, plate; Transform blade, armL, armR, stack; readonly List<(int side, float at)> shoes = new(); Mesh tracks; Vector3[] shoeP, shoeN, trackP, trackN; readonly List<Mesh> made = new(); readonly Dictionary<Color, Material> paints = new();
    readonly Vector3[] lastPos = new Vector3[5]; readonly Quaternion[] lastRot = new Quaternion[5]; readonly float[] trackRise = { .13f, .13f }; readonly RaycastHit[] hits = new RaycastHit[64];
    int filteredEpoch;
    HeavyEquipment equipment;
    bool placed, cab; float bladeTilt, rolledL, rolledR, wheel, yaw, pitch = 24, zoom = 11, usualView; Vector3 smoothPush, smoothTwist, eye;
    static readonly Color Yellow = new(.8f, .5f, .04f), Dark = new(.06f, .06f, .065f), Steel = new(.36f, .35f, .34f), Glass = new(.12f, .17f, .2f);

    public static Bulldozer Make(DirtSite site, Vector3 at, float yaw)
    {
        var d = new GameObject("Bulldozer").AddComponent<Bulldozer>(); d.site = site; d.transform.SetPositionAndRotation(at, Quaternion.Euler(0, yaw, 0)); Active = d;
        d.Model(); d.Markings(); d.Weld(d.transform); d.Weld(d.blade);
        var finish = new MaterialPropertyBlock();
        finish.SetFloat("_Blade", 1);
        foreach (var panel in d.blade.GetComponentsInChildren<MeshRenderer>()) panel.SetPropertyBlock(finish);
        d.hull = d.gameObject.AddComponent<BoxCollider>(); d.hull.center = new Vector3(0, 1.75f, -.15f); d.hull.size = new Vector3(Gauge + ShoeWidth, 2.55f, 4.4f);
        d.plate = d.blade.gameObject.AddComponent<BoxCollider>(); d.plate.size = new Vector3(BladeWidth, BladeHeight * .85f, .3f); d.plate.center = new Vector3(0, .08f, .05f);
        d.Body = d.gameObject.AddComponent<Rigidbody>(); d.Body.mass = Mass; d.Body.centerOfMass = new Vector3(0, .95f, .1f); d.Body.inertiaTensor = new Vector3(72000, 80000, 35000); d.Body.inertiaTensorRotation = Quaternion.identity; d.Body.angularDamping = .3f; d.Body.interpolation = RigidbodyInterpolation.Interpolate; d.Body.sleepThreshold = 0;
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
            if (Input.GetKeyDown(KeyCode.Backspace)) site.RecoverMachine();
            var look = Driver.Command.LookDelta; yaw += look.x * 2.4f; pitch = Mathf.Clamp(pitch - look.y * 1.8f, cab ? -30 : 4, 80);
        }
        else if (!Remote) Throttle = Turn = Lift = Tilt = 0;

        // Hydraulics slow down under load. The edge scrapes over road and kerb and does not cut them
        float ease = 1 - .6f * Mathf.Clamp01(BladeLoad / 200000);
        BladeEdge = Mathf.Clamp(BladeEdge + Lift * .55f * ease * dt, -.35f, 1.15f); bladeTilt = Mathf.Clamp(bladeTilt + Tilt * 9 * ease * dt, -9, 9);
        var (bp, br) = BladePose(); float raise = 0;
        for (int i = -2; i <= 2; i++) { var edge = bp + br * new Vector3(i * BladeWidth / 4, -BladeHeight / 2, Lip); Under(edge, out float bed, out _); raise = Mathf.Max(raise, bed + .03f - edge.y); }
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
        // Sunk below the road in one long frame, or the ray found only rubble: the map still knows where the ground is
        if (best < at.y - .3f && site.City.HeightAt(at.x, at.z) is { } map && map > best && map < at.y + 4) best = map;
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
        Revs = Mathf.Lerp(Revs, GovernedRpm(wantL, wantR), 1 - Mathf.Exp(-h / .28f));
        if (Body.position.y < -60 && !site.Contains(Body.position)) Put(site.StartSpot, site.StartYaw);
        else Surface(h);
    }

    float under, rolled;                                                    // s below the ground; s on its roof or side
    // Rolled over or thrown through the ground: after half a second it stands on top again, where it went down
    void Surface(float h)
    {
        var at = Body.worldCenterOfMass; float? ground = site.Contains(at) ? site.Soil.BedAt(at) : site.City.HeightAt(at.x, at.z);
        bool lost = ground is { } g && at.y < g - .5f;
        // On a road that runs under something, the map's ground can be overhead: there it stands on something
        if (lost && !site.Contains(at)) { int n = Physics.RaycastNonAlloc(at, Vector3.down, hits, 6, Player.World, QueryTriggerInteraction.Ignore); for (int i = 0; i < n; i++) if (hits[i].collider.attachedRigidbody != Body) lost = false; }
        under = lost ? under + h : 0;
        rolled = !lost && Body.rotation * Vector3.up is { y: < .3f } && Body.linearVelocity.sqrMagnitude < 1 ? rolled + h : 0;
        if (rolled > 3) { Debug.Log("DIRT bulldozer was on its roof, stood up"); rolled = 0; Put(Body.worldCenterOfMass + Vector3.up * .3f, Body.rotation.eulerAngles.y); return; }
        if (under < .5f) return;
        under = 0; var spot = new Vector3(at.x, (site.Contains(at) ? Mathf.Max(ground.Value, site.Soil.TopAt(at)) : ground.Value) + .3f, at.z);
        Debug.Log($"DIRT bulldozer was {ground.Value - at.y:0.0} m under the ground, put back at {spot}"); Put(spot, Body.rotation.eulerAngles.y);
    }
    float GovernedRpm(float left, float right)
    {
        float demand = Mathf.Clamp01(Mathf.Max(Mathf.Abs(left), Mathf.Abs(right)));
        float governor = Mathf.Lerp(550, 1400, Mathf.Max(demand, .48f * HydraulicLoad));
        return Mathf.Max(550, governor - 260 * Strain * demand - 60 * HydraulicLoad);
    }
    static float Drive(float belt, float want, float ground, float h, float drive)
    {
        // Half the engine and half the inertia for each track; brakes are strong
        float room = want == 0 || want * belt < 0 ? 130000 : Mathf.Min(Power / 2 / Mathf.Max(Mathf.Abs(belt), .25f), 130000);
        float motor = Mathf.Clamp((want - belt) * 160000, -room, room);
        if (want > 0 && belt >= 0 && motor > 0) motor *= drive;
        return belt + (motor - ground) / 5200 * h;
    }
    const float Lip = .19f;
    (Vector3, Quaternion) BladePose()
    {
        var rotation = Quaternion.Euler(-14, 0, bladeTilt);
        var edge = rotation * new Vector3(0, -BladeHeight / 2, Lip);
        var centre = new Vector3(0, BladeEdge - edge.y, BladeAhead);
        return (transform.TransformPoint(centre), transform.rotation * rotation);
    }

    /// <summary>Three adjacent strips of the straight blade and two tracks. Keep the solver reaction indices stable.</summary>
    void TellSoil(float dt)
    {
        var soil = site.Soil; var (p, r) = BladePose(); var pos = new Vector3[5]; var rot = new Quaternion[5]; var ext = new Vector3[5];
        pos[0] = p + r * Vector3.forward * (Lip - .16f); rot[0] = r; ext[0] = new Vector3(BladeWidth / 6, BladeHeight / 2, .16f);
        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1 : 1;
            pos[1 + s] = pos[0] + r * new Vector3(side * BladeWidth / 3, 0, 0);
            rot[1 + s] = r; ext[1 + s] = ext[0];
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
            view.SetPositionAndRotation(transform.TransformPoint(new Vector3(0, 2.76f, -.75f)), transform.rotation * Quaternion.Euler(pitch, yaw, 0)); if (lens) lens.fieldOfView = 70; return;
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
        Ui.Over(new Rect(0, sh - 112, sw, 36), $"D8H     {Revs:0} rpm     {speed:0.0} km/h     Blade {BladeEdge * 100:+0;-0;0} cm     Pushing {BladeLoad / 9810:0.0} t     On the road {site.OnRoad:0.0} m\u00b3", Ui.Body, Ui.Cream, TextAnchor.MiddleCenter);
        Ui.Over(new Rect(0, sh - 70, sw, 36), "WASD drive     Wheel or Space / Ctrl blade     Z X tilt     C cab     Backspace recover    Shift+Backspace reset soil     E climb out", Ui.Body, Ui.Fade(Ui.Cream, .75f), TextAnchor.MiddleCenter);
    }

    // D8H open station. Static pieces are batched by paint after assembly.
    readonly Transform[] liftBarrel = new Transform[2], liftRod = new Transform[2], brace = new Transform[2];
    Transform Part(string n, Transform parent, Vector3 at, Vector3 size, Color c, Quaternion? turned = null, PrimitiveType shape = PrimitiveType.Cube)
    {
        var g = GameObject.CreatePrimitive(shape);
        DestroyImmediate(g.GetComponent<Collider>());
        g.name = n;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = at;
        g.transform.localScale = size;
        g.transform.localRotation = turned ?? Quaternion.identity;
        if (!paints.TryGetValue(c, out var m)) paints[c] = m = new Material(Resources.Load<Shader>("Dirt/D8Finish")) { color = c };
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g.transform;
    }

    void Model()
    {
        var t = transform;
        Color ochre = new(.61f,.34f,.055f), gold = new(.96f,.65f,.13f), chrome = new(.72f,.73f,.71f);
        var across = Quaternion.Euler(0,0,90);
        var forward = Quaternion.Euler(90,0,0);
        void Box(string name, Vector3 center, Vector3 size, Color color, float angle = 0) =>
            Part(name,t,center,size,color,Quaternion.Euler(angle,0,0));
        Transform Drum(Vector3 center, float diameter, float length, Color color, Quaternion? rotation = null) =>
            Part("Round", t, center, new(diameter,length/2,diameter),color,rotation,PrimitiveType.Cylinder);

        Box("Belly",new(0,.91f,-.2f),new(1.48f,1,4.45f),ochre);
        Box("Drawbar",new(0,.57f,-2.69f),new(.85f,.17f,.55f),Steel);
        Drum(new(0,.65f,-2.82f),.14f,.36f,Dark);
        void Pipe(float diameter, Color finish, params Vector3[] points)
        {
            for(int i=1;i<points.Length;i++)
            {
                Vector3 span=points[i]-points[i-1];
                Drum((points[i]+points[i-1])/2,diameter,span.magnitude+diameter*.28f,finish,
                    Quaternion.FromToRotation(Vector3.up,span));
            }
        }

        // Exposed inline six, pump and hard lines on the right, exhaust on the left.
        Box("Crankcase",new(0,1.5f,1.08f),new(.76f,.59f,1.92f),ochre);
        Box("Head",new(0,1.96f,1.06f),new(.72f,.31f,1.73f),Yellow);
        Box("Bonnet",new(0,2.29f,1.05f),new(1.29f,.14f,2.05f),Yellow);
        Box("Radiator guard",new(0,1.56f,2.24f),new(1.45f,1.6f,.52f),Yellow);
        Box("Radiator",new(0,1.62f,2.51f),new(1.24f,1.07f,.04f),Dark);
        for(int i=0;i<16;i++) Box("Grille",new(0,1.14f+i*.064f,2.54f),new(1.24f,.023f,.04f),Steel);
        Box("Center bar",new(0,1.62f,2.56f),new(.058f,1.08f,.045f),Yellow);
        Box("Injection pump",new(.48f,1.61f,.87f),new(.21f,.16f,.84f),ochre);
        Drum(new(.5f,1.53f,.86f),.17f,.98f,Yellow,forward);
        Drum(new(-.5f,1.95f,1.08f),.146f,1.56f,Steel,forward);
        Drum(new(.48f,2.04f,1.06f),.127f,1.62f,ochre,forward);
        for(int i=0;i<6;i++)
        {
            float z=.36f+i*.275f, pump=.54f+i*.13f;
            Box("Rocker cover",new(0,2.15f,z),new(.58f,.113f,.248f),ochre);
            Drum(new(-.42f,1.95f,z),.126f,.21f,Steel,across);
            Drum(new(.41f,2.04f,z),.098f,.19f,Yellow,across);
            Drum(new(.52f,1.705f,pump),.048f,.078f,Steel);
            Pipe(.019f,chrome,new(.52f,1.74f,pump),new(.52f,1.81f,pump),
                new(.545f,1.94f,z),new(.545f,2.13f,z),new(.26f,2.13f,z));
        }
        Pipe(.15f,Steel,new(-.5f,1.95f,.55f),new(-.5f,2.14f,.55f),new(.32f,2.14f,.55f),new(.32f,2.39f,.55f));
        // Hot side. Flanges, filter heads and oil lines break up the block casting.
        Color iron = new(.205f,.174f,.135f);
        for(int i=0;i<6;i++)
        {
            float z=.36f+i*.275f;
            Drum(new(-.5f,1.95f,z),.173f,.038f,iron,forward);
            Box("Inspection cover",new(-.394f,1.623f,z),new(.042f,.234f,.245f),Yellow);
            foreach(int sign in new[]{-1,1})
                Drum(new(-.424f,1.68f,z+.08f*sign),.036f,.035f,iron,across);
        }
        Drum(new(-.545f,1.97f,.55f),.37f,.18f,iron,across);
        Drum(new(-.648f,1.97f,.55f),.26f,.09f,Steel,across);
        Drum(new(-.705f,1.97f,.55f),.154f,.05f,iron,across);
        Pipe(.105f,Steel,new(-.68f,1.96f,.55f),new(-.68f,1.77f,.4f),
            new(-.68f,1.59f,.4f),new(-.62f,1.51f,.58f),new(-.62f,1.51f,1.08f),new(-.4f,1.51f,1.17f));
        Pipe(.052f,iron,new(-.56f,1.8f,1.74f),new(-.56f,1.81f,1.06f),
            new(-.55f,1.7f,.94f),new(-.55f,1.39f,.94f));
        for(int i=0;i<2;i++)
        {
            float z=1.37f+i*.23f;
            Drum(new(-.56f,1.586f,z),.18f,.35f,Yellow);
            Drum(new(-.56f,1.744f,z),.196f,.055f,iron);
            Drum(new(-.56f,1.436f,z),.181f,.03f,Steel);
        }
        for(int i=-14;i<=14;i++)
            Box("Radiator mesh",new(i*.041f,1.62f,2.534f),new(.011f,1.065f,.018f),iron);
        // Rear service cover and two pinned tow lugs.
        Box("Final drive cover",new(0,1.03f,-2.45f),new(1.26f,.72f,.17f),Yellow);
        for(int s=-1;s<=1;s+=2)
        {
            Box("Hitch lug",new(s*.54f,.96f,-2.61f),new(.11f,.43f,.23f),ochre);
            Drum(new(s*.54f,.96f,-2.68f),.145f,.185f,Steel,across);
            for(int i=-2;i<=2;i++)
                Drum(new(i*.196f,1.03f+s*.28f,-2.554f),.055f,.044f,iron,forward);
            Box("Fuel strap",new(s*.68f,1.79f,-2.092f),new(.06f,.52f,.036f),ochre);
        }
        Drum(new(.32f,2.397f,.55f),.2f,.08f,Steel);
        stack = Drum(new(.32f,2.75f,.55f),.134f,.7f,Dark);
        Drum(new(.32f,3.08f,.55f),.16f,.04f,Steel);
        Drum(new(-.32f,2.45f,1.2f),.235f,.2f,Steel);
        Drum(new(-.32f,2.57f,1.2f),.31f,.058f,Dark);

        Box("Deck",new(0,1.43f,-1.11f),new(1.95f,.23f,2.28f),Yellow);
        Box("Rear case",new(0,1.43f,-1.92f),new(1.93f,.52f,.85f),ochre);
        Box("Fuel tank",new(0,1.798f,-1.86f),new(1.944f,.533f,.44f),Yellow);
        Drum(new(-.57f,2.09f,-1.86f),.19f,.08f,Steel);
        Box("Seat base",new(0,1.68f,-.92f),new(.55f,.32f,.56f),Steel);
        Box("Cushion",new(0,1.86f,-.92f),new(.73f,.15f,.63f),Dark);
        Box("Seat back",new(0,2.14f,-1.24f),new(.72f,.59f,.14f),Dark,-10);
        Box("Console",new(0,1.94f,-.08f),new(1.2f,.79f,.22f),Yellow);
        Box("Dash",new(0,2.17f,-.2f),new(.95f,.22f,.05f),Dark);
        for(int i=-2;i<=2;i++)
        {
            Drum(new(i*.18f,2.17f,-.24f),.14f,.033f,chrome,forward);
            Drum(new(i*.18f,2.17f,-.26f),.118f,.018f,Glass,forward);
            Part("Needle",t,new(i*.18f,2.19f,-.272f),new(.008f,.057f,.009f),Color.white,Quaternion.Euler(0,0,i*26));
        }
        Box("Canopy",new(0,3.22f,-.64f),new(2.08f,.1f,2.02f),Yellow);
        Box("Headliner",new(0,3.15f,-.64f),new(1.9f,.06f,1.88f),Dark);
        blade = new GameObject("Blade").transform;
        blade.SetParent(t,false);
        // Join successive points on a parabola so the cutting edge follows BladeEdge.
        Vector3 Profile(float u) => new(0,u*BladeHeight/2,Lip*u*u);
        for(int i=0;i<12;i++)
        {
            Vector3 a=Profile(i/6f-1), b=Profile((i+1)/6f-1);
            Part("Moldboard",blade,(a+b)/2,new(BladeWidth,(b-a).magnitude+.005f,.065f),
                i==0 ? Steel : i<4 ? chrome : Yellow,Quaternion.FromToRotation(Vector3.up,b-a));
        }
        Part("Top rail",blade,new(0,.6f,.07f),new(BladeWidth,.125f,.21f),gold);
        Part("Torque box",blade,new(0,-.24f,-.12f),new(BladeWidth-.08f,.35f,.26f),ochre);
        for(int i=-9;i<=9;i++)
            Part("Bolt",blade,new(i*.204f,-.6f,.198f),new(.04f,.015f,.04f),Dark,forward,PrimitiveType.Cylinder);
        for(int i=-3;i<=3;i++)
            Part("Rib",blade,new(i*.61f,.09f,-.071f),new(.084f,1.02f,.19f),Yellow);

        for(int s=-1;s<=1;s+=2)
        {
            float x=s*Gauge/2;
            // Round the leading edge of each saddle tank around the operator.
            Box("Tank flank",new(s*.775f,1.79f,-1.3f),new(.4f,.55f,.8f),Yellow);
            Drum(new(s*.775f,1.79f,-.9f),.55f,.393f,Yellow,across);
            Box("Tank foot",new(s*.775f,1.64f,-.8f),new(.392f,.25f,.32f),Yellow);
            Box("Engine sill",new(s*.56f,1.28f,1.08f),new(.29f,.22f,2.08f),Yellow);
            for(int j=0;j<2;j++)
            {
                float z=1.58f+j*.195f;
                Drum(new(s*.51f,1.59f,z),.155f,.34f,Yellow);
                Drum(new(s*.51f,1.74f,z),.176f,.042f,Steel);
                Pipe(.043f,Dark,new(s*.52f,1.77f,z),new(s*.52f,1.85f,z),new(s*.35f,1.9f,z));
                float hx=s*(.62f+j*.052f);
                Pipe(.034f,Dark,new(hx,1.45f,.16f),new(hx,2.12f,.29f),new(hx,2.17f,.49f),
                    new(hx,2.17f,1.39f),new(hx,2.52f,1.47f),new(s*.91f,2.52f,1.55f));
            }
            Pipe(.14f,ochre,new(s*.63f,1.48f,2.24f),new(s*.82f,2.52f,1.55f));
            Pipe(.12f,Yellow,new(s*.59f,2.3f,1.25f),new(s*.82f,2.52f,1.55f));
            Box("Walkway",new(x,1.34f,-.97f),new(.61f,.082f,2.46f),Yellow);
            Box("Step",new(x,1.389f,-.66f),new(.52f,.021f,1.38f),Steel);
            Box("Armrest",new(s*.47f,2.02f,-1),new(.15f,.13f,.56f),Dark);
            Drum(new(s*.48f,1.82f,-.54f),.045f,.69f,Steel,Quaternion.Euler(-15,0,0));
            Drum(new(s*.48f,2.17f,-.63f),.089f,.145f,Dark);
            foreach(float z in new[]{-1.55f,.27f})
            {
                Box("Upright",new(s*.85f,2.28f,z),new(.11f,1.72f,.12f),Dark);
                Box("Mount",new(s*.85f,1.58f,z),new(.18f,.31f,.19f),ochre);
            }
            Box("Roof rib",new(s*.86f,3.28f,-.64f),new(.07f,.035f,1.95f),gold);
            Drum(new(s*.84f,2.95f,.37f),.195f,.18f,Dark,forward);
            Drum(new(s*.84f,2.95f,.464f),.155f,.021f,Color.white,forward);
            Box("Frame",new(x,.57f,0),new(.39f,.33f,Contact),ochre);
            Box("Rail",new(x,.72f,0),new(.43f,.07f,Contact),Yellow);
            for(int i=0;i<7;i++)
            {
                float z=(i-3)*.335f;
                Drum(new(x,.254f,z),.29f,.34f,Dark,across);
                Drum(new(x+s*.212f,.254f,z),.16f,.051f,Steel,across);
            }
            foreach(int end in new[]{-1,1})
            {
                float z=end*Contact/2;
                Drum(new(x,.625f,z),.936f,.35f,Dark,across);
                Drum(new(x+s*.19f,.625f,z),.83f,.066f,ochre,across);
                if(end<0)
                {
                    for(int tooth=0;tooth<16;tooth++)
                    {
                        float phase=tooth*360f/16;
                        var rot=Quaternion.Euler(phase,0,0);
                        Part("Drive tooth",t,new Vector3(x,.625f,z)+rot*Vector3.up*.473f,
                            new(.29f,.082f,.067f),ochre,rot);
                    }
                }
                else Drum(new(x+s*.222f,.625f,z),.773f,.023f,Dark,across);
                Drum(new(x+s*.22f,.625f,z),.69f,.04f,Steel,across);
                Drum(new(x+s*.24f,.625f,z),.46f,.083f,Yellow,across);
                Drum(new(x+s*.283f,.625f,z),.24f,.04f,ochre,across);
                for(int i=0;i<10;i++)
                {
                    float a=i*Mathf.PI/5;
                    Drum(new(x+s*.249f,.625f+.28f*Mathf.Sin(a),z+.28f*Mathf.Cos(a)),.05f,.03f,Dark,across);
                }
                Box("Carrier stand",new(x,.86f,end*.72f),new(.19f,.28f,.165f),Yellow);
                Drum(new(x, .946f,end*.72f),.276f,.32f,Dark,across);
                Drum(new(x+s*.17f, .946f,end*.72f),.151f,.051f,Yellow,across);
            }
            for(int i=0;i<46;i++) shoes.Add((s,i/46f));
            Drum(new(s*1.37f,.59f,-.74f),.31f,.47f,Yellow,across);
            Drum(new(s*.83f,2.52f,1.55f),.29f,.38f,ochre,across);
            Part("Trunnion",blade,new(s*.9f,.27f,-.13f),new(.24f,.28f,.34f),Yellow);
            Part("End plate",blade,new(s*(BladeWidth/2-.04f),0,.08f),new(.083f,BladeHeight,.28f),ochre);
            int index=(s+1)/2;
            liftBarrel[index]=Part("Lift cylinder",t,Vector3.zero,Vector3.one,Yellow,null,PrimitiveType.Cylinder);
            liftRod[index]=Part("Piston",t,Vector3.zero,Vector3.one,chrome,null,PrimitiveType.Cylinder);
            brace[index]=Part("Tilt strut",t,Vector3.zero,Vector3.one,ochre,null,PrimitiveType.Cylinder);
        }
        armL=Part("Push beam",t,Vector3.zero,Vector3.one,Yellow);
        armR=Part("Push beam",t,Vector3.zero,Vector3.one,Yellow);
        Animate();
    }
    // Both tracks are one mesh, bent anew every frame
    void MakeTracks()
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); var m = cube.GetComponent<MeshFilter>().sharedMesh; DestroyImmediate(cube); var p = m.vertices; var n = m.normals; var tri = m.triangles; int c = p.Length;
        // Each repeating shoe carries a grouser, two chain plates and a transverse pin.
        const int pieces=6;
        int stride=c*pieces;
        shoeP=new Vector3[stride];
        shoeN=new Vector3[stride];
        var one=new int[tri.Length*pieces];
        void Block(int index,Vector3 center,Vector3 scale,Quaternion rotation)
        {
            for(int i=0;i<c;i++)
            {
                shoeP[index*c+i]=center+rotation*Vector3.Scale(p[i],scale);
                shoeN[index*c+i]=rotation*n[i];
            }
            for(int i=0;i<tri.Length;i++) one[index*tri.Length+i]=tri[i]+index*c;
        }
        Block(0,Vector3.zero,new(ShoeWidth,.036f,.202f),Quaternion.identity);
        Block(1,new(0,.046f,-.063f),new(ShoeWidth,.066f,.036f),Quaternion.Euler(-8,0,0));
        Block(2,new(-.199f,-.059f,0),new(.045f,.088f,.191f),Quaternion.identity);
        Block(3,new(.199f,-.059f,0),new(.045f,.088f,.191f),Quaternion.identity);
        Block(4,new(0,-.064f,.096f),new(.485f,.056f,.056f),Quaternion.identity);
        Block(5,new(0,-.064f,.096f),new(.48f,.056f,.056f),Quaternion.Euler(45,0,0));
        trackP=new Vector3[shoes.Count*stride];
        trackN=new Vector3[trackP.Length];
        var all=new int[shoes.Count*one.Length];
        for(int k=0;k<shoes.Count;k++)
            for(int i=0;i<one.Length;i++) all[k*one.Length+i]=one[i]+k*stride;
        tracks = new Mesh { name = "Tracks", vertices = trackP, normals = trackN, triangles = all, bounds = new Bounds(new Vector3(0, .5f, 0), new Vector3(3, 1.6f, 4.6f)) }; tracks.MarkDynamic(); made.Add(tracks);
        var g = new GameObject("Tracks"); g.transform.SetParent(transform, false); g.AddComponent<MeshFilter>().sharedMesh = tracks; g.AddComponent<MeshRenderer>().sharedMaterial = paints[Steel];
    }
    // Everything that moves together becomes one mesh per colour
    void Weld(Transform root)
    {
        var groups = new Dictionary<Material, List<CombineInstance>>(); var gone = new List<GameObject>();
        foreach (var f in root.GetComponentsInChildren<MeshFilter>())
        {
            if (System.Array.IndexOf(liftBarrel,f.transform)>=0 || System.Array.IndexOf(liftRod,f.transform)>=0 || System.Array.IndexOf(brace,f.transform)>=0 || f.sharedMesh == tracks || f.transform == armL || f.transform == armR || root != blade && f.transform.IsChildOf(blade)) continue;
            var mat = f.GetComponent<MeshRenderer>().sharedMaterial; if (!groups.TryGetValue(mat, out var list)) groups[mat] = list = new(); list.Add(new CombineInstance { mesh = f.sharedMesh, transform = root.worldToLocalMatrix * f.transform.localToWorldMatrix }); gone.Add(f.gameObject);
        }
        foreach (var (mat, list) in groups)
        {
            var m = new Mesh { name = "Bulldozer part" }; m.CombineMeshes(list.ToArray(), true, true); made.Add(m); var g = new GameObject(mat.color == Dark ? "Dark parts" : "Parts"); g.transform.SetParent(root, false); g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        foreach (var g in gone) if (g) DestroyImmediate(g);
    }

    void Animate()
    {
        var (p, r) = BladePose(); blade.SetPositionAndRotation(p, r);
        static void CylinderBetween(Transform part,Vector3 a,Vector3 b,float diameter)
        {
            part.localPosition=(a+b)/2;
            part.localRotation=Quaternion.FromToRotation(Vector3.up,b-a);
            part.localScale=new(diameter,(b-a).magnitude/2,diameter);
        }
        for(int i=0;i<2;i++)
        {
            int s=i*2-1;
            Vector3 Joint(float x,float y,float z) => transform.InverseTransformPoint(p+r*new Vector3(s*x,y,z));
            Vector3 a=new(s*1.5f,.59f,-.74f), b=Joint(1.5f,-.24f,-.12f);
            var beam=i==0 ? armL : armR;
            beam.localPosition=(a+b)/2;
            beam.localRotation=Quaternion.LookRotation(b-a);
            beam.localScale=new(.282f,.355f,(b-a).magnitude);
            CylinderBetween(brace[i],Vector3.Lerp(a,b,.63f),Joint(1.5f,.52f,-.05f),.152f);
            Vector3 top=new(s*.9f,2.52f,1.55f), bottom=Joint(.9f,.27f,-.21f);
            var sleeve=top+(bottom-top).normalized*Mathf.Min(1.47f,(bottom-top).magnitude*.88f);
            CylinderBetween(liftBarrel[i],top,sleeve,.224f);
            CylinderBetween(liftRod[i],sleeve,bottom,.102f);
        }
        const float R = TrackHeight / 2 - .08f, Bend = Mathf.PI * R, Round = 2 * (Contact + Bend);
        if (!tracks) MakeTracks();
        for (int k = 0; k < shoes.Count; k++)
        {
            var (side, at) = shoes[k];
            float w = Mathf.Repeat(at * Round - (side < 0 ? rolledL : rolledR), Round); Vector3 q; float a;       // backwards along the ground, up behind, forwards on top
            if (w < Contact) { q = new(0, -R, w - Contact / 2); a = 180; }
            else if (w < Contact + Bend) { float c = (w - Contact) / R; q = new(0, -Mathf.Cos(c) * R, Contact / 2 + Mathf.Sin(c) * R); a = 180 - c * Mathf.Rad2Deg; }
            else if (w < 2 * Contact + Bend)
            {
                float z=Contact/2-(w-Contact-Bend);
                float span=Mathf.Abs(z)<.72f ? 1.44f : Contact/2-.72f;
                float u=Mathf.Abs(z)<.72f ? .5f+z/span : (Mathf.Abs(z)-.72f)/span;
                float depth=.029f*span;
                q=new(0,R-4*depth*u*(1-u),z);
                a=Mathf.Atan(4*depth*(1-2*u)/span*(z<-.72f ? -1 : 1))*Mathf.Rad2Deg;
            }
            else { float c = (w - 2 * Contact - Bend) / R; q = new(0, Mathf.Cos(c) * R, -Contact / 2 - Mathf.Sin(c) * R); a = -c * Mathf.Rad2Deg; }
            Vector3 spot = new Vector3(side * Gauge / 2, TrackHeight / 2, 0) + q; var turned = Quaternion.Euler(a, 0, 0);
            for (int v = 0, to = k * shoeP.Length; v < shoeP.Length; v++, to++) { trackP[to] = spot + turned * shoeP[v]; trackN[to] = turned * shoeN[v]; }
        }
        tracks.SetVertices(trackP); tracks.SetNormals(trackN);
    }
}
}
