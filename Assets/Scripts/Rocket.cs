using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Flies straight, faster and faster, and goes off on whatever it meets.</summary>
    public class Rocket : MonoBehaviour
    {
        public float startSpeed = 40f, topSpeed = 120f, secondsToTop = .5f;
        public float radius = 7f, damage = 480f, pushSpeed = 13f;
        public float hurt = 65f;                                                  // health lost right beside the blast

        public const float Nose = .58f;                                           // m from the model's middle to its tip
        const float Tail = .47f, Thickness = .06f, Range = 1500f, SpinPerSecond = 500f;
        const float BodyReach = .8f;                                              // m: passing this close to a person counts as a hit, so people can be hit in mid-air
        public const float StandOff = .2f;                                               // goes off this far in front of the surface

        /// <summary>It goes off after this many metres at the latest. Trim on a building that is being split can stop being solid while the rocket is on its way.</summary>
        public float Fuse { get; set; } = Range;

        public PlayerWalk Owner { get; set; }
        /// <summary>Never hit by his own rocket, even while he flies and his body stands somewhere else.</summary>
        public Player Shooter { get; set; }
        float age, flown;
        Vector3? firedFrom;
        Vector3 Stands => Shooter && !Shooter.Flying ? Shooter.Position : transform.position;   // from the flying camera: where the rocket leaves

        void Start()
        {
            firedFrom = Stands;
            var hiss = GameAudio.Source(gameObject);
            hiss.clip = GameAudio.Clip("rocket-flight");
            hiss.loop = true;
            hiss.minDistance = 10;
            hiss.volume = .6f;
            if (hiss.clip) hiss.Play();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            age += dt;
            float step = Mathf.Lerp(startSpeed, topSpeed, age / secondsToTop) * dt;
            Vector3 way = transform.forward, nose = transform.position + way * Nose;
            Vector3 start = nose - way * Thickness;
            bool solid = Physics.SphereCast(start, Thickness, way, out var hit, step + Thickness, CamBotArmour.Shootable, QueryTriggerInteraction.Ignore);
            if (Player.Struck(start, way, solid ? hit.distance : step + Thickness, BodyReach, Shooter, out float person, out var victim))
            {
                PracticeBot.RocketHit(victim, Shooter);
                Match.Direct(victim, Shooter);
                Explode(start + way * person);
                return;
            }
            if (solid)
            {
                Explode(hit.point + hit.normal * StandOff);
                return;
            }
            if (flown + step >= Fuse && Fuse < Range)
            {
                Explode(nose + way * (Fuse - flown - StandOff));
                return;
            }
            Vector3 tail = transform.position - way * Tail;
            transform.position += way * step;
            transform.Rotate(0, 0, SpinPerSecond * dt, Space.Self);
            if (DustEmitter.Instance) DustEmitter.Instance.Trail(tail, tail + way * step);
            flown += step;
            if (flown > Range) Destroy(gameObject);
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
