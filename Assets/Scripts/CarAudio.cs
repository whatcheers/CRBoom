using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Engine, tyre and bump sounds. GameAudio adds it to the car. It only reads what RallyCar reports. An empty car is silent and gives up its sound channels.</summary>
    [RequireComponent(typeof(RallyCar))]
    public class CarAudio : MonoBehaviour
    {
        // Engine loops, and the engine speed each was recorded at
        static readonly (string name, float rpm)[] LoopFiles = { ("engine-idle", 720), ("engine-mid", 3000), ("engine-high", 4000) };
        const float EngineVolume = .55f, SquealVolume = .55f;
        const float SoftestBump = 1.5f, HardestBump = 15f;                        // m/s into the surface

        struct Loop { public AudioSource source; public float rpm; }

        readonly List<Loop> engine = new List<Loop>();
        AudioSource squeal;
        AudioClip[] bumps;
        RallyCar car;
        Rigidbody body;
        float rpm, load, slip, nextBump, on;
        bool playing;

        void Awake()
        {
            car = GetComponent<RallyCar>();
            body = GetComponent<Rigidbody>();
            foreach (var (name, recorded) in LoopFiles)
            {
                var s = StartLoop(name, 8);
                if (s) engine.Add(new Loop { source = s, rpm = recorded });
            }
            squeal = StartLoop("tyre-squeal", 8);
            bumps = GameAudio.Clips("metal");
        }

        AudioSource StartLoop(string name, float fullWithin)
        {
            var clip = GameAudio.Clip(name);
            if (!clip) return null;
            var go = new GameObject("Sound " + name);
            go.transform.SetParent(transform, false);
            var s = GameAudio.Source(go);
            s.clip = clip;
            s.loop = true;
            s.volume = 0;
            s.minDistance = fullWithin;
            s.priority = 0;                                                       // never dropped for rubble
            return s;
        }

        void Update()
        {
            on = Mathf.MoveTowards(on, car.occupied ? 1 : 0, 3 * Time.deltaTime);
            if (playing != on > 0)
            {
                playing = !playing;
                foreach (var e in engine) Run(e.source);
                if (squeal) Run(squeal);
            }
            if (!playing) return;
            float quick = 1 - Mathf.Exp(-10 * Time.deltaTime);
            rpm = Mathf.Lerp(rpm, Mathf.Max(car.engineRpm, 700), quick);          // the simulated engine jumps between gears; a real one takes a moment
            load = Mathf.Lerp(load, car.throttle, quick);
            float loud = on * EngineVolume * Mathf.Lerp(.5f, 1f, load) * Mathf.Lerp(.7f, 1f, rpm / 6000);
            for (int i = 0; i < engine.Count; i++)
            {
                engine[i].source.pitch = Mathf.Clamp(rpm / engine[i].rpm, .3f, 3f);
                engine[i].source.volume = loud * Mathf.Sqrt(Share(i));
            }

            if (!squeal) return;
            slip = Mathf.Lerp(slip, Slip(), quick);
            squeal.volume = on * SquealVolume * slip;
            squeal.pitch = Mathf.Lerp(.9f, 1.08f, slip);
        }

        void Run(AudioSource s) { if (playing) s.Play(); else s.Stop(); }

        // How much of the engine sound this loop makes up. Each has faded into the next one up by half way there, before it has to be pitched too far
        float Share(int i)
        {
            if (i > 0 && rpm < engine[i].rpm) return Blend(i - 1);
            if (i < engine.Count - 1 && rpm > engine[i].rpm) return 1 - Blend(i);
            return 1;
        }

        float Blend(int lower) => Mathf.Clamp01(2 * Mathf.InverseLerp(engine[lower].rpm, engine[lower + 1].rpm, rpm));

        // 0 while the tyres grip, 1 when the worst one slides freely
        float Slip()
        {
            float worst = 0;
            foreach (var w in car.wheels)
            {
                if (!w || !w.GetGroundHit(out var hit)) continue;
                worst = Mathf.Max(worst, Mathf.InverseLerp(.2f, .55f, Mathf.Abs(hit.sidewaysSlip)), Mathf.InverseLerp(.45f, 1f, Mathf.Abs(hit.forwardSlip)));
            }
            return worst * Mathf.InverseLerp(1, 5, body.linearVelocity.magnitude);
        }

        void OnCollisionEnter(Collision hit)
        {
            if (hit.contactCount == 0) return;
            var contact = hit.GetContact(0);
            Bump(contact.point, Mathf.Abs(Vector3.Dot(hit.relativeVelocity, contact.normal)));
        }

        public void Bump(Vector3 at, float speed)
        {
            if (bumps.Length == 0 || speed < SoftestBump || Time.time < nextBump || !GameAudio.Instance) return;
            nextBump = Time.time + .12f;
            float hard = Mathf.InverseLerp(SoftestBump, HardestBump, speed);
            GameAudio.Instance.Play(bumps[Random.Range(0, bumps.Length)], at, Mathf.Lerp(.2f, 1f, hard), Mathf.Lerp(1.15f, .85f, hard) * Random.Range(.95f, 1.05f), 10);
        }
    }
}
