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

        void Start()
        {
            firedFrom = Stands;
            var hiss = GameAudio.Source(gameObject);
            hiss.clip = GameAudio.Clip("rocket-flight");
            hiss.loop = true;
            hiss.minDistance = 16;
            hiss.pitch = 1.12f;
            hiss.volume = .6f;
            if (hiss.clip) hiss.Play();
        }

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

            float end = Mathf.Min(age + dt, Mathf.Clamp(Fuse / Speed, 0, Lifetime));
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
            if (Fuse >= Range || age < Fuse / Speed) return false;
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
}
