using System;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Walking, running, jumping and the animations for them. Player decides when it may move.</summary>
    [RequireComponent(typeof(CharacterController), typeof(Animation))]
    public class PlayerWalk : MonoBehaviour
    {
        public const float Height = 1.8f, Radius = .3f;
        const float HardLanding = 8.8f;                                           // m/s, a fall of about 4 m
        const float VoidY = -50f;                                                 // below any ground or riverbed in the city

        public float walkSpeed = 1.8f, runSpeed = 5.5f, jumpSpeed = 4.3f, turnSpeed = 12f;
        [Tooltip("Metres covered by one loop of the clip.")]
        public float walkStride = 1.5f, runStride = 3.4f;
        public Transform root;                                                    // Bip01: the clips walk it forward, which is undone here

        [NonSerialized] public Vector2 move;                                      // right and forward as the camera sees it
        [NonSerialized] public bool run, jump;
        [NonSerialized] public float? aimYaw;                                     // set: he keeps facing about this way, and steps sideways and backwards

        public bool Grounded => body.enabled && body.isGrounded;
        public Vector3 Velocity => velocity;
        public Vector3 Safe { get; private set; }                                 // the last solid ground he stood on that cannot collapse

        CharacterController body;
        AnimationState idle, walk, running;
        Player player;
        PlayerCamera view;
        Vector3 velocity;
        float pace, phase, air, nextSafe;
        bool backwards, shuffling;
        const float MostTwist = 60f;                                              // degrees between his legs and where he aims

        const float FootUp = .16f, FootDown = .125f;                              // ankle heights in metres; it is .1 up when standing
        Transform[] feet;
        readonly bool[] lifted = new bool[2];
        AudioClip[] steps;
        int lastStep;

        Transform car;
        Vector3 door;
        float stepping;
        Action atDoor;

        void Awake()
        {
            body = GetComponent<CharacterController>();
            body.minMoveDistance = 0;                                             // otherwise small steps at high frame rates are dropped
            player = GetComponent<Player>();
            view = GetComponent<PlayerCamera>();
            idle = Use("idle", 1);
            walk = Use("walk", 0);
            running = Use("run", 0);
            Safe = transform.position;
            feet = GetComponentsInChildren<Transform>().Where(t => t.name == "Bip01 L Foot" || t.name == "Bip01 R Foot").ToArray();
            steps = GameAudio.Clips("step");
        }

        AnimationState Use(string name, float weight)
        {
            var s = GetComponent<Animation>()[name];
            s.wrapMode = WrapMode.Loop;
            s.enabled = true;
            s.weight = weight;
            if (name != "idle") s.speed = 0;                                      // stepped by distance, so the feet do not slide
            return s;
        }

        public void ReadKeyboard(bool active)
        {
            float Key(KeyCode k) => Input.GetKey(k) ? 1 : 0;
            move = active ? new Vector2(Key(KeyCode.D) - Key(KeyCode.A), Key(KeyCode.W) - Key(KeyCode.S)) : Vector2.zero;
            run = active && Input.GetKey(KeyCode.LeftShift);
            if (active && Input.GetKeyDown(KeyCode.Space)) jump = true;
        }

        public void Place(Vector3 at, Vector3 speed, Vector3? newSafe = null)
        {
            body.enabled = false;
            transform.position = at;
            body.enabled = true;
            velocity = speed;
            air = 0;
            if (newSafe.HasValue)
            {
                Safe = newSafe.Value;
                nextSafe = Time.time + .5f;
            }
        }

        public void Stop()
        {
            body.enabled = false;
            car = null;
            jump = false;
            velocity = Vector3.zero;
        }

        /// <summary>Walks to a car door, then calls back.</summary>
        public void StepTo(Transform toCar, Vector3 localDoor, Action then)
        {
            Stop();
            car = toCar;
            door = localDoor;
            atDoor = then;
            stepping = 0;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            if (player.Now == Player.State.GettingIn) Step(dt);
            else if (player.Now == Player.State.OnFoot) Walk(dt);
            Animate(dt);
        }

        void Step(float dt)
        {
            stepping += dt;
            Vector3 to = car.TransformPoint(door) - transform.position;
            to.y = 0;
            float far = to.magnitude, go = Mathf.Min(far, 3 * dt);
            pace = go / dt;
            if (far > .05f && stepping < 1.2f)
            {
                transform.position += to / far * go;
                Turn(to, dt);
                return;
            }
            car = null;
            atDoor();
        }

        void Walk(float dt)
        {
            bool wading = InWater(transform.position, out float waterY);
            Vector2 want = Vector2.ClampMagnitude(move, 1);
            float maxSpeed = (run ? runSpeed : walkSpeed) * (wading ? 0.65f : 1f);
            Vector3 go = Quaternion.Euler(0, view.Yaw, 0) * new Vector3(want.x, 0, want.y) * maxSpeed;
            bool ground = body.isGrounded;
            Vector3 flat = Vector3.MoveTowards(new Vector3(velocity.x, 0, velocity.z), go, (ground ? 22 : 5) * dt);
            float fall = velocity.y;
            if (jump && air < .1f) { fall = jumpSpeed; air = .1f; }
            else if (ground) fall = -3;                                           // a little downward keeps him on slopes and kerbs
            else if (fall == -3) fall = 0;                                        // stepped off an edge
            jump = false;
            fall += Physics.gravity.y * dt;
            if (wading && transform.position.y < waterY - 0.85f)
            {
                float targetVy = (waterY - 0.85f - transform.position.y) * 6f;
                fall = Mathf.Max(fall, targetVy);
            }
            velocity = new Vector3(flat.x, fall, flat.z);
            bool moving = go.sqrMagnitude > .01f;
            if (aimYaw.HasValue) TurnToAim(moving, go, aimYaw.Value, dt);
            else { backwards = false; if (moving) Turn(go, dt); }

            Vector3 before = transform.position;
            if ((body.Move(velocity * dt) & CollisionFlags.Above) != 0) velocity.y = Mathf.Min(velocity.y, 0);
            Vector3 moved = (transform.position - before) / dt;
            pace = new Vector2(moved.x, moved.z).magnitude;                       // what he really covered: no running on the spot against a wall

            if (!body.isGrounded) air += dt;
            else if (-fall > HardLanding) { player.Knock(new Vector3(flat.x, -2, flat.z)); return; }
            else { air = 0; velocity.y = -3; Remember(); }
            if (FellOutOfWorld(transform.position) || InRiver(transform.position)) Place(Safe, Vector3.zero);
        }

        void Turn(Vector3 toward, float dt) =>
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(new Vector3(toward.x, 0, toward.z)), 1 - Mathf.Exp(-turnSpeed * dt));

        void TurnToAim(bool moving, Vector3 go, float aim, float dt)
        {
            if (!moving)                                                          // standing: the body turns first, the feet once it has turned far
            {
                float off = Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.y, aim));
                if (off > 45) shuffling = true; else if (off < 4) shuffling = false;
                backwards = false;
                if (shuffling) Turn(Quaternion.Euler(0, aim, 0) * Vector3.forward, dt);
                return;
            }
            shuffling = false;
            float side = Mathf.DeltaAngle(aim, Quaternion.LookRotation(go).eulerAngles.y);
            backwards = Mathf.Abs(side) > (backwards ? 85 : 100);
            if (backwards) side = Mathf.DeltaAngle(180, side);
            Turn(Quaternion.Euler(0, aim + Mathf.Clamp(side, -MostTwist, MostTwist), 0) * Vector3.forward, dt);
        }

        void Remember()
        {
            if (Time.time < nextSafe) return;
            nextSafe = Time.time + .5f;
            if (InWater(transform.position, out _)) return;
            if (Physics.Raycast(transform.position + Vector3.up, Vector3.down, out var hit, 1.5f, Player.World)
                && !hit.rigidbody && !hit.collider.GetComponent<Piece>() && !hit.collider.GetComponent<BreakableBuilding>()) Safe = transform.position;
        }

        public bool FellOutOfWorld(Vector3 at) =>
            at.y < VoidY && !Physics.Raycast(at + Vector3.up, Vector3.down, 500f, Player.World, QueryTriggerInteraction.Ignore);

        public bool InRiver(Vector3 at)
        {
            var rp = RiverPhysics.Instance;
            return rp != null && rp.SampleWaterY(at, out float wy) && at.y < wy - 1.2f;
        }

        bool InWater(Vector3 at, out float waterY)
        {
            var rp = RiverPhysics.Instance;
            if (rp != null && rp.SampleWaterY(at, out waterY) && at.y < waterY + 0.1f)
                return true;
            waterY = 0f;
            return false;
        }

        void Animate(float dt)
        {
            bool flying = player.Now == Player.State.OnFoot && air > .12f;
            float speed = flying ? runSpeed : pace;
            float toRun = Mathf.InverseLerp(walkSpeed * 1.1f, runSpeed * .8f, speed), toWalk = Mathf.InverseLerp(.1f, 1f, speed) * (1 - toRun);
            float ease = 1 - Mathf.Exp(-12 * dt);
            walk.weight = Mathf.Lerp(walk.weight, toWalk, ease);
            running.weight = Mathf.Lerp(running.weight, toRun, ease);
            idle.weight = Mathf.Max(0, 1 - walk.weight - running.weight);
            if (flying) phase = Mathf.MoveTowards(phase, .25f, dt * .8f);         // no jump clip: hold him in mid-stride
            else phase = Mathf.Repeat(phase + (backwards ? -speed : speed) * dt / Mathf.Lerp(walkStride, runStride, toRun), 1);
            walk.normalizedTime = running.normalizedTime = phase;
        }

        void LateUpdate()
        {
            if (player.Now == Player.State.Down) return;
            root.localPosition = new Vector3(0, root.localPosition.y, 0);
            for (int i = 0; i < feet.Length; i++)
            {
                float height = feet[i].position.y - transform.position.y;
                if (height > FootUp || air > .12f) lifted[i] = true;
                else if (height < FootDown && lifted[i])
                {
                    lifted[i] = false;
                    if (pace > .5f && player.Now != Player.State.InCar) Footstep(feet[i].position);
                }
            }
        }

        void Footstep(Vector3 at)
        {
            if (steps.Length < 2 || !GameAudio.Instance) return;
            lastStep = (lastStep + UnityEngine.Random.Range(1, steps.Length)) % steps.Length;   // never the same one twice running
            GameAudio.Instance.Play(steps[lastStep], at, Mathf.Lerp(.16f, .34f, pace / runSpeed), UnityEngine.Random.Range(.94f, 1.06f), 4);
        }
    }
}
