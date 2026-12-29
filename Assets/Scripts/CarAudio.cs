using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Mixes RPM- and load-driven engine loops, surface-specific tire sounds and impacts.
    /// </summary>
    [RequireComponent(typeof(RallyCar))]
    public class CarAudio : MonoBehaviour
    {
        // Reference RPM and transition from the preceding recording.
        static readonly (string name, float rpm, float fadeInStart, float fadeInEnd)[] LoopFiles =
        {
            ("engine-idle", 720f, 0f, 0f),
            ("engine-low", 1700f, 1000f, 1450f),
            ("engine-mid", 3000f, 2050f, 2700f),
            ("engine-high", 6000f, 3700f, 5100f)
        };

        const float EngineVolume = 0.58f;
        const float FiringOrderCullDistance = 350f;
        const float SquealVolume = 0.30f, GravelVolume = 0.30f;
        const float SoftestBump = 1.5f, CrashThreshold = 7f, HardestBump = 15f;

        struct LoopLayer
        {
            public AudioSource source;
            public AudioLowPassFilter lpf;
        }

        // Shared procedural one-shot clips generated once per session
        static AudioClip flutterOneShotClip;
        static AudioClip exhaustPopClip;
        static AudioClip bumpThudClip;

        readonly LoopLayer[] engine = new LoopLayer[LoopFiles.Length];
        readonly int[] engineFallback = new int[LoopFiles.Length];
        readonly float[] enginePower = new float[LoopFiles.Length];
        AudioSource squeal;
        AudioLowPassFilter squealLpf;
        AudioSource gravel;
        AudioLowPassFilter gravelLpf;
        AudioSource oneShotSource;
        AudioClip[] bumps;
        AudioClip crash;

        RallyCar car;
        Rigidbody body;
        FiringOrderVoice foVoice;
        AudioListener cachedListener;
        bool useFiringOrder;
        bool foCulled;
        bool legacyEngineReady;
        static bool loggedLive;

        float smoothRpm;
        float smoothLoad;
        float smoothSlip;
        float smoothLooseSurface;
        float smoothRoll;
        float smoothGrass;
        float limiterAmount;
        float revLimitHeld;
        float prevBoost;
        float prevShiftPulse;
        float nextBump;
        float nextThud;
        float nextFlutter;
        float nextPop;
        float on;
        float limiterClock;
        bool bumpStopEngaged;
        bool playing;

        void Awake()
        {
            EnsureProceduralClips();
            car = GetComponent<RallyCar>();
            body = GetComponent<Rigidbody>();

            squeal = StartLoop(GameAudio.Clip("tyre-squeal"), "tyre-squeal", 10f, out squealLpf);
            gravel = StartLoop(GameAudio.Clip("tyre-gravel"), "tyre-gravel", 10f, out gravelLpf);

            var oneShotGo = new GameObject("Sound RallyFX");
            oneShotGo.transform.SetParent(transform, false);
            oneShotSource = GameAudio.Source(oneShotGo);
            oneShotSource.minDistance = 10f;
            oneShotSource.priority = 16;

            bumps = GameAudio.Clips("metal");
            crash = GameAudio.Clip("car-crash");

            if (FiringOrderNative.Available)
            {
                AttachFiringOrder(FiringOrderNative.PresetSubaruGc8);
                if (!loggedLive)
                {
                    loggedLive = true;
                    Debug.Log("[CarAudio] Live FiringOrderUnity active; legacy engine WAVs not loaded.");
                }
            }
            else
            {
                EnsureLegacyEngineLoops();
            }
        }

        void EnsureLegacyEngineLoops()
        {
            if (legacyEngineReady || oneEngine) return;
            legacyEngineReady = true;
            for (int i = 0; i < LoopFiles.Length; i++)
            {
                string clipName = LoopFiles[i].name;
                var s = StartLoop(GameAudio.Clip(clipName), clipName, 10f, out var lpf);
                engine[i] = new LoopLayer { source = s, lpf = lpf };
            }
            for (int i = 0; i < engine.Length; i++) engineFallback[i] = ClosestEngineLayer(i);
        }

        void AttachFiringOrder(int presetId)
        {
            if (!foVoice)
            {
                var foGo = new GameObject("Sound FiringOrder");
                foGo.transform.SetParent(transform, false);
                GameAudio.Source(foGo);
                foVoice = foGo.AddComponent<FiringOrderVoice>();
            }
            uint seed = unchecked((uint)GetEntityId().GetHashCode());
            foVoice.SetPreset(presetId, seed);
            useFiringOrder = foVoice.CurrentPreset >= 0;
        }

        void StopLegacyEngine()
        {
            foreach (var e in engine)
                if (e.source && e.source.isPlaying) e.source.Stop();
        }

        int ClosestEngineLayer(int band)
        {
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < engine.Length; i++)
            {
                if (!engine[i].source) continue;
                float distance = Mathf.Abs(LoopFiles[i].rpm - LoopFiles[band].rpm);
                if (distance >= bestDistance) continue;
                best = i;
                bestDistance = distance;
            }
            return best;
        }

        public enum EngineVoice : byte { RallyBoxer, StreetSedan, MuscleV8, TruckDiesel, ElectricEV, TruckV8, OldJeep, AudiInlineFive }

        bool oneEngine;
        EngineVoice voice = EngineVoice.RallyBoxer;
        float voicePitchScale = 1f;
        float voiceGainScale = 1f;
        float voiceLpfScale = 1f;
        float voiceRpmCeiling = 8000f;
        bool voiceTurboFx = true;

        /// <summary>Configures engine sound character for promoted civilian and campaign vehicles while keeping RallyBoxer unchanged.</summary>
        public void ConfigureVoice(EngineVoice newVoice)
        {
            voice = newVoice;
            switch (newVoice)
            {
                case EngineVoice.StreetSedan:
                    voicePitchScale = 0.95f;
                    voiceGainScale = 0.82f;
                    voiceLpfScale = 0.62f;
                    voiceRpmCeiling = 6500f;
                    voiceTurboFx = false;
                    break;
                case EngineVoice.MuscleV8:
                    voicePitchScale = 0.72f;
                    voiceGainScale = 1.04f;
                    voiceLpfScale = 0.85f;
                    voiceRpmCeiling = 7000f;
                    voiceTurboFx = false;
                    break;
                case EngineVoice.TruckDiesel:
                    voicePitchScale = 0.58f;
                    voiceGainScale = 0.95f;
                    voiceLpfScale = 0.55f;
                    voiceRpmCeiling = 4500f;
                    voiceTurboFx = false;
                    break;
                case EngineVoice.TruckV8:
                    voicePitchScale = 0.70f;
                    voiceGainScale = 0.98f;
                    voiceLpfScale = 0.78f;
                    voiceRpmCeiling = 5600f;
                    voiceTurboFx = false;
                    break;
                case EngineVoice.OldJeep:
                    voicePitchScale = 0.78f;
                    voiceGainScale = 0.92f;
                    voiceLpfScale = 0.70f;
                    voiceRpmCeiling = 4600f;
                    voiceTurboFx = false;
                    break;
                case EngineVoice.AudiInlineFive:
                    voicePitchScale = voiceGainScale = voiceLpfScale = 1f;
                    voiceRpmCeiling = 8000f;
                    voiceTurboFx = false; // Firing Order supplies the flutter and bangs.
                    break;
                case EngineVoice.ElectricEV:
                    voicePitchScale = 1.0f;
                    voiceGainScale = 0.55f;
                    voiceLpfScale = 1.0f;
                    voiceRpmCeiling = 12000f;
                    voiceTurboFx = false;
                    break;
                default:
                    voicePitchScale = 1f;
                    voiceGainScale = 1f;
                    voiceLpfScale = 1f;
                    voiceRpmCeiling = 8000f;
                    voiceTurboFx = true;
                    break;
            }

            if (FiringOrderNative.Available && !oneEngine)
            {
                int preset = FiringOrderNative.PresetForVoice(newVoice);
                if (preset >= 0)
                {
                    AttachFiringOrder(preset);
                    StopLegacyEngine();
                    if (playing && !foCulled && foVoice) foVoice.SetPlaying(true);
                }
                else
                {
                    useFiringOrder = false;
                    if (foVoice) foVoice.SetPlaying(false);
                    EnsureLegacyEngineLoops();
                }
            }
            else if (!oneEngine)
            {
                EnsureLegacyEngineLoops();
            }
        }

        /// <summary>One recording for the whole range, for a car that is not a rally car.</summary>
        public void OneEngine(AudioClip clip)
        {
            if (!clip) return;
            EnsureLegacyEngineLoops();
            if (!engine[0].source) return;
            useFiringOrder = false;
            if (foVoice) foVoice.SetPlaying(false);
            for (int i = 1; i < engine.Length; i++)
            {
                if (engine[i].source) Destroy(engine[i].source.gameObject);
                engine[i] = default;
            }
            engine[0].source.clip = clip;
            oneEngine = true;
            for (int i = 0; i < engine.Length; i++) engineFallback[i] = 0;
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
                playing = on > 0.001f;
                if (playing)
                {
                    smoothRpm = Mathf.Max(car.engineRpm, 700f);
                    smoothLoad = car.ThrottleLoad;
                    smoothSlip = smoothRoll = limiterAmount = limiterClock = revLimitHeld = 0f;
                    smoothLooseSurface = car.CurrentSurface == RbrSurfaceType.Tarmac ? 0f : 1f;
                    smoothGrass = car.CurrentSurface == RbrSurfaceType.Grass ? 1f : 0f;
                    prevBoost = car.TurboBoost;
                    prevShiftPulse = car.ShiftCutPulse;
                    bumpStopEngaged = car.BumpStopImpact > 0.12f;
                    foCulled = false;
                }
                if (useFiringOrder && foVoice)
                {
                    StopLegacyEngine();
                    foVoice.SetPlaying(playing);
                }
                else
                {
                    if (foVoice) foVoice.SetPlaying(false);
                    foreach (var e in engine) Run(e.source);
                }
                Run(squeal);
                Run(gravel);
            }
            if (!playing) return;

            // Keep driver's (and passenger's) own car rich & centered while drifting; full 3D for remote cars
            bool inside = car.playerControl || (Player.Instance && Player.Instance.IsPassenger && Player.Instance.Car == car);
            float targetSpatial = inside ? 0.25f : 1f;
            float targetSpread = inside ? 130f : 60f;
            ApplySpatial(targetSpatial, targetSpread);

            float fast = 1f - Mathf.Exp(-24f * dt);
            float med = 1f - Mathf.Exp(-12f * dt);
            smoothRpm = Mathf.Lerp(smoothRpm, Mathf.Max(car.engineRpm, 700f), fast);
            smoothLoad = Mathf.Lerp(smoothLoad, car.ThrottleLoad, med);

            UpdateEngine(dt, med, inside);
            UpdateTires(dt, med);
            UpdateOneShots();
        }

        void UpdateEngine(float dt, float smoothing, bool inside)
        {
            if (useFiringOrder && foVoice)
            {
                StopLegacyEngine();
                bool far = false;
                if (!inside)
                {
                    if (!cachedListener) cachedListener = FindAnyObjectByType<AudioListener>();
                    Transform ears = cachedListener ? cachedListener.transform : (Camera.main ? Camera.main.transform : null);
                    if (ears)
                        far = (ears.position - transform.position).sqrMagnitude > FiringOrderCullDistance * FiringOrderCullDistance;
                }
                if (far != foCulled)
                {
                    foCulled = far;
                    foVoice.SetPlaying(!far);
                }
                if (far)
                {
                    foVoice.SetState(Mathf.Max(smoothRpm, 500f), 0f, false, false, 0.04f, 0, 0.75f, 0f);
                    return;
                }

                float foGain = Time.timeScale < 0.001f ? 0f : on * EngineVolume * voiceGainScale;
                float rpm = Mathf.Max(smoothRpm, 500f);
                float thr = Mathf.Clamp01(smoothLoad);
                revLimitHeld = car.IsRevLimiting ? revLimitHeld + dt : 0f;
                bool topGear = car.GearCount > 0 && car.currentGear >= car.GearCount;
                bool limiterSpark = car.IsRevLimiting && !topGear && revLimitHeld < 0.30f;
                bool sparkCut = limiterSpark || car.ShiftCutPulse > 0.5f;
                int mic = inside ? (car.CameraViewIndex == 3 ? 2 : (car.CameraViewIndex == 1 ? 1 : 0)) : 0;
                float glide = Mathf.Clamp(dt * 1.5f, 0.015f, 0.06f);
                foVoice.SetState(rpm, thr, sparkCut, car.occupied, glide, mic, 0.88f, foGain);
                return;
            }

            limiterAmount = Mathf.Lerp(limiterAmount, car.IsRevLimiting ? 1f : 0f, smoothing);
            limiterClock = Mathf.Repeat(limiterClock + dt * 18f, 1f);
            float limiterGain = 1f - limiterAmount * (0.12f + 0.12f * Mathf.Sin(limiterClock * 2f * Mathf.PI));
            float shiftDip = 1f - car.ShiftCutPulse * 0.22f;
            float rpmNorm = Mathf.InverseLerp(800f, voiceRpmCeiling, smoothRpm);
            float lpfCutoff = Mathf.Lerp(Mathf.Lerp(1600f, 3800f, rpmNorm),
                Mathf.Lerp(5500f, 12000f, rpmNorm), smoothLoad) * voiceLpfScale;
            float masterEngine = on * EngineVolume * voiceGainScale * Mathf.Lerp(0.62f, 1f, smoothLoad)
                * Mathf.Lerp(0.78f, 1f, rpmNorm) * limiterGain * shiftDip;

            // Add power first so a substitute covering two bands stays at unity gain.
            System.Array.Clear(enginePower, 0, enginePower.Length);
            float fadeIn = 1f;
            for (int i = 0; i < engine.Length; i++)
            {
                float fadeOut = i + 1 < engine.Length
                    ? SmoothBand(LoopFiles[i + 1].fadeInStart, LoopFiles[i + 1].fadeInEnd, smoothRpm)
                    : 0f;
                int target = engineFallback[i];
                if (target >= 0) enginePower[target] += fadeIn - fadeOut;
                fadeIn = fadeOut;
            }

            for (int i = 0; i < engine.Length; i++)
            {
                var layer = engine[i];
                if (!layer.source) continue;
                layer.source.pitch = oneEngine ? Mathf.Lerp(.9f, 1.6f, rpmNorm)
                    : Mathf.Clamp((smoothRpm / LoopFiles[i].rpm) * voicePitchScale, 0.35f, 2.15f);
                layer.source.volume = masterEngine * Mathf.Sqrt(enginePower[i]);
                layer.lpf.cutoffFrequency = lpfCutoff;
            }
        }

        void UpdateTires(float dt, float smoothing)
        {
            float speed = Vector3.ProjectOnPlane(body.linearVelocity, transform.up).magnitude;
            float rawSlip = car.TireSquealIntensity * Mathf.InverseLerp(3f, 9f, speed);
            float slipRate = rawSlip > smoothSlip ? 12f : 19f;
            smoothSlip = Mathf.Lerp(smoothSlip, rawSlip, 1f - Mathf.Exp(-slipRate * dt));
            smoothLooseSurface = Mathf.Lerp(smoothLooseSurface,
                car.CurrentSurface == RbrSurfaceType.Tarmac ? 0f : 1f, smoothing);
            smoothGrass = Mathf.Lerp(smoothGrass, car.CurrentSurface == RbrSurfaceType.Grass ? 1f : 0f, smoothing);

            if (squeal)
            {
                float chirp = Mathf.InverseLerp(0.12f, 0.78f, smoothSlip);
                squeal.volume = on * SquealVolume * chirp * (1f - smoothLooseSurface);
                squeal.pitch = Mathf.Lerp(0.88f, 1.07f, chirp);
                squealLpf.cutoffFrequency = Mathf.Lerp(2600f, 6600f, chirp);
            }

            if (gravel)
            {
                float roll = Mathf.InverseLerp(2f, 17f, speed) * car.GroundedWheelCount * 0.25f;
                smoothRoll = Mathf.Lerp(smoothRoll, roll, smoothing);
                float scrub = Mathf.Clamp01(0.30f * smoothRoll + 0.85f * smoothSlip);
                gravel.volume = on * GravelVolume * smoothLooseSurface * scrub * Mathf.Lerp(1f, 0.58f, smoothGrass);
                gravel.pitch = Mathf.Lerp(0.78f, 1.10f, Mathf.InverseLerp(2f, 22f, speed));
                gravelLpf.cutoffFrequency = Mathf.Lerp(5800f, 2200f, smoothGrass);
            }
        }

        void UpdateOneShots()
        {
            if (useFiringOrder && foVoice)
            {
                if (car.ShiftCutPulse > 0.7f && prevShiftPulse <= 0.7f && Time.time >= nextPop)
                {
                    nextPop = Time.time + 0.25f;
                    foVoice.ShiftClick(8f);
                }
                prevShiftPulse = car.ShiftCutPulse;
                prevBoost = car.TurboBoost;
            }
            else
            {
                // Upshift exhaust pop when shifting at high RPM (rally engines only)
                if (voiceTurboFx && car.ShiftCutPulse > 0.7f && prevShiftPulse <= 0.7f && smoothRpm > 4600f && Time.time >= nextPop)
                {
                    nextPop = Time.time + 0.25f;
                    oneShotSource.PlayOneShot(exhaustPopClip, on * 0.15f);
                }
                prevShiftPulse = car.ShiftCutPulse;

                // Subtle Subaru lift-off wastegate flutter when lifting from high boost (rally engines only)
                float boost = car.TurboBoost;
                if (voiceTurboFx && prevBoost > 0.50f && boost < prevBoost && car.throttle < 0.15f && Time.time >= nextFlutter)
                {
                    nextFlutter = Time.time + 0.60f;
                    oneShotSource.PlayOneShot(flutterOneShotClip, on * Mathf.Lerp(0.07f, 0.16f, prevBoost));
                }
                prevBoost = boost;
            }

            // Use two thresholds so a sustained compression triggers one thud.
            float impact = car.BumpStopImpact;
            if (impact < 0.12f) bumpStopEngaged = false;
            if (impact > 0.24f && !bumpStopEngaged)
            {
                bumpStopEngaged = true;
                if (Time.time >= nextThud)
                {
                    nextThud = Time.time + 0.15f;
                    oneShotSource.PlayOneShot(bumpThudClip, on * Mathf.Lerp(0.07f, 0.27f, impact));
                }
            }
        }

        void ApplySpatial(float blend, float spread)
        {
            foreach (var e in engine) ApplySpatial(e.source, blend, spread);
            if (foVoice) ApplySpatial(foVoice.Source, blend, spread);
            ApplySpatial(squeal, blend, spread);
            ApplySpatial(gravel, blend, spread);
            ApplySpatial(oneShotSource, blend, spread);
        }

        static void ApplySpatial(AudioSource source, float blend, float spread)
        {
            if (!source) return;
            source.spatialBlend = blend;
            source.spread = spread;
        }

        static float SmoothBand(float a, float b, float x)
        {
            float t = Mathf.InverseLerp(a, b, x);
            return 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI);
        }

        void Run(AudioSource s)
        {
            if (!s) return;
            if (playing) s.Play();
            else s.Stop();
        }

        void OnCollisionEnter(Collision hit)
        {
            if (hit.contactCount == 0) return;
            var contact = hit.GetContact(0);
            float speed = Mathf.Abs(Vector3.Dot(hit.relativeVelocity, contact.normal));
            for (int i = 1; i < hit.contactCount; i++)
            {
                var other = hit.GetContact(i);
                float normalSpeed = Mathf.Abs(Vector3.Dot(hit.relativeVelocity, other.normal));
                if (normalSpeed <= speed) continue;
                contact = other;
                speed = normalSpeed;
            }
            Bump(contact.point, speed);
        }

        public void Bump(Vector3 at, float speed)
        {
            var audio = GameAudio.Instance;
            if (speed < SoftestBump || Time.time < nextBump || !audio) return;
            bool heavy = speed >= CrashThreshold;
            AudioClip clip = heavy ? crash : null;
            if (!clip && bumps != null && bumps.Length > 0) clip = bumps[Random.Range(0, bumps.Length)];
            if (!clip) return;
            nextBump = Time.time + 0.12f;

            float severity = heavy ? Mathf.InverseLerp(CrashThreshold, HardestBump, speed)
                : Mathf.InverseLerp(SoftestBump, CrashThreshold, speed);
            float gain = heavy ? Mathf.Lerp(0.50f, 0.92f, severity) : Mathf.Lerp(0.14f, 0.46f, severity);
            float pitch = heavy ? Mathf.Lerp(1.03f, 0.89f, severity) : Mathf.Lerp(1.13f, 0.97f, severity);
            audio.Play(clip, at, gain, pitch * Random.Range(0.96f, 1.04f), 10f);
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
