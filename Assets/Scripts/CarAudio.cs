using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Rally car audio driven by RallyCar's RBR/NGP telemetry:
    /// - 3-band equal-power crossfaded WRX boxer engine loops (no pitch clamping in crossfade zones)
    /// - Load-reactive low-pass filtering (deep overrun off-throttle, open roar under load)
    /// - Hard ignition-cut rev limiter, upshift exhaust pop, lift-off wastegate flutter
    /// - Physical loaded-slide tire squeal (silent during normal driving/acceleration, progressive on drifts/lockups)
    /// - Suspension bump-stop landing thuds & collision bumps
    /// </summary>
    [RequireComponent(typeof(RallyCar))]
    public class CarAudio : MonoBehaviour
    {
        // Engine loops and their recorded base RPMs
        static readonly (string name, float rpm)[] LoopFiles =
        {
            ("engine-idle", 760f),
            ("engine-mid", 2650f),
            ("engine-high", 4000f)
        };

        const float EngineVolume = 0.58f;
        const float SquealVolume = 0.36f;
        const float SoftestBump = 1.5f, HardestBump = 15f;

        struct LoopLayer
        {
            public AudioSource source;
            public AudioLowPassFilter lpf;
            public float baseRpm;
        }

        // Shared procedural one-shot clips generated once per session
        static AudioClip flutterOneShotClip;
        static AudioClip exhaustPopClip;
        static AudioClip bumpThudClip;

        readonly List<LoopLayer> engine = new List<LoopLayer>();
        AudioSource squeal;
        AudioLowPassFilter squealLpf;
        AudioSource oneShotSource;
        AudioClip[] bumps;

        RallyCar car;
        Rigidbody body;

        float smoothRpm = 1000f;
        float smoothLoad;
        float smoothSlip;
        float prevBoost;
        float prevShiftPulse;
        float nextBump;
        float nextThud;
        float nextFlutter;
        float nextPop;
        float on;
        float limiterClock;
        bool playing;

        void Awake()
        {
            EnsureProceduralClips();
            car = GetComponent<RallyCar>();
            body = GetComponent<Rigidbody>();

            foreach (var (clipName, recordedRpm) in LoopFiles)
            {
                var s = StartLoop(GameAudio.Clip(clipName), clipName, 10f, out var lpf);
                if (s != null) engine.Add(new LoopLayer { source = s, lpf = lpf, baseRpm = recordedRpm });
            }

            squeal = StartLoop(GameAudio.Clip("tyre-squeal"), "tyre-squeal", 10f, out squealLpf);

            var oneShotGo = new GameObject("Sound RallyFX");
            oneShotGo.transform.SetParent(transform, false);
            oneShotSource = GameAudio.Source(oneShotGo);
            oneShotSource.minDistance = 10f;
            oneShotSource.priority = 16;

            bumps = GameAudio.Clips("metal");
        }

        AudioSource StartLoop(AudioClip clip, string label, float fullWithin, out AudioLowPassFilter lpf)
        {
            lpf = null;
            if (!clip) return null;
            var go = new GameObject("Sound " + label);
            go.transform.SetParent(transform, false);
            var s = GameAudio.Source(go);
            s.clip = clip;
            s.loop = true;
            s.volume = 0f;
            s.minDistance = fullWithin;
            s.priority = 0; // never dropped for rubble
            lpf = go.AddComponent<AudioLowPassFilter>();
            lpf.cutoffFrequency = 18000f;
            return s;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            on = Mathf.MoveTowards(on, car.occupied ? 1f : 0f, 3.5f * dt);

            if (playing != (on > 0.001f))
            {
                playing = !playing;
                foreach (var e in engine) Run(e.source);
                if (squeal) Run(squeal);
            }
            if (!playing) return;

            // Keep driver's own car rich & centered while drifting; full 3D for remote cars
            float targetSpatial = car.playerControl ? 0.25f : 1f;
            float targetSpread = car.playerControl ? 130f : 60f;
            ApplySpatial(targetSpatial, targetSpread);

            float fast = 1f - Mathf.Exp(-24f * dt);
            float med = 1f - Mathf.Exp(-12f * dt);
            smoothRpm = Mathf.Lerp(smoothRpm, Mathf.Max(car.engineRpm, 700f), fast);
            smoothLoad = Mathf.Lerp(smoothLoad, car.ThrottleLoad, med);

            // Hard rev-limiter ignition-cut stutter (~20 Hz)
            float limiterGain = 1f;
            if (car.IsRevLimiting)
            {
                limiterClock += dt;
                limiterGain = (limiterClock % 0.052f) < 0.026f ? 0.22f : 1.0f;
            }
            else
            {
                limiterClock = 0f;
            }

            // Momentary torque-cut dip on upshift
            float shiftDip = 1f - car.ShiftCutPulse * 0.40f;

            // Load-reactive low-pass cutoff: throaty/deep off-throttle, open/raw under load
            float rpmNorm = Mathf.InverseLerp(800f, 8000f, smoothRpm);
            float lpfCutoff = Mathf.Lerp(
                Mathf.Lerp(1050f, 2600f, rpmNorm),    // off-throttle overrun
                Mathf.Lerp(5600f, 17000f, rpmNorm),   // full throttle roar
                smoothLoad);

            float masterEngine = on * EngineVolume * Mathf.Lerp(0.55f, 1.0f, smoothLoad) * Mathf.Lerp(0.76f, 1.04f, rpmNorm) * limiterGain * shiftDip;

            // Equal-power 3-band crossfade with clean unclamped pitch ranges:
            // - idle (760):  fades out 1150 -> 1800 RPM (pitch 0.92 -> 2.36)
            // - mid  (2650): fades in  1150 -> 1800 RPM (pitch 0.43 -> 0.68), fades out 2950 -> 4100 RPM (pitch 1.11 -> 1.55)
            // - high (4000): fades in  2950 -> 4100 RPM (pitch 0.74 -> 1.02), holds up to 8000 RPM (pitch 2.00)
            float wIdle = 1f - SmoothBand(1150f, 1800f, smoothRpm);
            float wHigh = SmoothBand(2950f, 4100f, smoothRpm);
            float wMid = Mathf.Clamp01(1f - wIdle - wHigh);
            float sumSq = wIdle * wIdle + wMid * wMid + wHigh * wHigh;
            float invNorm = sumSq > 1e-4f ? 1f / Mathf.Sqrt(sumSq) : 1f;

            float[] weights = { wIdle * invNorm, wMid * invNorm, wHigh * invNorm };

            for (int i = 0; i < engine.Count && i < weights.Length; i++)
            {
                var layer = engine[i];
                float pitch = Mathf.Clamp(smoothRpm / layer.baseRpm, 0.40f, 2.45f);
                layer.source.pitch = pitch;
                layer.source.volume = masterEngine * weights[i];
                if (layer.lpf != null) layer.lpf.cutoffFrequency = lpfCutoff;
            }

            // Upshift exhaust pop when shifting at high RPM
            if (car.ShiftCutPulse > 0.7f && prevShiftPulse <= 0.7f && smoothRpm > 4600f && Time.time >= nextPop)
            {
                nextPop = Time.time + 0.25f;
                oneShotSource.pitch = Random.Range(0.88f, 1.12f);
                oneShotSource.PlayOneShot(exhaustPopClip, on * 0.36f);
            }
            prevShiftPulse = car.ShiftCutPulse;

            // Subtle Subaru lift-off wastegate flutter when lifting from high boost
            float boost = car.TurboBoost;
            if (prevBoost > 0.50f && boost < prevBoost - 0.08f && car.throttle < 0.15f && Time.time >= nextFlutter)
            {
                nextFlutter = Time.time + 0.60f;
                oneShotSource.pitch = Random.Range(0.94f, 1.08f);
                oneShotSource.PlayOneShot(flutterOneShotClip, on * Mathf.Lerp(0.12f, 0.26f, prevBoost));
            }
            prevBoost = boost;

            // Physical loaded-slide tire screech (completely silent during normal driving & straight-line accel)
            if (squeal != null)
            {
                float speedGate = Mathf.InverseLerp(3.5f, 9.0f, body.linearVelocity.magnitude);
                float rawSlip = car.TireSquealIntensity * speedGate;
                // Faster release than attack so brief chirps don't linger
                float slipRate = rawSlip > smoothSlip ? 10f : 16f;
                smoothSlip = Mathf.Lerp(smoothSlip, rawSlip, 1f - Mathf.Exp(-slipRate * dt));

                bool looseSurface = car.CurrentSurface != RbrSurfaceType.Tarmac;
                float surfVol = looseSurface ? 0.40f : 1.0f;
                squeal.volume = smoothSlip > 0.01f ? on * SquealVolume * smoothSlip * surfVol : 0f;
                squeal.pitch = looseSurface
                    ? Mathf.Lerp(0.62f, 0.76f, smoothSlip)
                    : Mathf.Lerp(0.88f, 1.10f, smoothSlip);
                if (squealLpf != null)
                    squealLpf.cutoffFrequency = looseSurface ? 1600f : 7200f;
            }

            // Heavy suspension bump-stop landing thud
            if (car.BumpStopImpact > 0.20f && Time.time >= nextThud)
            {
                nextThud = Time.time + 0.15f;
                float strength = Mathf.Clamp01(car.BumpStopImpact);
                oneShotSource.pitch = Mathf.Lerp(1.06f, 0.82f, strength) * Random.Range(0.95f, 1.05f);
                oneShotSource.PlayOneShot(bumpThudClip, on * Mathf.Lerp(0.25f, 0.68f, strength));
            }
        }

        void ApplySpatial(float blend, float spread)
        {
            for (int i = 0; i < engine.Count; i++)
            {
                engine[i].source.spatialBlend = blend;
                engine[i].source.spread = spread;
            }
            if (oneShotSource) { oneShotSource.spatialBlend = blend; oneShotSource.spread = spread; }
        }

        static float SmoothBand(float a, float b, float x)
        {
            float t = Mathf.InverseLerp(a, b, x);
            return 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI);
        }

        void Run(AudioSource s)
        {
            if (playing) s.Play();
            else s.Stop();
        }

        void OnCollisionEnter(Collision hit)
        {
            if (hit.contactCount == 0) return;
            var contact = hit.GetContact(0);
            Bump(contact.point, Mathf.Abs(Vector3.Dot(hit.relativeVelocity, contact.normal)));
        }

        public void Bump(Vector3 at, float speed)
        {
            if (bumps == null || bumps.Length == 0 || speed < SoftestBump || Time.time < nextBump || !GameAudio.Instance) return;
            nextBump = Time.time + 0.12f;
            float hard = Mathf.InverseLerp(SoftestBump, HardestBump, speed);
            GameAudio.Instance.Play(
                bumps[Random.Range(0, bumps.Length)],
                at,
                Mathf.Lerp(0.2f, 1f, hard),
                Mathf.Lerp(1.15f, 0.85f, hard) * Random.Range(0.95f, 1.05f),
                10f);
        }

        // ---- Lightweight Procedural One-Shot Rally FX ----
        static void EnsureProceduralClips()
        {
            if (flutterOneShotClip != null) return;
            const int sr = 44100;

            // 1. Subaru wastegate flutter ("stu-tu-tu" damped AM filtered air burst)
            {
                int n = (int)(sr * 0.38f);
                var data = new float[n];
                var rng = new System.Random(555);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp1 += 0.20f * (noise - lp1);
                    lp2 += 0.05f * (lp1 - lp2);
                    float bp = lp1 - lp2;
                    float chop = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * (14f - t * 8f) * t);
                    float env = Mathf.Exp(-t * 7.0f) * Mathf.Clamp01(t / 0.012f);
                    data[i] = bp * chop * env * 2.2f;
                }
                flutterOneShotClip = MakeClip("Proc_TurboFlutter", data, sr);
            }

            // 2. Exhaust upshift pop (tight low-mid percussive crack)
            {
                int n = (int)(sr * 0.13f);
                var data = new float[n];
                var rng = new System.Random(1995);
                float lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.12f * (noise - lp);
                    float boom = Mathf.Sin(2f * Mathf.PI * (115f * Mathf.Exp(-t * 14f)) * t);
                    float env = Mathf.Exp(-t * 28f) * Mathf.Clamp01(t / 0.003f);
                    data[i] = (boom * 0.65f + lp * 1.3f) * env;
                }
                exhaustPopClip = MakeClip("Proc_ExhaustPop", data, sr);
            }

            // 3. Heavy suspension bump-stop landing thud (45-90 Hz damped chassis impact)
            {
                int n = (int)(sr * 0.22f);
                var data = new float[n];
                var rng = new System.Random(981);
                float lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.04f * (noise - lp);
                    float freq = Mathf.Lerp(90f, 44f, Mathf.Clamp01(t / 0.12f));
                    float thump = Mathf.Sin(2f * Mathf.PI * freq * t);
                    float env = Mathf.Exp(-t * 16f) * Mathf.Clamp01(t / 0.004f);
                    data[i] = (thump * 0.85f + lp * 0.9f) * env;
                }
                bumpThudClip = MakeClip("Proc_BumpThud", data, sr);
            }
        }

        static AudioClip MakeClip(string name, float[] samples, int sampleRate)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
