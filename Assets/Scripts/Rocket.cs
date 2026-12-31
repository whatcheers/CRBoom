using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The nose follows a ballistic arc from the muzzle.</summary>
    public class Rocket : MonoBehaviour
    {
        public const float Range = 1500f, Lifetime = 4f, Speed = Range / Lifetime;
        public static Vector3 Drop(float seconds) => Physics.gravity * (.5f * seconds * seconds);
        public static Vector3 Displacement(Vector3 direction, float seconds) => direction * (Speed * seconds) + Drop(seconds);

        public float radius = 7f, damage = 480f, pushSpeed = 13f;
        public float hurt = 65f;                                                  // health lost right beside the blast

        public const float Nose = .58f;                                           // m from the model's middle to its tip
        const float Tail = .47f, Thickness = .06f, SpinPerSecond = 500f;
        const float BodyReach = .8f;                                              // m: passing this close to a person counts as a hit, so people can be hit in mid-air
        public const float StandOff = .2f;                                               // goes off this far in front of the surface

        /// <summary>It goes off after this many metres at the latest. Trim on a building that is being split can stop being solid while the rocket is on its way.</summary>
        public float Fuse { get; set; } = Range;

        public PlayerWalk Owner { get; set; }
        /// <summary>Never hit by his own rocket, even while he flies and his body stands somewhere else.</summary>
        public Player Shooter { get; set; }
        float age;
        Vector3 origin, direction;
        Quaternion launch;
        Vector3? firedFrom;
        Vector3 Stands => Shooter && !Shooter.Flying ? Shooter.Position : transform.position;   // from the flying camera: where the rocket leaves

        // Clients disable Rocket immediately after instantiation and move the model by packet.
        void Awake()
        {
            var flight = new GameObject("Rocket flight").AddComponent<RocketFlightAudio>();
            flight.Track(transform);
        }

        void Start() => firedFrom = Stands;

        void Update()
        {
            if (Advance(Time.deltaTime, out var blast)) Explode(blast);
            else if (age >= Lifetime) Destroy(gameObject);
        }

        bool Advance(float dt, out Vector3 blast)
        {
            blast = default;
            if (dt <= 0) return false;
            if (age == 0)
            {
                launch = transform.rotation;
                direction = transform.forward;
                origin = transform.position + direction * Nose;
            }

            float burnt = Mathf.Clamp(Fuse / Speed, 0, Lifetime), end = Mathf.Min(age + dt, burnt);
            Vector3 nose = origin + Displacement(direction, age);
            // Bound chord error to about 3 mm under normal gravity, even on a hitch.
            while (age < end)
            {
                float next = Mathf.Min(end, age + .05f);
                Vector3 to = origin + Displacement(direction, next);
                Vector3 segment = to - nose;
                float length = segment.magnitude;
                if (length <= 0) { age = next; continue; }
                Vector3 way = segment / length;
                // Keep the leading edge of the swept sphere at the nose.
                Vector3 start = nose - way * Thickness;
                bool solid = Physics.SphereCast(start, Thickness, way, out var hit, length, CamBotArmour.Shootable, QueryTriggerInteraction.Ignore);
                float travel = solid ? hit.distance : length;
                bool direct = Player.Struck(start, way, travel, BodyReach, Shooter, out float person, out var victim);
                if (direct) travel = person;
                age = direct || solid ? Mathf.Lerp(age, next, travel / length) : next;
                nose = origin + Displacement(direction, age);
                Vector3 tangent = (direction * Speed + Physics.gravity * age).normalized;
                Vector3 tail = transform.position - transform.forward * Tail;
                Quaternion rotation = Quaternion.FromToRotation(direction, tangent) * launch * Quaternion.AngleAxis(SpinPerSecond * age, Vector3.forward);
                transform.SetPositionAndRotation(nose - tangent * Nose, rotation);
                if (DustEmitter.Instance) DustEmitter.Instance.Trail(tail, nose - tangent * (Nose + Tail));
                if (direct)
                {
                    PracticeBot.RocketHit(victim, Shooter);
                    Match.Direct(victim, Shooter);
                    blast = start + way * person;
                    return true;
                }
                if (solid)
                {
                    blast = hit.point + hit.normal * StandOff;
                    return true;
                }
            }
            // With room for rounding: exactly at its fuse a rocket could count as not there yet, and hang in the air for good
            if (Fuse >= Range || age < burnt - 1e-4f) return false;
            blast = nose - transform.forward * StandOff;
            return true;
        }

        public void Explode(Vector3 at)
        {
            var blast = new GameObject("Rocket blast").AddComponent<Explosive>();
            blast.transform.position = at;
            blast.radius = radius;
            blast.damage = damage;
            blast.pushSpeed = pushSpeed;
            blast.hurt = hurt;
            blast.By = Shooter;
            blast.Way = transform.forward;
            blast.From = firedFrom ?? Stands;                                     // it can go off before Start, right at the tube
            blast.Detonate(Owner);
            Destroy(gameObject);
        }
    }

    // Independent lifetime lets the motor fade at its last position after impact or network removal.
    sealed class RocketFlightAudio : MonoBehaviour
    {
        const float c = 343f;
        Transform target;
        readonly System.Collections.Generic.List<(float time, Vector3 at, Vector3 forward)> trail = new(512);
        float elapsed;

        internal void Track(Transform rocket)
        {
            target = rocket;
            trail.Add((0, rocket.position, rocket.forward));
        }

        // A supersonic pass can have two simultaneous emission points. Follow the
        // newer one, including sound still travelling when the model disappears.
        bool Audible(Vector3 ear, out Vector3 direction, out bool finished)
        {
            direction = default;
            finished = false;
            var next = trail[trail.Count - 1];
            float later = Vector3.Distance(next.at, ear) - (elapsed - next.time) * c;
            // Ahead of an impact the last wave can arrive first. In that case
            // the audible emission travels backwards along the recorded path.
            bool arrived = later <= 0;
            for (int i = trail.Count - 2; i >= 0; --i)
            {
                var sample = trail[i];
                float radius = (elapsed - sample.time) * c;
                if (((sample.at - ear).sqrMagnitude <= radius * radius) != arrived)
                {
                    float early = Mathf.Abs(radius - Vector3.Distance(sample.at, ear));
                    later = Mathf.Abs(Vector3.Distance(next.at, ear) - (elapsed - next.time) * c);
                    float t = early / Mathf.Max(.0001f, early + later);
                    transform.position = Vector3.Lerp(sample.at, next.at, t);
                    direction = sample.forward;
                    return true;
                }
                next = sample;
            }
            finished = arrived && !target;
            return false;
        }
        AudioSource motor;
        AudioLowPassFilter muffle;
        AudioListener listener;
        Vector3 previousEar, earVelocity;
        bool tracking;
        float gain;

        void Start()
        {
            if (!target) { Destroy(gameObject); return; }
            var clip = GameAudio.Clip("rocket-flight");
            if (!clip) { Destroy(gameObject); return; }
            transform.position = target.position;
            motor = GameAudio.Source(gameObject); // Built-in Doppler disabled by GameAudio.
            motor.clip = clip;
            motor.loop = true;
            motor.minDistance = 16;
            motor.volume = 0;
            muffle = gameObject.AddComponent<AudioLowPassFilter>();
            motor.Play();
        }

        void LateUpdate()
        {
            if (!motor) return;
            float dt = Time.unscaledDeltaTime;
            if (AudioListener.pause || dt <= 0) { tracking = false; return; }
            elapsed += dt;
            if (elapsed > Rocket.Lifetime + 10) { Destroy(gameObject); return; }
            if (target)
            {
                var sample = (elapsed, target.position, target.forward);
                if (trail.Count > 1 && elapsed - trail[trail.Count - 2].time < .006f)
                    trail[trail.Count - 1] = sample;
                else trail.Add(sample);
            }
            if (!listener || !listener.isActiveAndEnabled)
            {
                listener = FindAnyObjectByType<AudioListener>();
                tracking = false;
            }
            Vector3 ear = listener ? listener.transform.position : Vector3.zero;
            bool finished = !target;
            if (!listener || !listener.isActiveAndEnabled || !Audible(ear, out var direction, out finished))
            {
                tracking = false;
                gain = Mathf.MoveTowards(gain, 0, dt / .065f);
                motor.volume = .6f * Mathf.SmoothStep(0, 1, gain);
                if (finished && gain == 0) Destroy(gameObject);
                return;
            }
            Vector3 velocity = (ear - previousEar) / dt;
            previousEar = ear;
            bool jump = !tracking || dt > .15f || velocity.sqrMagnitude > 120f * 120f;
            earVelocity = jump ? Vector3.zero : Vector3.Lerp(earVelocity, velocity, 1 - Mathf.Exp(-dt / .06f));
            Vector3 offset = ear - transform.position;
            Vector3 radial = offset.normalized;
            // Use the ballistic tangent so packet interpolation cannot modulate the motor.
            // A 375 m/s rocket crosses the sonic singularity. Limit the audible approach shift.
            float approach = Rocket.Speed * Vector3.Dot(direction, radial);
            float pitch = (c - Vector3.Dot(earVelocity, radial)) / Mathf.Max(c - approach, c * .5f);
            pitch = Mathf.Clamp(pitch, .48f, 2f);
            motor.pitch = jump ? pitch : Mathf.Lerp(motor.pitch, pitch, 1 - Mathf.Exp(-dt / .025f));
            tracking = true;
            muffle.cutoffFrequency = Mathf.Clamp(22000 * Mathf.Exp(-offset.magnitude / 250), 500, 22000);
            gain = Mathf.MoveTowards(gain, 1, dt / .035f);
            motor.volume = .6f * Mathf.SmoothStep(0, 1, gain);
        }
    }
}
