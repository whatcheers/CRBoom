using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Authentic rally car audio driven by RallyCar's RBR/NGP telemetry:
    /// - 3-band equal-power crossfaded boxer engine loops with load-reactive low-pass filtering
    /// - Hard ignition-cut rev limiter & upshift/overrun exhaust pop
    /// - Turbo spool whistle & lift-off wastegate flutter
    /// - Subtle straight-cut rally gearbox whine
    /// - Progressive Pacejka-slip tire screech (tarmac vs gravel pitch/tone)
    /// - Heavy suspension bump-stop landing thuds & collision bumps
    /// </summary>
    [RequireComponent(typeof(RallyCar))]
    public class CarAudio : MonoBehaviour
    {
        // Engine loops and their steady base RPMs
        static readonly (string name, float rpm)[] LoopFiles =
        {
            ("engine-idle", 750f),
            ("engine-mid", 2750f),
            ("engine-high", 4300f)
        };

        const float EngineVolume = 0.56f;
        const float SquealVolume = 0.42f;
        const float TurboVolume = 0.14f;
        const float WhineVolume = 0.065f;
        const float SoftestBump = 1.5f, HardestBump = 15f;

        struct LoopLayer
        {
            public AudioSource source;
            public AudioLowPassFilter lpf;
            public float baseRpm;
        }

        // Shared procedural clips generated once per session
        static AudioClip turboLoopClip;
        static AudioClip whineLoopClip;
        static AudioClip flutterOneShotClip;
        static AudioClip exhaustPopClip;
        static AudioClip bumpThudClip;

        readonly List<LoopLayer> engine = new List<LoopLayer>();
        AudioSource squeal;
        AudioLowPassFilter squealLpf;
        AudioSource turboSource;
        AudioSource whineSource;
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
            turboSource = StartLoop(turboLoopClip, "turbo-spool", 8f, out _);
            whineSource = StartLoop(whineLoopClip, "gearbox-whine", 8f, out _);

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
                if (turboSource) Run(turboSource);
                if (whineSource) Run(whineSource);
            }
            if (!playing) return;

            // Keep driver's own car rich & centered while drifting; full 3D for remote cars
            float targetSpatial = car.playerControl ? 0.25f : 1f;
            float targetSpread = car.playerControl ? 130f : 60f;
            ApplySpatial(targetSpatial, targetSpread);

            // Smooth telemetry lightly (flywheel inertia already prevents instant RPM jumps)
            float fast = 1f - Mathf.Exp(-24f * dt);
            float med = 1f - Mathf.Exp(-12f * dt);
            smoothRpm = Mathf.Lerp(smoothRpm, Mathf.Max(car.engineRpm, 650f), fast);
            smoothLoad = Mathf.Lerp(smoothLoad, car.ThrottleLoad, med);

            // Hard rev-limiter ignition-cut stutter (~20 Hz)
            float limiterGain = 1f;
            if (car.IsRevLimiting)
            {
                limiterClock += dt;
                limiterGain = (limiterClock % 0.052f) < 0.026f ? 0.20f : 1.0f;
            }
            else
            {
                limiterClock = 0f;
            }

            // Momentary torque-cut dip on upshift
            float shiftDip = 1f - car.ShiftCutPulse * 0.42f;

            // Load-reactive low-pass cutoff: throaty/deep off-throttle, open/raw under load
            float rpmNorm = Mathf.InverseLerp(800f, 8000f, smoothRpm);
            float lpfCutoff = Mathf.Lerp(
                Mathf.Lerp(950f, 2400f, rpmNorm),    // off-throttle overrun
                Mathf.Lerp(5200f, 16500f, rpmNorm),  // full throttle roar
                smoothLoad);

            float masterEngine = on * EngineVolume * Mathf.Lerp(0.52f, 1.0f, smoothLoad) * Mathf.Lerp(0.75f, 1.05f, rpmNorm) * limiterGain * shiftDip;

            // Equal-power 3-band crossfade (idle <-> mid <-> high)
            // Bands: idle [0..2350], mid [1350..4500], high [3100..8500]
            float wIdle = 1f - SmoothBand(1350f, 2350f, smoothRpm);
            float wHigh = SmoothBand(3100f, 4500f, smoothRpm);
            float wMid = Mathf.Clamp01(1f - wIdle - wHigh);
            // Normalize equal-power weights
            float sumSq = wIdle * wIdle + wMid * wMid + wHigh * wHigh;
            float invNorm = sumSq > 1e-4f ? 1f / Mathf.Sqrt(sumSq) : 1f;

            float[] weights = { wIdle * invNorm, wMid * invNorm, wHigh * invNorm };

            for (int i = 0; i < engine.Count && i < weights.Length; i++)
            {
                var layer = engine[i];
                float pitch = Mathf.Clamp(smoothRpm / layer.baseRpm, 0.48f, 2.05f);
                layer.source.pitch = pitch;
                layer.source.volume = masterEngine * weights[i];
                if (layer.lpf != null) layer.lpf.cutoffFrequency = lpfCutoff;
            }

            // Upshift exhaust pop when shifting at high RPM
            if (car.ShiftCutPulse > 0.7f && prevShiftPulse <= 0.7f && smoothRpm > 4600f && Time.time >= nextPop)
            {
                nextPop = Time.time + 0.25f;
                oneShotSource.pitch = Random.Range(0.88f, 1.12f);
                oneShotSource.PlayOneShot(exhaustPopClip, on * 0.42f);
            }
            prevShiftPulse = car.ShiftCutPulse;

            // Turbo spool & lift-off wastegate flutter
            float boost = car.TurboBoost;
            if (turboSource != null)
            {
                turboSource.volume = on * TurboVolume * Mathf.Pow(boost, 1.3f);
                turboSource.pitch = Mathf.Lerp(0.72f, 1.52f, boost);
            }
            if (prevBoost > 0.45f && boost < prevBoost - 0.08f && car.throttle < 0.15f && Time.time >= nextFlutter)
            {
                nextFlutter = Time.time + 0.55f;
                oneShotSource.pitch = Random.Range(0.94f, 1.08f);
                oneShotSource.PlayOneShot(flutterOneShotClip, on * Mathf.Lerp(0.18f, 0.38f, prevBoost));
            }
            prevBoost = boost;

            // Straight-cut rally gearbox whine
            if (whineSource != null)
            {
                float speedFrac = Mathf.Clamp01(car.wheelSpeedKmh / 180f);
                float loadBias = Mathf.Lerp(0.45f, 1.0f, smoothLoad);
                whineSource.volume = on * WhineVolume * speedFrac * loadBias * (car.currentGear > 0 || car.reverse ? 1f : 0f);
                whineSource.pitch = Mathf.Lerp(0.55f, 1.85f, speedFrac);
            }

            // Progressive Pacejka-slip tire screech
            if (squeal != null)
            {
                float speedGate = Mathf.InverseLerp(2.2f, 7.5f, body.linearVelocity.magnitude);
                float rawSlip = Mathf.InverseLerp(0.74f, 1.90f, car.MaxCombinedSlip) * speedGate;
                smoothSlip = Mathf.Lerp(smoothSlip, rawSlip, med);

                bool looseSurface = car.CurrentSurface != RbrSurfaceType.Tarmac;
                float surfVol = looseSurface ? 0.55f : 1.0f;
                squeal.volume = on * SquealVolume * smoothSlip * surfVol;
                squeal.pitch = looseSurface
                    ? Mathf.Lerp(0.62f, 0.78f, smoothSlip)
                    : Mathf.Lerp(0.88f, 1.14f, smoothSlip);
                if (squealLpf != null)
                    squealLpf.cutoffFrequency = looseSurface ? 1900f : 9500f;
            }

            // Heavy suspension bump-stop landing thud
            if (car.BumpStopImpact > 0.16f && Time.time >= nextThud)
            {
                nextThud = Time.time + 0.14f;
                float strength = Mathf.Clamp01(car.BumpStopImpact);
                oneShotSource.pitch = Mathf.Lerp(1.08f, 0.82f, strength) * Random.Range(0.95f, 1.05f);
                oneShotSource.PlayOneShot(bumpThudClip, on * Mathf.Lerp(0.28f, 0.75f, strength));
            }
        }

        void ApplySpatial(float blend, float spread)
        {
            for (int i = 0; i < engine.Count; i++)
            {
                engine[i].source.spatialBlend = blend;
                engine[i].source.spread = spread;
            }
            if (turboSource) { turboSource.spatialBlend = blend; turboSource.spread = spread; }
            if (whineSource) { whineSource.spatialBlend = blend; whineSource.spread = spread; }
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

        // ---- Lightweight Procedural Rally Audio Synthesis ----
        static void EnsureProceduralClips()
        {
            if (turboLoopClip != null) return;
            const int sr = 44100;

            // 1. Turbo turbine whistle (smooth dual-harmonic loop, exact integer cycles for click-free looping)
            {
                int n = sr; // 1.0s
                var data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float s = 0.65f * Mathf.Sin(2f * Mathf.PI * 1650f * t)
                            + 0.25f * Mathf.Sin(2f * Mathf.PI * 3300f * t)
                            + 0.10f * Mathf.Sin(2f * Mathf.PI * 2475f * t);
                    data[i] = s * 0.35f;
                }
                turboLoopClip = MakeClip("Proc_Turbo", data, sr);
            }

            // 2. Straight-cut rally gearbox whine (clean metallic gear mesh harmonics)
            {
                int n = sr;
                var data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float s = 0.60f * Mathf.Sin(2f * Mathf.PI * 620f * t)
                            + 0.28f * Mathf.Sin(2f * Mathf.PI * 1240f * t)
                            + 0.12f * Mathf.Sin(2f * Mathf.PI * 1860f * t);
                    data[i] = s * 0.35f;
                }
                whineLoopClip = MakeClip("Proc_GearWhine", data, sr);
            }

            // 3. Subaru wastegate flutter ("stu-tu-tu" damped AM filtered noise burst)
            {
                int n = (int)(sr * 0.42f);
                var data = new float[n];
                var rng = new System.Random(555);
                float lp1 = 0f, lp2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    // Band-pass approximation around ~1.1-2.4 kHz
                    lp1 += 0.22f * (noise - lp1);
                    lp2 += 0.06f * (lp1 - lp2);
                    float bp = lp1 - lp2;
                    float chop = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * (14.5f - t * 8f) * t);
                    float env = Mathf.Exp(-t * 6.5f) * Mathf.Clamp01(t / 0.012f);
                    data[i] = bp * chop * env * 2.4f;
                }
                flutterOneShotClip = MakeClip("Proc_TurboFlutter", data, sr);
            }

            // 4. Exhaust upshift pop (tight low-mid percussive crack)
            {
                int n = (int)(sr * 0.14f);
                var data = new float[n];
                var rng = new System.Random(1995);
                float lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += 0.12f * (noise - lp);
                    float boom = Mathf.Sin(2f * Mathf.PI * (120f * Mathf.Exp(-t * 14f)) * t);
                    float env = Mathf.Exp(-t * 28f) * Mathf.Clamp01(t / 0.003f);
                    data[i] = (boom * 0.65f + lp * 1.4f) * env;
                }
                exhaustPopClip = MakeClip("Proc_ExhaustPop", data, sr);
            }

            // 5. Heavy suspension bump-stop landing thud (50-95 Hz damped chassis impact)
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
                    float freq = Mathf.Lerp(95f, 44f, Mathf.Clamp01(t / 0.12f));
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
