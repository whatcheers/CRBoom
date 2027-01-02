using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The person you play as. Decides whether he is walking, driving or knocked down, and what the camera follows.
    /// E gets in and out of cars, Tab switches to the free-fly camera and back.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [RequireComponent(typeof(PlayerWalk), typeof(PlayerRagdoll), typeof(PlayerCamera))]
    public class Player : MonoBehaviour
    {
        public enum State { OnFoot, GettingIn, InCar, Down, Artillery, Splatted, InMachine }
        public SummitGun Gun { get; private set; }
        public HeavyMachine Machine { get; private set; }
        internal PlayerRagdoll Ragdoll => ragdoll;

        public static Player Instance => PlayerRegistry.LocalPlayer;
        public ulong PlayerId { get; internal set; }
        public bool IsLocal => PlayerRegistry.LocalPlayer == this;
        public Weapons Loadout { get; private set; }
        public PlayerCommand Command { get; private set; }
        uint sequence;
        internal bool Replica;
        /// <summary>The computer is playing this one.</summary>
        internal BotBrain Brain => brain ? brain : brain = GetComponent<BotBrain>();
        BotBrain brain;
        internal static Player Template;
        readonly PlayerCommandBuffer pending = new();
        bool consumingCommands;
        internal readonly System.Collections.Generic.List<Explosive> Charges = new();

        public const int Layer = 2;                                               // Ignore Raycast: charges and camera rays pass through him
        public const int World = ~(1 << Layer);                                   // everything but him
        const float CarReach = 2.5f, CarStopped = 3f;                             // m from the bodywork, m/s
        const float ParkedDoorReach = 2.2f;
        const float ThrownOutAbove = 5.5f;                                        // m/s: getting out faster than this knocks him down
        const float BlastReach = 1.6f;                                            // a blast throws people farther away than it breaks walls
        public const float SplatHeight = 18f;                                     // m (~6 stories): above a single flat-ground rocket jump
        public const float SplatImpactSpeed = 16.5f;                              // m/s downward impact speed on foot
        public const float SplatRagdollImpactSpeed = 15.5f;                       // m/s downward impact speed while ragdolling
        public const float SplatDuration = 5f;                                    // seconds frozen flat as penalty

        public FlyCamera fly;
        public CarChaseCamera chase;
        [Tooltip("Off: a script sets PlayerWalk's input instead of the keyboard.")]
        public bool keyboard = true;

        public State Now { get; private set; }
        public bool Flying { get; private set; }
        Vector3 remoteFlight;
        public Vector3 FlightPosition => IsLocal ? fly.transform.position : remoteFlight;

        internal void SetFlight(bool active, Vector3 at)
        {
            if (IsLocal) return;
            if (active) remoteFlight = at;
            else if (Flying && !Replica) DropAtFly();
            Flying = active;
        }
        public RallyCar Car { get; private set; }
        /// <summary>In the car, but somebody else has the wheel.</summary>
        public bool IsPassenger => passenger && Now == State.InCar;
        /// <summary>He cannot get out by himself. Being thrown out, dying and LeavePassenger still work.</summary>
        public bool PassengerLocked { get => IsPassenger && passengerLocked; set => passengerLocked = value && IsPassenger; }
        bool passenger, passengerLocked;
        Vector3 seatAt;                                                           // where the car last was, should it vanish under him
        public RallyCar NearCar => near;
        public string NearParkedCarName { get; private set; }
        public bool NearParkedCarDrivable { get; private set; }
        public int NearParkedCarIndex { get; private set; } = -1;
        public RallyCar[] AllCars => cars;
        /// <summary>One that was not in the city when it loaded.</summary>
        internal void AddCar(RallyCar car)
        {
            if (!car) return;
            if (cars == null) { cars = new[] { car }; return; }
            for (int i = 0; i < cars.Length; i++) if (cars[i] == car) return;
            System.Array.Resize(ref cars, cars.Length + 1);
            cars[^1] = car;
        }
        /// <summary>Removes a demoted or destroyed promoted car from the player's list.</summary>
        internal void RemoveCar(RallyCar car)
        {
            if (!car || cars == null) return;
            int idx = System.Array.IndexOf(cars, car);
            if (idx < 0) return;
            var next = new RallyCar[cars.Length - 1];
            if (idx > 0) System.Array.Copy(cars, 0, next, 0, idx);
            if (idx < cars.Length - 1) System.Array.Copy(cars, idx + 1, next, idx, cars.Length - idx - 1);
            cars = next;
            if (near == car) near = null;
        }
        /// <summary>Killed, and waiting to come back.</summary>
        internal bool Dead => Match.Dead(PlayerId);
        float? outTime;
        internal float OutSeconds => Time.time - (outTime ?? Time.time);
        public bool Aiming => Now == State.OnFoot && !Flying;
        public bool Climbing => Aiming && walk.Climbing;
        public bool CanTumble => walk.CanTumble;
        public bool Tumbling => Now == State.Down && ragdoll.Airborne;
        public bool Latched => Now == State.Down && ragdoll && ragdoll.Latched;
        public bool CanLatch => Now == State.Down && !Flying && ragdoll && ragdoll.CanLatch;
        public bool RidingDebris => Latched && ragdoll.RidingDebris;
        public bool CanClimbFromLatch => Latched && ragdoll.CanClimbFromLatch;
        bool voluntaryTumble;
        public bool ShowKnockdown => Now == State.Down && !voluntaryTumble && !Tumbling && !Latched;
        public bool Splatted => Now == State.Splatted;
        public float SplatElapsed => Now == State.Splatted ? splatElapsed : 0f;
        public float SplatRemaining => Now == State.Splatted ? Mathf.Max(0f, SplatDuration - splatElapsed) : 0f;
        public Vector3 SplatNormal { get; private set; } = Vector3.up;
        public bool FallScreaming => fallScreamActive;
        public Vector3 Position => Now == State.InCar && Car ? Car.transform.position : Now == State.InMachine && Machine ? Machine.transform.position : Now == State.Down ? ragdoll.Pelvis.position : transform.position;
        public Vector3 DowntownStart { get; private set; }

        PlayerWalk walk;
        PlayerRagdoll ragdoll;
        PlayerCamera shoulder;
        RallyCar[] cars;
        RallyCar near;                                                            // the car E would get into
        Renderer[] looks;
        bool firstPersonHidden;
        static readonly bool PlayImpactVoices = false;
        AudioSource knockedOver;
        AudioSource fallScream;
        float splatElapsed, fallScreamRemaining;
        bool fallScreamActive;

        void Awake()
        {
            PlayerRegistry.Register(this);
            // Clone the clean rig before Awake adds runtime joints, audio and weapons.
            if (IsLocal && !Template && FindAnyObjectByType<NetworkBootstrap>())
            {
                var root = new GameObject("Inactive network rig");
                root.SetActive(false);
                Template = Instantiate(this, root.transform);
                Template.gameObject.SetActive(false);
            }
            walk = GetComponent<PlayerWalk>();
            ragdoll = GetComponent<PlayerRagdoll>();
            shoulder = GetComponent<PlayerCamera>();
            DowntownStart = transform.position;
            looks = GetComponentsInChildren<Renderer>();
            knockedOver = GameAudio.Source(gameObject);
            knockedOver.spatialBlend = 0;                                         // equally loud however far she is thrown
            knockedOver.clip = GameAudio.Clip("knocked-over");
            knockedOver.volume = .8f;
            fallScream = GameAudio.Source(gameObject);
            fallScream.clip = Resources.Load<AudioClip>("DeanScream");
            fallScream.volume = .9f;
            fallScream.minDistance = 18f;
            fallScream.spatialBlend = IsLocal ? 0f : 1f;
            foreach (var t in GetComponentsInChildren<Transform>()) t.gameObject.layer = Layer;
        }

        void Start()
        {
            if (fallScream) fallScream.spatialBlend = IsLocal ? 0f : 1f;
            Loadout = GetComponent<Weapons>();
            if (!Loadout) Loadout = gameObject.AddComponent<Weapons>();
            if (IsLocal) Gun = SummitGun.Install(this);
            cars = FindObjectsByType<RallyCar>();
            if (IsLocal && cars.Length > 0) StartCoroutine(AudiE2.FreePlay(this));
            if (IsLocal)
            {
                // Scene cars default to occupied for standalone driving scenes.
                foreach (var car in cars)
                {
                    bool driven = false;
                    foreach (var player in PlayerRegistry.ConnectedPlayers)
                        if (player && player.Car == car) { driven = true; break; }
                    if (!driven) car.occupied = car.playerControl = false;
                }
            }
            Apply();
        }

        void OnDestroy()
        {
            foreach (var charge in Charges) if (charge) Destroy(charge.gameObject);
            Charges.Clear();
            if (Car) LeaveWheel();
            bool local = IsLocal;
            PlayerRegistry.Remove(this);
            if (!local) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Update()
        {
            TickSplat(Time.deltaTime);
            if (Replica) return;
            if (IsPassenger) KeepSeat();
            if (IsLocal && Flying && !SessionManager.AllowFlight) ToggleFly();
            if (Now != State.GettingIn)
            {
                near = Now == State.OnFoot ? NearestCar() : null;
                if (Now == State.OnFoot && !near && ParkedCarManager.Instance &&
                    ParkedCarManager.Instance.TryFindNearestIntactParkedCar(transform.position, ParkedDoorReach, out int pIdx, out string pName, out bool pDrivable, out _))
                {
                    NearParkedCarIndex = pIdx;
                    NearParkedCarName = pName;
                    NearParkedCarDrivable = pDrivable;
                }
                else
                {
                    NearParkedCarIndex = -1;
                    NearParkedCarName = null;
                    NearParkedCarDrivable = false;
                }
            }
            if (IsLocal)
            {
                bool blocked = GameMenu.Open || GameHUD.BlocksGameplay;
                bool locked = keyboard && (MatchOverview.Active ? !GameMenu.Open : !blocked && !Flying);
                Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !locked;
                if (blocked) { pending.Clear(); Simulate(default); return; }
                if (keyboard) { Simulate(NetworkPlayer.Filter(LocalPlayerInput.Read(++sequence))); return; }
            }
            if (consumingCommands) Simulate(pending.Take(Time.unscaledTime));
            else Command = default; // keyboard disabled for a script driving PlayerWalk directly
        }

        public void ApplyCommand(PlayerCommand command)
        {
            if (IsLocal && keyboard) return;
            consumingCommands = true;
            pending.Push(command, Time.unscaledTime);
        }

        void Simulate(PlayerCommand command)
        {
            if (Dead) command = new PlayerCommand { Sequence = command.Sequence, LookDelta = command.LookDelta };
            Command = command;
            if (IsLocal && Now != State.Artillery && Now != State.InMachine && Now != State.Splatted && command.ToggleFly) ToggleFly();
            if (!Flying && Now != State.Splatted && command.Use && !NetworkPlayer.Client) UseCar();
            walk.SetInput(command, Aiming);
        }

        void LateUpdate()
        {
            if (Replica || !PlayableArea.Active) return;

            if ((Now == State.OnFoot || Now == State.Down || Now == State.GettingIn || Now == State.Splatted) && !PlayableArea.Contains(Position))
            {
                if (Now == State.Down || ragdoll.Rising) ragdoll.ResetStanding();
                if (Now == State.Splatted) { walk.ResetSplatPose(); StopFallScream(); }
                walk.Stop();
                Now = State.OnFoot;
                walk.Place(PlayableArea.Clamp(walk.Safe, PlayerWalk.Radius + .2f), Vector3.zero);
            }

            if (!IsLocal) return;
            // Backstop the perimeter walls if a vehicle leaves the rectangle between physics steps.
            foreach (var car in cars)
            {
                if (!car || car.Replica) continue;                                // the host moves that one
                var body = car.GetComponent<Rigidbody>();
                Vector3 from = body.position;
                if (PlayableArea.Contains(from)) continue;
                Vector3 to = PlayableArea.Clamp(from, 2.6f);
                Vector3 speed = body.linearVelocity;
                if ((from.x - to.x) * speed.x > 0f) speed.x = 0f;
                if ((from.z - to.z) * speed.z > 0f) speed.z = 0f;
                body.position = to;
                body.linearVelocity = speed;
            }
        }

        public void ToggleFly()
        {
            if (!IsLocal || !Flying && !SessionManager.AllowFlight) return;
            if (Now == State.Splatted || !Flying && PassengerLocked) return;
            Flying = !Flying;
            if (!Flying) DropAtFly();
            Apply();
        }

        void DropAtFly()
        {
            if (IsLocal && !fly || PassengerLocked) return;                       // back in the seat
            Vector3 spot = FlightPosition;
            if (PlayableArea.Active) spot = PlayableArea.Clamp(spot, PlayerWalk.Radius + .2f);
            float yaw = IsLocal ? fly.transform.eulerAngles.y : shoulder.Yaw;

            // If flying just above a floor/roof, make sure feet don't clip into the surface
            if (Physics.Raycast(spot + Vector3.up * .5f, Vector3.down, out var nearHit, .75f, World, QueryTriggerInteraction.Ignore))
                spot.y = Mathf.Max(spot.y, nearHit.point.y + .05f);

            if (Now == State.InCar && Car)
            {
                LeaveWheel();
                Car = null;
                passenger = passengerLocked = false;
                Show(true);
            }
            if (Now == State.Down || ragdoll.Rising) ragdoll.ResetStanding();
            if (Now == State.Splatted) { walk.ResetSplatPose(); StopFallScream(); }
            if (Now == State.GettingIn) walk.Stop();

            Now = State.OnFoot;
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            walk.Place(spot, Vector3.zero);
            shoulder.Face(yaw);
        }

        /// <summary>Gets in the nearest car, or out of this one.</summary>
        public void UseCar()
        {
            if (Now == State.Artillery) { LeaveGun(); return; }
            if (Now == State.InMachine) { LeaveMachine(); return; }
            if (Now == State.InCar) { if (!PassengerLocked) GetOut(); return; }
            if (Now != State.OnFoot || ragdoll.Rising) return;
            if (NetworkWeapons.CanMount(this))
            {
                Gun = Player.Instance.Gun;
                Now = State.Artillery;
                walk.Stop();
                Show(false);
                shoulder.enabled = false;
                if (IsLocal) Gun.Mount();
                return;
            }
            if (HeavyMachine.InReach(this) is { } machine) { EnterMachine(machine); return; }
            near = NearestCar();
            if (!near && ParkedCarManager.Instance &&
                ParkedCarManager.Instance.TryFindNearestIntactParkedCar(transform.position, ParkedDoorReach, out int pIdx, out _, out bool pDrivable, out _) &&
                pDrivable)
            {
                near = ParkedCarManager.Instance.PromoteToDrivable(pIdx);
            }
            if (!near) return;
            float side = near.transform.InverseTransformPoint(transform.position).x < 0 ? -1 : 1;
            if (near.Invites && side < 0) { BoardPassenger(near); return; }       // not on foot through the car to the other door
            Now = State.GettingIn;
            float stepX = near.vehicleBounds.x * 0.5f + 0.30f;
            walk.StepTo(near.transform, new Vector3(side * stepX, 0, 0), Sit);
        }

        internal void EnterMachine(HeavyMachine machine)
        {
            Machine = machine;
            Now = State.InMachine;
            walk.Stop();
            Show(false);
            shoulder.enabled = false;
            machine.TakeSeat(this);
        }

        void LeaveMachine()
        {
            var machine = Machine;
            machine.LeaveSeat();
            Vector3 at = machine.DoorStep();
            Now = State.OnFoot;
            Machine = null;
            Show(true);
            walk.Place(at, Vector3.zero, at);
            shoulder.Face(machine.transform.eulerAngles.y);
            Apply();
        }

        void LeaveGun()
        {
            if (IsLocal) Gun.Dismount();
            Now = State.OnFoot;
            Show(true);
            walk.Place(transform.position, Vector3.zero);
            shoulder.Face(Gun.transform.eulerAngles.y);
            Apply();
        }

        public void SetSeat(RallyCar car)
        {
            if (Car == car) return;
            if (Now == State.Down) ragdoll.ResetStanding();
            if (Now == State.Splatted) { walk.ResetSplatPose(); StopFallScream(); }
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
            if (Car && !passenger) Car.playerControl = false;
            passenger = passengerLocked = false;
            Car = car;
            Now = car ? State.InCar : State.OnFoot;
            Show(true);
            if (car) walk.Stop();
            else walk.Place(transform.position, Vector3.zero);
            Apply();
        }

        internal void SetArtillery(bool active)
        {
            if (active == (Now == State.Artillery)) return;
            if (!active) { LeaveGun(); return; }
            Gun = Player.Instance.Gun;
            if (!Gun) return;
            if (Now == State.Down) ragdoll.ResetStanding();
            if (Now == State.Splatted) { walk.ResetSplatPose(); StopFallScream(); }
            Now = State.Artillery;
            walk.Stop();
            Show(false);
            shoulder.enabled = false;
            if (IsLocal) Gun.Mount();
        }

        void Sit()
        {
            if (near && near.Story)                                               // it drives itself, and may no longer want him
            {
                Now = State.OnFoot;
                if (!near.Invites || !BoardPassenger(near)) walk.Place(transform.position, Vector3.zero);
                return;
            }
            Car = near;
            passenger = passengerLocked = false;
            Now = State.InCar;
            Show(true);
            Apply();
        }

        // The one who drives leaves the car empty. A passenger leaves it to its driver
        void LeaveWheel()
        {
            if (!passenger) Car.occupied = Car.playerControl = false;
        }

        /// <summary>Into the seat beside the driver, from wherever he is. False if he cannot just now.</summary>
        public bool BoardPassenger(RallyCar car, bool locked = true)
        {
            if (!car || Dead || Replica || SessionManager.Online || Now == State.Splatted) return false;
            if (!IsPassenger || Car != car)
            {
                if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
                if (Now == State.Down || ragdoll.Rising) ragdoll.ResetStanding();
                if (Now == State.InCar && Car && Car != car) LeaveWheel();
                walk.Stop();
                Flying = false;
                if (Car == car) car.playerControl = false;                        // he only moves over
                Car = car;
                near = null;
                Now = State.InCar;
                passenger = true;
                Show(true);
            }
            passengerLocked = locked;
            seatAt = car.transform.position;
            Apply();
            return true;
        }

        public void UnlockPassenger() => passengerLocked = false;

        /// <summary>Out of the passenger seat, locked or not.</summary>
        public void LeavePassenger()
        {
            if (!IsPassenger) return;
            if (Car) GetOut(); else Stranded();
        }

        /// <summary>The wheel is his again: a StoryDrive let go of the car he sits in.</summary>
        internal void Reseat() => Apply();

        void KeepSeat()
        {
            if (!Car || !Car.gameObject.activeInHierarchy) Stranded();
            else seatAt = Car.transform.position;
        }

        // The car is gone from under him
        void Stranded()
        {
            Car = null;
            passenger = passengerLocked = false;
            Now = State.OnFoot;
            Show(true);
            Apply();
            Vector3 at = ragdoll.StandingRoom(seatAt);
            walk.Place(at, Vector3.zero, at);
            shoulder.Face(shoulder.Yaw);
        }

        void GetOut()
        {
            Vector3 speed = Car.GetComponent<Rigidbody>().linearVelocity;
            bool tumble = speed.magnitude > ThrownOutAbove;
            if (tumble) Physics.SyncTransforms();
            var yaw = Quaternion.Euler(0, Car.transform.eulerAngles.y, 0);
            Vector3 vb = Car.vehicleBounds;
            float sideX = vb.x * 0.5f + (tumble ? 1.05f : .55f);
            float endZ = vb.z * 0.5f + (tumble ? 1.05f : .65f);
            Vector3[] doors = { new Vector3(-sideX, 0, 0), new Vector3(sideX, 0, 0), new Vector3(0, 0, -endZ), new Vector3(0, 0, endZ) };
            if (passenger) (doors[0], doors[1]) = (doors[1], doors[0]);
            if (tumble && Vector3.Dot(speed, yaw * Vector3.forward) < 0) (doors[2], doors[3]) = (doors[3], doors[2]);
            Vector3? exit = null;
            Vector3? airborne = null;
            foreach (var door in doors)
            {
                Vector3 middle = Car.transform.position + Vector3.up * .7f, side = middle + yaw * door;
                if (!PlayableArea.Contains(side) || WallBetween(middle, side)) continue;
                if (!tumble)
                {
                    if (!Ground(side, 4, out Vector3 ground) || !Clear(ground)) continue;
                    exit = ground;
                    break;
                }
                // Never drop onto another vehicle or into the path of the one we just left.
                if (Vector3.Dot(speed.normalized, (side - middle).normalized) > .5f) continue;
                if (!Physics.Raycast(side, Vector3.down, out var floor, 4, World, QueryTriggerInteraction.Ignore))
                {
                    Vector3 feet = side - Vector3.up * .7f;
                    if (!airborne.HasValue && TumbleRoom(feet)) airborne = feet;
                    continue;
                }
                if (floor.normal.y < .7f || floor.rigidbody || floor.collider.GetComponentInParent<ParkedCarManager>() ||
                    !TumbleRoom(floor.point)) continue;
                exit = floor.point;
                break;
            }
            Vector3 spot;
            if (exit.HasValue || airborne.HasValue) spot = exit ?? airborne.Value;
            else if (tumble)
            {
                // Boxed in. Allow forced dismounts, but don't ragdoll on the moving roof.
                spot = ragdoll.StandingRoom(Car.transform.position);
                speed = Vector3.zero;
                tumble = false;
            }
            else spot = Car.transform.position + Vector3.up * (vb.y + .35f);
            if (tumble) speed.y = Mathf.Min(0, speed.y);
            LeaveWheel();
            Car = null;
            passenger = passengerLocked = false;
            Now = State.OnFoot;
            transform.rotation = yaw;
            walk.Place(spot, speed);
            shoulder.Face(yaw.eulerAngles.y);
            Show(true);
            Apply();
            if (tumble)
            {
                walk.PoseStanding();
                Physics.SyncTransforms();
                Knock(speed);
                ragdoll.LimitExitLift();
            }
        }

        // Include the arms and head, which can extend past the walking capsule.
        static bool TumbleRoom(Vector3 feet) => !Physics.CheckBox(feet + Vector3.up * 1.1f,
            new Vector3(.5f, .96f, .5f), Quaternion.identity, World, QueryTriggerInteraction.Ignore);

        bool WallBetween(Vector3 from, Vector3 to)
        {
            foreach (var hit in Physics.RaycastAll(from, to - from, Vector3.Distance(from, to), World, QueryTriggerInteraction.Ignore))
                if (!hit.collider.transform.IsChildOf(Car.transform)) return true;
            return false;
        }

        /// <summary>Goes limp, moving at this velocity.</summary>
        public void Knock(Vector3 velocity, bool sweptLegs = false, bool voluntary = false)
        {
            if (Now == State.Splatted) return;
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
            if (Now == State.InCar) return;
            // Once per fall, from the top. A tumble she chose is silent until something hits her.
            if (PlayImpactVoices && IsLocal && !voluntary && (Now != State.Down || voluntaryTumble)) knockedOver.Play();
            voluntaryTumble = voluntary;
            if (Now == State.Down) { ragdoll.Push(velocity); return; }
            if (ragdoll && walk && walk.AirTracked) ragdoll.InheritFall(walk.PeakAirY);
            Now = State.Down;
            walk.Stop();
            ragdoll.Fall(velocity, sweptLegs);
        }

        internal void PlayFallScream()
        {
            fallScreamActive = true;
            fallScreamRemaining = fallScream && fallScream.clip ? fallScream.clip.length : 1.54f;
            if (PlayImpactVoices && fallScream && fallScream.clip)
            {
                fallScream.spatialBlend = IsLocal ? 0f : 1f;
                fallScream.Stop();
                fallScream.Play();
            }
        }

        internal void StopFallScream()
        {
            fallScreamActive = false;
            fallScreamRemaining = 0f;
            if (fallScream && fallScream.isPlaying) fallScream.Stop();
        }

        /// <summary>Flattens the player cartoonishly onto the ground for SplatDuration seconds.</summary>
        public void Splat(Vector3 groundPoint, Vector3 groundNormal) => Splat(groundPoint, groundNormal, true);

        public void Splat(Vector3 groundPoint, Vector3 groundNormal, bool fromFall)
        {
            if (Now == State.InCar || Now == State.Artillery || Now == State.InMachine || Now == State.Splatted) return;
            if (Now == State.Down || (ragdoll && ragdoll.Rising)) ragdoll.ResetStanding();
            walk.Stop();
            Now = State.Splatted;
            splatElapsed = 0f;
            SplatNormal = groundNormal.sqrMagnitude > 0.01f ? groundNormal.normalized : Vector3.up;
            transform.position = groundPoint;
            walk.StartSplat(SplatNormal);
            PlaySplatEffects(groundPoint, SplatNormal);
            if (fromFall) Match.Fell(this);
        }

        /// <summary>Squished flat by a large falling chunk: plays the splat animation and costs half health.</summary>
        public void Crush(Vector3 groundPoint, Vector3 groundNormal)
        {
            if (Now == State.InCar || Now == State.Artillery || Now == State.InMachine || Now == State.Splatted || Dead) return;
            Splat(groundPoint, groundNormal, false);
            Match.Crushed(this);
        }

        /// <summary>Burnt down to a skeleton that stands where she stood, for SplatDuration seconds.</summary>
        public void Vaporise()
        {
            if (Now == State.Splatted || Dead) return;
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
            if (Now == State.InCar) GetOut();
            Vector3 at = Now == State.Down ? Position : transform.position;       // not where the body was when it fell
            if (Now == State.Down || ragdoll && ragdoll.Rising) ragdoll.ResetStanding();
            walk.Stop();
            Now = State.Splatted;
            splatElapsed = dropSpeed = 0;
            SplatNormal = Vector3.up;
            transform.SetPositionAndRotation(at, Quaternion.Euler(0, transform.eulerAngles.y, 0));
            Boned = true;
            if (!bones) bones = gameObject.AddComponent<PlayerBones>();
            walk.PoseStanding();
            bones.Burn(looks);
            PlayFallScream();
            if (IsLocal && CameraShake.Instance) CameraShake.Instance.Shake(.65f, at);
        }

        /// <summary>Nothing but bones is left of her for now.</summary>
        public bool Boned { get; private set; }
        PlayerBones bones;
        float dropSpeed;

        // The floor may have burnt away as well
        void DropBones(float dt)
        {
            const float Above = .5f, Far = 400;
            Vector3 at = transform.position;
            if (!Physics.Raycast(at + Vector3.up * Above, Vector3.down, out var floor, Far, World, QueryTriggerInteraction.Ignore)) return;
            dropSpeed += 9.81f * dt;
            at.y = Mathf.Max(floor.point.y, at.y - dropSpeed * dt);
            if (at.y <= floor.point.y) dropSpeed = 0;
            transform.position = at;
        }

        void Flesh()
        {
            Boned = false;
            bones.Mend();
            Show(Now != State.Artillery && Now != State.InMachine);
        }

        void PlaySplatEffects(Vector3 groundPoint, Vector3 groundNormal)
        {
            PlayFallScream();
            if (DustEmitter.Instance) DustEmitter.Instance.Splat(groundPoint, groundNormal);
            if (IsLocal && CameraShake.Instance) CameraShake.Instance.Shake(0.65f, groundPoint);
        }

        internal void TickSplat(float dt)
        {
            if (dt <= 0f) return;
            if (fallScreamActive)
            {
                fallScreamRemaining -= dt;
                if (fallScreamRemaining <= 0f)
                {
                    fallScreamRemaining = 0f;
                    fallScreamActive = false;
                }
            }
            if (Boned && Now != State.Splatted) Flesh();                          // moved on some other way: a car, a new round
            if (Now != State.Splatted) return;
            if (Boned) DropBones(dt);
            splatElapsed += dt;
            if (!Replica && !SessionManager.IsReplica && splatElapsed >= SplatDuration && !Dead) RecoverFromSplat();
        }

        internal void RecoverFromSplat(Vector3? explicitStandAt = null)
        {
            if (Now != State.Splatted) return;
            Vector3 standAt = explicitStandAt ?? (ragdoll ? ragdoll.StandingRoom(transform.position) : transform.position);
            StopFallScream();
            Now = State.OnFoot;
            splatElapsed = 0f;
            SplatNormal = Vector3.up;
            walk.Place(standAt, Vector3.zero);
            if (Boned) Flesh();
            else walk.BeginSplatPopBack();
        }

        internal void ApplyReplicaSplat(Vector3 at, Quaternion orientation)
        {
            Vector3 nrm = orientation * Vector3.up;
            Vector3 fwd = Vector3.ProjectOnPlane(orientation * Vector3.forward, Vector3.up);
            if (Now == State.Down || (ragdoll && ragdoll.Rising)) ragdoll.ResetStanding();
            walk.Stop();
            Now = State.Splatted;
            splatElapsed = 0f;
            SplatNormal = nrm.sqrMagnitude > 0.01f ? nrm.normalized : Vector3.up;
            transform.position = at;
            if (fwd.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(fwd.normalized);
            walk.StartSplat(SplatNormal);
            PlaySplatEffects(at, SplatNormal);
        }

        internal void EndReplicaSplat(Vector3 standAt)
        {
            StopFallScream();
            Now = State.OnFoot;
            splatElapsed = 0f;
            SplatNormal = Vector3.up;
            if (IsLocal) walk.Place(standAt, Vector3.zero);
            else transform.position = standAt;
            walk.BeginSplatPopBack();
        }

        /// <summary>PlayerRagdoll calls this once he lies still.</summary>
        public void StandUp(Vector3 at)
        {
            Now = State.OnFoot;
            walk.Place(at, Vector3.zero);
        }

        internal void ClimbFromLatch(Vector3 feet, Vector3 wallIn)
        {
            ragdoll.ResetStanding();
            Now = State.OnFoot;
            walk.StartClimb(feet, wallIn);
        }

        internal void StandFromLatch(Vector3 feet)
        {
            ragdoll.ResetStanding();
            Now = State.OnFoot;
            walk.Place(feet, Vector3.zero);
        }

        /// <summary>Thrown out of the car, through where the roof would be.</summary>
        internal void Eject(Vector3 velocity)
        {
            if (IsPassenger) KeepSeat();
            if (Now != State.InCar || !Car) return;
            Vector3 above = Car.transform.position + Vector3.up * 2.2f;
            LeaveWheel();
            SetSeat(null);
            walk.Place(above, Vector3.zero);
            Physics.SyncTransforms();                         // his limbs come along before they go limp
            Knock(velocity);
        }

        /// <summary>Out of health: falls where he is, thrown out if he was driving. Match brings him back.</summary>
        internal void Die()
        {
            if (IsPassenger) KeepSeat();
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
            if (Now == State.InCar)
            {
                Vector3 speed = Car.GetComponent<Rigidbody>().linearVelocity, above = Car.transform.position + Vector3.up * 1.8f;
                LeaveWheel();
                SetSeat(null);
                walk.Place(above, Vector3.zero);
                Physics.SyncTransforms();                         // his limbs come along before they go limp
                Knock(speed + Vector3.up * 5);
            }
            else if (Now != State.Down && Now != State.Splatted) Knock(walk.Velocity + Vector3.up * 2);
        }

        /// <summary>On his feet at a fresh spot, whatever he was doing.</summary>
        internal void Respawn(Vector3 at, float yaw)
        {
            if (IsPassenger) KeepSeat();
            if (Flying)
            {
                if (IsLocal) ToggleFly();
                else SetFlight(false, at);
            }
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();
            if (Now == State.InCar) { if (Car) LeaveWheel(); SetSeat(null); }
            if (Now == State.Down || ragdoll.Rising) ragdoll.ResetStanding();
            if (Now == State.Splatted) { walk.ResetSplatPose(); StopFallScream(); splatElapsed = 0; }
            if (Now == State.GettingIn) walk.Stop();
            Now = State.OnFoot;
            transform.rotation = Quaternion.Euler(0, yaw, 0);
            walk.Place(at, Vector3.zero, at);
            shoulder.Face(yaw);
            Apply();
        }

        /// <summary>Too weak to knock him over: only pushed along, on his feet.</summary>
        internal void Shove(Vector3 centre, float radius, float speed)
        {
            if (Now != State.OnFoot) Blast(centre, radius, speed);
            else walk.RocketJump(centre, radius, speed * .6f, false);
        }

        /// <summary>An explosion went off.</summary>
        public void Blast(Vector3 centre, float radius, float speed, Player by = null)
        {
            if (Now == State.InCar || Now == State.Splatted) return;
            Vector3 away = Position + Vector3.up * (Now == State.Down ? 0 : 1) - centre;
            float force = 1 - away.magnitude / (radius * BlastReach);
            if (force <= 0) return;
            bool ownFall = by == this && (Now != State.Down || voluntaryTumble);
            Knock((away.normalized + Vector3.up * .5f).normalized * (speed * Mathf.Lerp(.35f, 1, force)));
            if (ownFall && Now == State.Down)
            {
                if (IsLocal) GameAudio.RingEars();
                else NetworkWeapons.RingEars(PlayerId);
            }
        }

        static readonly RaycastHit[] struck = new RaycastHit[64];

        /// <summary>The first person along a path, limp or standing, with nothing solid in between. Not this one, who sent the shot.</summary>
        internal static bool Struck(Vector3 from, Vector3 way, float length, float radius, Player shooter, out float distance, out Player victim)
        {
            distance = float.MaxValue;
            victim = null;
            if (!SessionManager.AllowKnockback) return false;
            int count = Physics.SphereCastNonAlloc(from, radius, way, struck, length, 1 << Layer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = struck[i];
                if (hit.distance >= distance) continue;
                var person = hit.collider.GetComponentInParent<Player>();
                if (!person || person == shooter || person.Dead) continue;
                Vector3 at = from + way * hit.distance, body = hit.collider.ClosestPoint(at);
                if (Vector3.Dot(body - from, way) < 0) continue;                  // beside the start, but already passed
                if (Physics.Linecast(at, body, World, QueryTriggerInteraction.Ignore)) continue;
                distance = hit.distance;
                victim = person;
            }
            return distance < float.MaxValue;
        }

        RallyCar NearestCar()
        {
            RallyCar best = null;
            float least = CarReach;
            Vector3 waist = transform.position + Vector3.up * .8f;
            foreach (var c in cars)
            {
                if (!c || c.occupied && !c.Invites || (c.transform.position - waist).sqrMagnitude > 50) continue;
                float d = Vector3.Distance(c.GetComponent<BoxCollider>().ClosestPoint(waist), waist);
                if (d < least && !PlayerRegistry.Reserved(c) && c.GetComponent<Rigidbody>().linearVelocity.magnitude < CarStopped) { best = c; least = d; }
            }
            return best;
        }

        void Show(bool on) { foreach (var r in looks) r.enabled = on; }

        internal void SetFirstPerson(bool on)
        {
            if (!IsLocal || firstPersonHidden == on || looks == null) return;
            firstPersonHidden = on;
            var mode = on ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : UnityEngine.Rendering.ShadowCastingMode.On;
            foreach (var r in looks) if (r) r.shadowCastingMode = mode;
        }

        // Gives the camera and the controls to whoever should have them now
        void Apply()
        {
            bool driving = Now == State.InCar && !Flying;
            if (Car && !passenger)
            {
                Car.occupied = true;
                Car.playerControl = IsLocal && driving && keyboard;
                if (Flying) { Car.throttle = Car.steer = Car.handbrake = 0; Car.brake = 1; Car.reverse = false; }
            }
            if (!IsLocal) return;
            bool enteringCar = driving && (!chase.enabled || chase.car != Car);
            chase.car = Car;
            chase.passenger = IsPassenger;
            if (enteringCar && Car)
            {
                bool wantsFp = shoulder && shoulder.WantsFirstPerson;
                if (IsPassenger)
                    chase.SetPassengerFirstPerson(wantsFp ? true : (bool?)null);
                else if (wantsFp)
                    Car.SetCameraView(RbrControlsConfig.CameraView.Cockpit);
                else if (Car.CameraViewIndex == (int)RbrControlsConfig.CameraView.Cockpit)
                    Car.SetCameraView(RbrControlsConfig.CameraView.Chase);
            }
            chase.enabled = driving;
            shoulder.enabled = !driving && !Flying;
            if (Flying && !fly.enabled) fly.SendMessage("Start");                 // re-read yaw and pitch from where the other camera left it
            fly.enabled = Flying;
        }

        /// <summary>The ground under a point, flat enough to stand on.</summary>
        public static bool Ground(Vector3 at, float depth, out Vector3 ground)
        {
            bool found = Physics.Raycast(at, Vector3.down, out var hit, depth, World, QueryTriggerInteraction.Ignore);
            ground = hit.point;
            return found && hit.normal.y > .7f;
        }

        /// <summary>Whether he can stand here without touching anything.</summary>
        public static bool Clear(Vector3 feet) => !Physics.CheckCapsule(feet + Vector3.up * (PlayerWalk.Radius + .15f),
            feet + Vector3.up * (PlayerWalk.Height - PlayerWalk.Radius), PlayerWalk.Radius, World, QueryTriggerInteraction.Ignore);

        /// <summary>Teleports the player (or active car / fly camera) to a Cedar Rapids world XZ coordinate.</summary>
        public void TeleportTo(Vector3 targetXZ, float yaw = 0f) => TryTeleportTo(targetXZ, yaw);

        public bool TryTeleportTo(Vector3 targetXZ, float yaw = 0f, bool nearLandmark = false)
        {
            if (!SessionManager.AllowTravel) return false;
            if (!Flying && Now == State.Splatted) return false;
            if (IsLocal && NetworkPlayer.Client) return MultiplayerHUD.Request(targetXZ, yaw);
            var heading = Quaternion.Euler(0f, yaw, 0f);
            var area = PlayableArea.Active;
            Vector3 ground;
            if (area)
            {
                RallyCar driving = !Flying && Now == State.InCar ? Car : null;
                if (!area.TryLanding(targetXZ, heading, driving, out ground) &&
                    (!nearLandmark || !area.TryLandingNear(targetXZ, heading, driving, out ground))) return false;
            }
            else
            {
                Vector3 probe = new Vector3(targetXZ.x, 220f, targetXZ.z);
                ground = new Vector3(targetXZ.x, 5f, targetXZ.z);
                if (Physics.Raycast(probe, Vector3.down, out var hit, 320f, World, QueryTriggerInteraction.Ignore))
                    ground = hit.point;
            }
            if (Now == State.Artillery) LeaveGun(); if (Now == State.InMachine) LeaveMachine();

            if (Flying && !IsLocal)
            {
                remoteFlight = ground + Vector3.up * 32f;
                return true;
            }
            if (Flying && fly)
            {
                fly.transform.SetPositionAndRotation(ground + Vector3.up * 32f, Quaternion.Euler(22f, yaw, 0f));
                fly.SendMessage("Start");
                return true;
            }
            if (IsPassenger) return false;                                        // it is not his car to move
            if (Now == State.InCar && Car)
            {
                var rb = Car.GetComponent<Rigidbody>();
                if (rb) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                Car.transform.SetPositionAndRotation(ground + Vector3.up * (RallyCarSpawner.RideHeight + 0.45f), heading);
                return true;
            }
            if (Now == State.Down || ragdoll.Rising) ragdoll.ResetStanding();
            if (Now == State.GettingIn) walk.Stop();
            Now = State.OnFoot;
            transform.rotation = heading;
            walk.Place(ground + Vector3.up * 0.15f, Vector3.zero, ground + Vector3.up * 0.15f);
            shoulder.Face(yaw);
            return true;
        }
    }
}
