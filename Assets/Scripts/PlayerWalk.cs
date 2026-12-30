using System;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Walking, running, jumping and the animations for them. Player decides when it may move.</summary>
    [RequireComponent(typeof(CharacterController), typeof(Animator))]
    public partial class PlayerWalk : MonoBehaviour
    {
        public const float Height = 1.72f, Radius = .3f;
        const float VoidY = -50f;                                                 // below any ground or riverbed in the city

        public float walkSpeed = 1.9f, runSpeed = 6f, jumpSpeed = 4.65f, turnSpeed = 14f;
        [Tooltip("With Shift held. runSpeed is the usual speed, walkSpeed only shapes the gait.")]
        public float boostSpeed = 9.5f, climbSpeed = 2.4f, climbBoost = 3.8f;
        [Tooltip("Metres covered by a full left/right gait cycle.")]
        public float walkStride = 1.45f, runStride = 3.25f;

        [NonSerialized] public Vector2 move;                                      // right and forward as the camera sees it
        [NonSerialized] public bool run, jump;
        [NonSerialized] public float? aimYaw;                                     // set: he keeps facing about this way, and steps sideways and backwards

        public bool Grounded => body.enabled && body.isGrounded;
        public bool CanTumble => player.Aiming && body.enabled && !Grounded && !Climbing
            && air >= .08f && !GetComponent<PlayerRagdoll>().Rising;
        public bool Climbing { get; private set; }
        Vector3? ledge;
        public Vector3 Velocity => velocity;
        public Vector3 Safe { get; private set; }                                 // the last solid ground he stood on that cannot collapse
        public float PeakAirY { get; private set; }
        internal bool AirTracked => airTracked;
        bool airTracked;

        CharacterController body;
        Player player;
        PlayerCamera view;
        Vector3 velocity;
        float pace, phase, air, nextSafe;
        bool shuffling;
        float jumpBuffer;
        Vector3 rocketImpulse;
        bool rocketFlight;
        /// <summary>Rocket jumps so far, counting each blast.</summary>
        public int RocketJumps { get; private set; }
        // Physics can detect flying debris before the next movement tick consumes the boost.
        public bool RocketJumping => rocketFlight || rocketImpulse.sqrMagnitude > 0;
        Vector3 travel;
        AudioClip[] concrete, marble, grass, dirt, wood, metal, carpet;
        AudioClip lastStep;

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
            Safe = transform.position;
            BindPose();
            concrete = GameAudio.Clips("step");
            if (concrete.Length == 0) concrete = GameAudio.Clips("heel-concrete");
            marble = GameAudio.Clips("heel-marble");
            grass = GameAudio.Clips("heel-grass");
            dirt = GameAudio.Clips("heel-dirt");
            wood = GameAudio.Clips("heel-wood");
            metal = GameAudio.Clips("heel-metal");
            carpet = GameAudio.Clips("step-carpet");
        }

        internal void SetInput(PlayerCommand command, bool active)
        {
            move = active ? command.Move : Vector2.zero;
            run = active && command.Run;
            if (active && command.Jump) jump = true;
        }

        public void Place(Vector3 at, Vector3 speed, Vector3? newSafe = null)
        {
            EndClimb();
            body.enabled = false;
            transform.position = at;
            body.enabled = true;
            velocity = speed;
            ResetGait();
            rocketImpulse = Vector3.zero;
            rocketFlight = jump = false;
            jumpBuffer = 0;
            air = 0;
            PeakAirY = at.y;
            airTracked = true;
            if (newSafe.HasValue)
            {
                Safe = newSafe.Value;
                nextSafe = Time.time + .5f;
            }
        }

        public void Stop()
        {
            EndClimb();
            body.enabled = false;
            car = null;
            ResetGait();
            rocketImpulse = Vector3.zero;
            rocketFlight = jump = false;
            jumpBuffer = 0;
            velocity = Vector3.zero;
            airTracked = false;
            PeakAirY = transform.position.y;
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

        internal void ReplicaPose(Vector3 speed, bool grounded, bool climbing)
        {
            if (body.enabled) body.enabled = false;
            velocity = speed;
            travel = Vector3.ProjectOnPlane(speed, Vector3.up);
            pace = travel.magnitude;
            Climbing = climbing;
            air = grounded ? 0f : .2f;
        }

        internal void Correct(Vector3 offset, Vector3 speed)
        {
            if (offset.sqrMagnitude > 4f) Place(transform.position + offset, speed);
            else if (body.enabled && offset.sqrMagnitude > .0004f)
                body.Move(Vector3.ClampMagnitude(offset * .25f, .18f));
        }

        void Update()
        {
            if (player.Replica) return;
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            if (player.Now == Player.State.GettingIn) Step(dt);
            else if (player.Now == Player.State.OnFoot) { Walk(dt); Free(dt); }
        }

        const float PennedFor = 2.5f, PennedIn = .8f, Elbow = 1.3f;               // s of trying; m he has not got away from; m of rubble that gives way
        float penned;
        int tried;                                                                // eighths of a circle he has pushed towards
        Vector3 pennedAt;

        // Shut in by rubble: once he has pushed three ways and got nowhere, what is loose round him goes to dust
        void Free(float dt)
        {
            Vector3 off = transform.position - pennedAt;
            off.y = 0;
            if (off.sqrMagnitude > PennedIn * PennedIn || Climbing) { pennedAt = transform.position; penned = 0; tried = 0; return; }
            if (move.sqrMagnitude < .1f) return;
            penned += dt;
            float way = Mathf.Atan2(move.x, move.y) * Mathf.Rad2Deg + view.Yaw;
            tried |= 1 << (Mathf.RoundToInt(way / 45) & 7);
            int ways = 0;
            for (int b = tried; b != 0; b &= b - 1) ways++;
            if (penned < PennedFor || ways < 3) return;
            penned = 0;
            tried = 0;
            foreach (var hit in Physics.OverlapCapsule(transform.position + Vector3.up * .5f, transform.position + Vector3.up * (Height - .3f), Elbow, Player.World, QueryTriggerInteraction.Ignore))
                if (hit is not MeshCollider && hit.TryGetComponent(out AlliantTower.Piece p) && p.IsBroken && !p.IsLatched) AlliantTower.Explosive.Crumble(p);
        }

        void Step(float dt)
        {
            stepping += dt;
            Vector3 to = car.TransformPoint(door) - transform.position;
            to.y = 0;
            float far = to.magnitude, go = Mathf.Min(far, 3 * dt);
            pace = go / dt;
            travel = to.normalized * pace;
            duck = Mathf.InverseLerp(.85f, .05f, far);
            if (far > .05f && stepping < 1.2f)
            {
                transform.position += to / far * go;
                Turn(to, dt);
                return;
            }
            car = null;
            atDoor();
        }

        // Queue until after the ground/jump decision so either script order adds to a jump.
        public bool RocketJump(Vector3 centre, float radius, float speed, bool own = true)
        {
            if (!body.enabled || !player.Aiming || speed <= 0) return false;
            Vector3 away = transform.position + Vector3.up - centre;
            float distance = away.magnitude;
            if (distance >= radius) return false;
            float strength = speed * (1 - Mathf.InverseLerp(1, radius, distance));
            away.y = Mathf.Max(.35f, away.y);
            rocketImpulse += (away.normalized + Vector3.up * .25f).normalized * strength;
            if (own) RocketJumps++;
            return true;
        }

        void EndClimb()
        {
            Climbing = false;
            ledge = null;
        }

        public void StartClimb(Vector3 at, Vector3 wallForward)
        {
            Place(at, Vector3.zero);
            Vector3 flat = Vector3.ProjectOnPlane(wallForward, Vector3.up);
            if (flat.sqrMagnitude > .0001f) transform.rotation = Quaternion.LookRotation(flat);
            Climbing = true;
            air = .1f;
            airTracked = false;
            PeakAirY = at.y;
        }

        /// <summary>Somewhere to pull himself up to from here: behind the top of the wall, or on it if it is too thin to stand behind.</summary>
        internal static bool Ledge(Vector3 feet, Vector3 wall, Vector3 forward, out Vector3 top)
        {
            foreach (float far in new[] { Radius + .12f, .1f })
            {
                Vector3 probe = wall + forward * far;
                probe.y = feet.y + 1.15f;
                if (!Player.Ground(probe, .95f, out top) || !PlayableArea.Contains(top) || !Player.Clear(top + Vector3.up * .06f)) continue;
                // A parapet can stand between him and the roof behind it
                Vector3 from = new(feet.x, top.y + .06f, feet.z), across = top + Vector3.up * .06f - from;
                if (!Physics.CapsuleCast(from + Vector3.up * (Radius + .15f), from + Vector3.up * (Height - Radius), Radius - .02f, across.normalized, across.magnitude,
                    Player.World, QueryTriggerInteraction.Ignore)) return true;
            }
            top = default;
            return false;
        }

        bool TryClimb(float dt, Vector3 forward, bool requested)
        {
            if (!requested || !player.Aiming || RocketJumping || GetComponent<PlayerRagdoll>().Rising) return false;

            Vector3 feet = transform.position;
            Vector3 up = Vector3.up;
            bool Wall(float height, Vector3 dir, out RaycastHit hit) =>
                Physics.Raycast(feet + up * height, dir, out hit, Radius + .26f, Player.World, QueryTriggerInteraction.Ignore)
                && Mathf.Abs(hit.normal.y) < .28f && Vector3.Dot(hit.normal, dir) < -.72f
                && (!hit.rigidbody || hit.rigidbody.isKinematic);

            Vector3 climbDir = forward;
            if (Climbing && !Wall(1f, climbDir, out _) && !Wall(.38f, climbDir, out _))
            {
                Vector3 facing = Vector3.ProjectOnPlane(transform.forward, up);
                if (facing.sqrMagnitude > .0001f) climbDir = facing.normalized;
            }

            Vector3 step = up * ((run ? climbBoost : climbSpeed) * dt);
            if (!ledge.HasValue)
            {
                if (!Wall(1f, climbDir, out var wall) && !Wall(.38f, climbDir, out wall)) return false;
                climbDir = Vector3.ProjectOnPlane(-wall.normal, up).normalized;
                if (Ledge(feet, wall.point, climbDir, out var top)) ledge = top;
                else step += climbDir * Mathf.Clamp(wall.distance - Radius - .02f, 0, dt);
            }
            if (ledge.HasValue)
            {
                // Lift the feet above the lip before moving across. Sweep both legs of
                // the move with the controller so even a newly fallen beam blocks it.
                Vector3 target = ledge.Value;
                if (!Player.Ground(target + up * .1f, .2f, out _) || !Player.Clear(target + up * .06f)) return false;
                Vector3 across = Vector3.ProjectOnPlane(target - feet, up);
                if (across.magnitude < .04f || Vector3.Dot(across, climbDir) <= 0) return false;
                float lift = target.y + .06f - feet.y;
                step = lift > .002f ? up * Mathf.Min(lift, step.y) : Vector3.ClampMagnitude(across, 3f * dt);
            }
            Turn(climbDir, dt);
            body.Move(step);
            if (Vector3.Dot(transform.position - feet, step) < .05f * step.sqrMagnitude) return false;
            Climbing = true;
            velocity = travel = Vector3.zero;
            jump = false;
            jumpBuffer = pace = 0;
            air = .1f;
            airTracked = false;
            PeakAirY = transform.position.y;
            return true;
        }

        public void Tumble()
        {
            if (CanTumble) player.Knock(velocity + rocketImpulse, voluntary: true);
        }

        // Coast without input. Keep launch speed, but don't build speed by strafing. The boost pushes harder and allows more.
        internal static Vector3 SteerAir(Vector3 flat, Vector3 input, float dt, float most = 6f)
        {
            float limit = Mathf.Max(most, flat.magnitude);
            return Vector3.ClampMagnitude(flat + Vector3.ClampMagnitude(input, 1f) * (13f / 6f * most * dt), limit);
        }

        void Walk(float dt)
        {
            if (player.Command.Tumble && CanTumble)
            {
                Tumble();
                return;
            }
            bool requested = move.y > 0 && player.Command.Climb;
            if (TryClimb(dt, Quaternion.Euler(0, view.Yaw, 0) * Vector3.forward, requested)) return;
            EndClimb();
            bool wading = InWater(transform.position, out float waterY);
            if (wading)
            {
                PeakAirY = transform.position.y;
                airTracked = false;
            }
            Vector2 want = Vector2.ClampMagnitude(move, 1);
            float maxSpeed = (run ? boostSpeed : runSpeed) * (wading ? 0.65f : 1f);
            Vector3 input = Quaternion.Euler(0, view.Yaw, 0) * new Vector3(want.x, 0, want.y);
            Vector3 go = input * maxSpeed;
            bool ground = body.isGrounded;
            Vector3 flat = new Vector3(velocity.x, 0, velocity.z);
            if (ground || wading)
                flat = Vector3.MoveTowards(flat, go, runSpeed / (want.sqrMagnitude > 0 ? .25f : .18f) * dt);
            else flat = SteerAir(flat, input, dt, run ? boostSpeed : runSpeed);
            float fall = velocity.y;
            jumpBuffer = jump ? .12f : Mathf.Max(0, jumpBuffer - dt);
            if (jumpBuffer > 0 && air < .1f)
            {
                fall = jumpSpeed - Physics.gravity.y * dt * .5f;
                air = .1f;
                jumpBuffer = 0;
            }
            else if (ground) fall = -3;                                           // a little downward keeps him on slopes and kerbs

            jump = false;
            if (rocketImpulse.sqrMagnitude > 0)
            {
                flat += new Vector3(rocketImpulse.x, 0, rocketImpulse.z);
                fall = (ground ? Mathf.Max(0, fall) : fall) + rocketImpulse.y;
                rocketImpulse = Vector3.zero;
                rocketFlight = true;
                air = Mathf.Max(.1f, air);
            }
            fall += Physics.gravity.y * dt;
            if (wading && transform.position.y < waterY - 0.85f)
            {
                float targetVy = (waterY - 0.85f - transform.position.y) * 6f;
                fall = Mathf.Max(fall, targetVy);
            }
            velocity = new Vector3(flat.x, fall, flat.z);
            bool moving = go.sqrMagnitude > .01f;
            if (aimYaw.HasValue) TurnToAim(moving, aimYaw.Value, dt);
            else if (moving) Turn(go, dt);

            Vector3 before = transform.position;
            if ((body.Move(velocity * dt) & CollisionFlags.Above) != 0) velocity.y = Mathf.Min(velocity.y, 0);
            Vector3 moved = (transform.position - before) / dt;
            travel = new Vector3(moved.x, 0, moved.z);
            pace = travel.magnitude;                       // what he really covered: no running on the spot against a wall

            if (!body.isGrounded)
            {
                if (ground && fall < 0) velocity.y = 0;
                air += dt;
                if (!wading)
                {
                    if (!airTracked)
                    {
                        PeakAirY = Mathf.Max(before.y, transform.position.y);
                        airTracked = true;
                    }
                    else PeakAirY = Mathf.Max(PeakAirY, transform.position.y);
                }
            }
            else
            {
                rocketFlight = false;
                float drop = airTracked ? PeakAirY - transform.position.y : 0f;
                float impactSpeed = -fall;
                if (!wading && transform.position.y >= VoidY && !InRiver(transform.position)
                    && player && !SessionManager.IsReplica
                    && drop >= Player.SplatHeight && impactSpeed >= Player.SplatImpactSpeed)
                {
                    bool hitGround = Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, out var groundHit, 1.5f, Player.World, QueryTriggerInteraction.Ignore);
                    Vector3 groundPoint = hitGround ? groundHit.point : transform.position;
                    Vector3 groundNormal = hitGround && groundHit.normal.y > 0.5f ? groundHit.normal : Vector3.up;
                    player.Splat(groundPoint, groundNormal);
                    return;
                }
                PeakAirY = transform.position.y;
                airTracked = false;
                if (air > .14f) landing = Mathf.Clamp01(-fall / 6);
                air = 0;
                velocity.y = 0;
                Remember();
            }
            if (!body.isGrounded && FellOutOfWorld(transform.position) || InRiver(transform.position)) Place(Safe, Vector3.zero);
        }

        void Turn(Vector3 toward, float dt) =>
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(new Vector3(toward.x, 0, toward.z)), 1 - Mathf.Exp(-turnSpeed * dt));

        void TurnToAim(bool moving, float aim, float dt)
        {
            if (!moving)                                                          // standing: the body turns first, the feet once it has turned far
            {
                float off = Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.y, aim));
                if (off > 45) shuffling = true; else if (off < 4) shuffling = false;
                if (shuffling) Turn(Quaternion.Euler(0, aim, 0) * Vector3.forward, dt);
                return;
            }
            shuffling = false;
            Turn(Quaternion.Euler(0, aim, 0) * Vector3.forward, dt);
        }

        void Remember()
        {
            if (Time.time < nextSafe) return;
            nextSafe = Time.time + .5f;
            if (InWater(transform.position, out _)) return;
            if (Physics.Raycast(transform.position + Vector3.up, Vector3.down, out var hit, 1.5f, Player.World)
                && !hit.rigidbody && !hit.collider.GetComponent<Piece>() && !hit.collider.GetComponent<BreakableBuilding>()) Safe = transform.position;
        }

        /// <summary>Under the ground. There is a street, a pad or a riverbed below every place he can be, so nothing at all below him for
        /// a moment means that he went through one. Asked once per physics step while he is in the air or limp.</summary>
        public bool FellOutOfWorld(Vector3 at)
        {
            if (Physics.Raycast(at + Vector3.up, Vector3.down, 500f, Player.World, QueryTriggerInteraction.Ignore)) { nothingBelow = 0; return false; }
            if (Time.fixedTime != lostAt) { nothingBelow = Time.fixedTime - lostAt > .1f ? 0 : nothingBelow + Time.fixedDeltaTime; lostAt = Time.fixedTime; }
            if (at.y >= VoidY && nothingBelow < LostAfter) return false;
            Debug.Log($"PLAYER fell through the ground at {at:0.0}, back to {Safe:0.0}");
            nothingBelow = 0;
            return true;
        }
        const float LostAfter = .3f;                                              // s
        float nothingBelow, lostAt = -1;

        public bool InRiver(Vector3 at)
        {
            var rp = RiverPhysics.Instance;
            return rp != null && rp.SampleWaterY(at, out float wy) && at.y < wy - 1.2f;
        }

        internal bool InWater(Vector3 at, out float waterY)
        {
            var rp = RiverPhysics.Instance;
            if (rp != null && rp.SampleWaterY(at, out waterY) && at.y < waterY + 0.1f)
                return true;
            waterY = 0f;
            return false;
        }

        // Downtown ground sheets and City Hall meshes use the surface name on the collider.
        AudioClip[] StepBank(Collider floor)
        {
            if (floor.GetComponentInParent<RallyCar>()) return metal;
            if (floor.TryGetComponent<Renderer>(out var renderer) && renderer.sharedMaterial)
            {
                var bank = SurfaceBank(renderer.sharedMaterial.name);
                if (bank != null) return bank;
            }
            return SurfaceBank(floor.name) ?? concrete;
        }

        AudioClip[] SurfaceBank(string name)
        {
            bool Has(string part) => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Has("carpet") || Has("rubber")) return carpet;
            if (Has("pavement") || Has("sidewalk") || Has("asphalt") || Has("concrete") || Has("plazas")) return concrete;
            if (Has("grass") || Has("scrub") || Has("lawn")) return grass;
            if (Has("gravel") || Has("dirt") || Has("riverbed") || Has("terrain") ||
                Has("Ground base") || Has("Ground_base") || Has("Cleared lot")) return dirt;
            if (Has("marble") || Has("terrazzo") || Has("granite") || Has("limestone") ||
                name == "tile") return marble;
            if (Has("wood") || Has("plank") || Has("mahogany") || Has("walnut") || Has("laminate")) return wood;
            if (Has("metal") || Has("steel") || Has("railway") || Has("brass")) return metal;
            return null;
        }

        void Footstep(RaycastHit hit)
        {
            if (!GameAudio.Instance) return;
            var steps = StepBank(hit.collider);
            if (steps.Length == 0) steps = concrete;
            if (steps.Length == 0) return;

            int previous = Array.IndexOf(steps, lastStep);
            int index = previous >= 0 && steps.Length > 1
                ? (previous + UnityEngine.Random.Range(1, steps.Length)) % steps.Length
                : UnityEngine.Random.Range(0, steps.Length);
            lastStep = steps[index];
            float effort = Mathf.InverseLerp(walkSpeed, boostSpeed, pace);
            float pitch = Mathf.Lerp(.97f, 1.05f, effort) + UnityEngine.Random.Range(-.035f, .035f);
            GameAudio.Instance.Play(lastStep, hit.point, Mathf.Lerp(.07f, .16f, pace / boostSpeed), pitch, 4);
        }
    }
}
