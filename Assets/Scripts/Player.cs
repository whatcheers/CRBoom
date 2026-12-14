using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The person you play as. Decides whether he is walking, driving or knocked down, and what the camera follows.
    /// E gets in and out of cars, Tab switches to the free-fly camera and back.
    /// </summary>
    [RequireComponent(typeof(PlayerWalk), typeof(PlayerRagdoll), typeof(PlayerCamera))]
    public class Player : MonoBehaviour
    {
        public enum State { OnFoot, GettingIn, InCar, Down }

        public static Player Instance { get; private set; }

        public const int Layer = 2;                                               // Ignore Raycast: charges and camera rays pass through him
        public const int World = ~(1 << Layer);                                   // everything but him
        const float CarReach = 2.5f, CarStopped = 3f;                             // m from the bodywork, m/s
        const float ThrownOutAbove = 5.5f;                                        // m/s: getting out faster than this knocks him down
        const float BlastReach = 1.6f;                                            // a blast throws people farther away than it breaks walls

        // Where he gets out, from the middle of the car: driver's door, passenger door, behind, in front
        static readonly Vector3[] Doors = { new Vector3(-1.4f, 0, 0), new Vector3(1.4f, 0, 0), new Vector3(0, 0, -2.8f), new Vector3(0, 0, 2.8f) };

        public FlyCamera fly;
        public CarChaseCamera chase;
        [Tooltip("Off: a script sets PlayerWalk's input instead of the keyboard.")]
        public bool keyboard = true;

        public State Now { get; private set; }
        public bool Flying { get; private set; }
        public RallyCar Car { get; private set; }
        public bool Aiming => Now == State.OnFoot && !Flying;
        public Vector3 Position => Now == State.InCar && Car ? Car.transform.position : Now == State.Down ? ragdoll.Pelvis.position : transform.position;

        PlayerWalk walk;
        PlayerRagdoll ragdoll;
        PlayerCamera shoulder;
        RallyCar[] cars;
        RallyCar near;                                                            // the car E would get into
        Renderer[] looks;

        void Awake()
        {
            Instance = this;
            walk = GetComponent<PlayerWalk>();
            ragdoll = GetComponent<PlayerRagdoll>();
            shoulder = GetComponent<PlayerCamera>();
            looks = GetComponentsInChildren<Renderer>();
            foreach (var t in GetComponentsInChildren<Transform>()) t.gameObject.layer = Layer;
        }

        void Start()
        {
            cars = FindObjectsByType<RallyCar>();
            foreach (var c in cars) c.occupied = c.playerControl = false;
            Apply();
        }

        void OnDestroy()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void Update()
        {
            bool locked = keyboard && !GameMenu.Open && !Flying && Now != State.InCar;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
            if (GameMenu.Open) return;

            if (Now != State.GettingIn) near = Now == State.OnFoot ? NearestCar() : null;
            if (!keyboard) return;
            if (Input.GetKeyDown(KeyCode.Tab)) ToggleFly();
            if (!Flying && Input.GetKeyDown(KeyCode.E)) UseCar();
            walk.ReadKeyboard(Aiming);
        }

        public void ToggleFly()
        {
            Flying = !Flying;
            Apply();
        }

        /// <summary>Gets in the nearest car, or out of this one.</summary>
        public void UseCar()
        {
            if (Now == State.InCar) { GetOut(); return; }
            if (Now != State.OnFoot || ragdoll.Rising) return;
            near = NearestCar();
            if (!near) return;
            Now = State.GettingIn;
            float side = near.transform.InverseTransformPoint(transform.position).x < 0 ? -1 : 1;
            walk.StepTo(near.transform, new Vector3(side * 1.15f, 0, 0), Sit);
        }

        void Sit()
        {
            Car = near;
            Now = State.InCar;
            Show(false);
            Apply();
        }

        void GetOut()
        {
            Vector3 speed = Car.GetComponent<Rigidbody>().linearVelocity;
            var yaw = Quaternion.Euler(0, Car.transform.eulerAngles.y, 0);
            Vector3 spot = Car.transform.position + Vector3.up * 1.8f;            // the roof, if nothing else is clear
            foreach (var door in Doors)
            {
                Vector3 middle = Car.transform.position + Vector3.up * .9f, side = middle + yaw * door;
                if (WallBetween(middle, side) || !Ground(side, 4, out Vector3 ground) || !Clear(ground)) continue;
                spot = ground;
                break;
            }
            Car.occupied = Car.playerControl = false;
            Car = null;
            Now = State.OnFoot;
            transform.rotation = yaw;
            walk.Place(spot, speed);
            shoulder.Face(yaw.eulerAngles.y);
            Show(true);
            Apply();
            if (speed.magnitude > ThrownOutAbove) Knock(speed + Vector3.up * 1.5f);
        }

        bool WallBetween(Vector3 from, Vector3 to)
        {
            foreach (var hit in Physics.RaycastAll(from, to - from, Vector3.Distance(from, to), World, QueryTriggerInteraction.Ignore))
                if (!hit.collider.transform.IsChildOf(Car.transform)) return true;
            return false;
        }

        /// <summary>Goes limp, moving at this velocity.</summary>
        public void Knock(Vector3 velocity, bool sweptLegs = false)
        {
            if (Now == State.InCar) return;
            if (Now == State.Down) { ragdoll.Push(velocity); return; }
            Now = State.Down;
            walk.Stop();
            ragdoll.Fall(velocity, sweptLegs);
        }

        /// <summary>PlayerRagdoll calls this once he lies still.</summary>
        public void StandUp(Vector3 at)
        {
            Now = State.OnFoot;
            walk.Place(at, Vector3.zero);
        }

        /// <summary>An explosion went off.</summary>
        public void Blast(Vector3 centre, float radius, float speed)
        {
            if (Now == State.InCar) return;
            Vector3 away = Position + Vector3.up * (Now == State.Down ? 0 : 1) - centre;
            float force = 1 - away.magnitude / (radius * BlastReach);
            if (force <= 0) return;
            Knock((away.normalized + Vector3.up * .5f).normalized * (speed * Mathf.Lerp(.35f, 1, force)));
        }

        RallyCar NearestCar()
        {
            RallyCar best = null;
            float least = CarReach;
            Vector3 waist = transform.position + Vector3.up * .8f;
            foreach (var c in cars)
            {
                if (!c || (c.transform.position - waist).sqrMagnitude > 50) continue;
                float d = Vector3.Distance(c.GetComponent<BoxCollider>().ClosestPoint(waist), waist);
                if (d < least && c.GetComponent<Rigidbody>().linearVelocity.magnitude < CarStopped) { best = c; least = d; }
            }
            return best;
        }

        void Show(bool on) { foreach (var r in looks) r.enabled = on; }

        // Gives the camera and the controls to whoever should have them now
        void Apply()
        {
            bool driving = Now == State.InCar && !Flying;
            if (Car)
            {
                Car.occupied = true;
                Car.playerControl = driving && keyboard;
                if (Flying) { Car.throttle = Car.steer = Car.handbrake = 0; Car.brake = 1; Car.reverse = false; }
            }
            chase.car = Car;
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

        void OnGUI()
        {
            if (GameMenu.Open || !Aiming) return;
            float scale = GameMenu.ScaleGUI(), x = Screen.width / scale / 2, y = Screen.height / scale / 2;
            GUI.DrawTexture(new Rect(x - 2, y - 2, 4, 4), Texture2D.whiteTexture);
            if (near) GUI.Box(new Rect(x - 70, y + 90, 140, 26), "E: get in");
        }
    }
}
