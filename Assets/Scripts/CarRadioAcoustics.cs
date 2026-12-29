using System;
using System.Threading;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Pre-allocated lock-free mono ring buffer shared between the direct car radio tap and delayed echo taps.
    /// Zero allocations on the audio thread.
    /// </summary>
    public sealed class RadioRingBuffer
    {
        public const int Capacity = 131072; // ~2.73 s at 48 kHz; power of two
        const int Mask = Capacity - 1;

        readonly float[] buffer = new float[Capacity];
        int writePos;
        int sampleRate = 48000;

        public int SampleRate
        {
            get => Volatile.Read(ref sampleRate);
            set => Volatile.Write(ref sampleRate, value > 0 ? value : 48000);
        }

        public int WritePos => Volatile.Read(ref writePos);

        public void Clear()
        {
            Array.Clear(buffer, 0, buffer.Length);
            Volatile.Write(ref writePos, 0);
        }

        public void Write(float[] data, int channels)
        {
            if (data == null || channels <= 0) return;
            int frames = data.Length / channels;
            int pos = Volatile.Read(ref writePos);
            float invCh = 1f / channels;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int row = f * channels;
                for (int c = 0; c < channels; c++) sum += data[row + c];
                buffer[pos & Mask] = sum * invCh;
                pos = (pos + 1) & Mask;
            }
            Volatile.Write(ref writePos, pos);
        }

        public float ReadInterpolated(int anchorWritePos, float delaySamples)
        {
            float clamped = delaySamples < 0f ? 0f : (delaySamples > Capacity - 2f ? Capacity - 2f : delaySamples);
            float readIdx = anchorWritePos - clamped;
            int i0 = (int)Math.Floor(readIdx);
            float frac = readIdx - i0;
            float s0 = buffer[i0 & Mask];
            float s1 = buffer[(i0 + 1) & Mask];
            return s0 + (s1 - s0) * frac;
        }
    }

    /// <summary>
    /// Captures dry radio PCM into <see cref="RadioRingBuffer"/> before the direct path low-pass filter,
    /// then applies smoothed direct gain (so AudioSource.volume can stay at 1 and never scale the tap).
    /// </summary>
    public sealed class CarRadioTap : MonoBehaviour
    {
        [NonSerialized] public RadioRingBuffer buffer;
        float targetGain;
        float curGain;
        int seenAudio;

        public bool HasSeenAudio => Volatile.Read(ref seenAudio) != 0;

        public void SetTargetGain(float gain) => Volatile.Write(ref targetGain, Mathf.Clamp01(gain));
        public void ResetGain(float gain) { float g = Mathf.Clamp01(gain); Volatile.Write(ref targetGain, g); curGain = g; }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (buffer == null || channels <= 0) return;
            if (Volatile.Read(ref seenAudio) == 0)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    if (Math.Abs(data[i]) > 1e-4f) { Volatile.Write(ref seenAudio, 1); break; }
                }
            }
            buffer.Write(data, channels);
            int frames = data.Length / channels;
            float target = Volatile.Read(ref targetGain);
            float step = frames > 0 ? (target - curGain) / frames : 0f;
            float g = curGain;
            for (int f = 0; f < frames; f++)
            {
                g += step;
                int row = f * channels;
                for (int c = 0; c < channels; c++) data[row + c] *= g;
            }
            curGain = target;
        }
    }

    /// <summary>
    /// Reads delayed mono audio from <see cref="RadioRingBuffer"/> for one 3D reflected echo source.
    /// Placed before <see cref="AudioLowPassFilter"/> on the echo GameObject.
    /// </summary>
    public sealed class CarRadioEchoTap : MonoBehaviour
    {
        [NonSerialized] public RadioRingBuffer buffer;
        float targetGain;
        float targetDelaySamples;
        float curGain;
        float curDelaySamples;

        public float CurrentGain => Volatile.Read(ref curGain);

        public void SetTarget(float gain, float delaySamples)
        {
            Volatile.Write(ref targetGain, Mathf.Clamp01(gain));
            Volatile.Write(ref targetDelaySamples, Mathf.Clamp(delaySamples, 0f, RadioRingBuffer.Capacity - 2f));
        }

        public void ResetState()
        {
            Volatile.Write(ref targetGain, 0f);
            Volatile.Write(ref targetDelaySamples, 0f);
            Volatile.Write(ref curGain, 0f);
            curDelaySamples = 0f;
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (buffer == null || channels <= 0)
            {
                if (data != null) Array.Clear(data, 0, data.Length);
                return;
            }

            float tGain = Volatile.Read(ref targetGain);
            float cGain = Volatile.Read(ref curGain);
            if (cGain < 1e-5f && tGain < 1e-5f)
            {
                Array.Clear(data, 0, data.Length);
                Volatile.Write(ref curGain, 0f);
                curDelaySamples = Volatile.Read(ref targetDelaySamples);
                return;
            }

            int frames = data.Length / channels;
            int w = buffer.WritePos;
            float tDelay = Volatile.Read(ref targetDelaySamples);
            float invFrames = frames > 0 ? 1f / frames : 0f;
            float gStep = (tGain - cGain) * invFrames;
            float dStep = (tDelay - curDelaySamples) * invFrames;
            float g = cGain;
            float d = curDelaySamples;
            int baseAnchor = w - frames;

            for (int f = 0; f < frames; f++)
            {
                g += gStep;
                d += dStep;
                float sample = buffer.ReadInterpolated(baseAnchor + f, d) * g;
                int row = f * channels;
                for (int c = 0; c < channels; c++) data[row + c] = sample;
            }

            Volatile.Write(ref curGain, tGain);
            curDelaySamples = tDelay;
        }
    }

    /// <summary>
    /// 3D in-car radio speaker rig backed by the shared live-geometry <see cref="BlastPaths.Trace"/> model.
    /// Places a direct 3D speaker in the car plus up to 3 continuous delayed reflection taps updated at 5 Hz.
    /// </summary>
    public sealed class CarRadioAcoustics : MonoBehaviour
    {
        public const int Reflections = 3;
        public const float SpeedOfSound = 343f;
        const float TraceInterval = 0.2f; // 5 Hz
        const float MatchDistanceSqr = 25f * 25f;
        const float CockpitDistance = 1.6f;

        struct EchoSlot
        {
            public AudioSource source;
            public CarRadioEchoTap tap;
            public AudioLowPassFilter filter;
            public Vector3 targetPoint;
            public float targetCutoff;
            public float delaySec;
            public float relGain;
            public bool active;
        }

        readonly RadioRingBuffer ring = new RadioRingBuffer();
        readonly BlastPaths.Echo[] traced = new BlastPaths.Echo[Reflections];
        readonly bool[] tracedUsed = new bool[Reflections];
        readonly bool[] slotMatched = new bool[Reflections];
        readonly EchoSlot[] slots = new EchoSlot[Reflections];

        AudioSource directSource;
        CarRadioTap directTap;
        AudioLowPassFilter directFilter;
        AudioClip dummyClip;

        bool echoesPlaying;
        float traceTimer;
        float rawEnclosure;
        float rawObstruction;
        float smoothEnclosure;
        float smoothObstruction;
        Transform lastCar;

        public AudioSource DirectSource => directSource;
        public bool HasSeenAudio => directTap && directTap.HasSeenAudio;

        void Awake()
        {
            int sr = AudioSettings.outputSampleRate;
            ring.SampleRate = sr > 0 ? sr : 48000;

            var directGo = new GameObject("Car Radio Speaker");
            directGo.transform.SetParent(transform, false);
            directSource = GameAudio.Source(directGo);
            directSource.spatialBlend = 1f;
            directSource.minDistance = 8.5f;
            directSource.priority = 0;
            directSource.dopplerLevel = 0f;
            directSource.volume = 1f; // gain applied inside CarRadioTap so the ring buffer always captures dry PCM
            directSource.bypassListenerEffects = false;
            directSource.ignoreListenerPause = false;
            directTap = directGo.AddComponent<CarRadioTap>();
            directTap.buffer = ring;
            directFilter = directGo.AddComponent<AudioLowPassFilter>();
            directFilter.cutoffFrequency = 22000f;

            dummyClip = AudioClip.Create("CarRadioEchoDrive", 4096, 1, 48000, false);
            var ones = new float[4096];
            for (int i = 0; i < ones.Length; i++) ones[i] = 1f;
            dummyClip.SetData(ones, 0);

            for (int i = 0; i < Reflections; i++)
            {
                var go = new GameObject($"Car Radio Echo {i}");
                go.transform.SetParent(transform, false);
                var s = GameAudio.Source(go);
                s.clip = dummyClip;
                s.loop = true;
                s.spatialBlend = 1f;
                s.spread = 15f;
                s.priority = 128;
                s.dopplerLevel = 0f;
                s.minDistance = 3000f; // avoid double attenuation; BlastPaths provides reflection gain
                s.volume = 1f;
                s.bypassListenerEffects = false;
                s.ignoreListenerPause = false;
                var tap = go.AddComponent<CarRadioEchoTap>();
                tap.buffer = ring;
                var filter = go.AddComponent<AudioLowPassFilter>();
                filter.cutoffFrequency = 7400f;
                slots[i] = new EchoSlot
                {
                    source = s,
                    tap = tap,
                    filter = filter,
                    targetCutoff = 7400f
                };
            }
        }

        void OnDestroy()
        {
            if (dummyClip) Destroy(dummyClip);
        }

        public void SetEchoesActive(bool active)
        {
            if (active == echoesPlaying) return;
            echoesPlaying = active;
            if (active)
            {
                ring.SampleRate = AudioSettings.outputSampleRate;
                for (int i = 0; i < Reflections; i++)
                {
                    if (slots[i].source && !slots[i].source.isPlaying) slots[i].source.Play();
                }
            }
            else
            {
                for (int i = 0; i < Reflections; i++)
                {
                    if (slots[i].source && slots[i].source.isPlaying) slots[i].source.Stop();
                    if (slots[i].tap) slots[i].tap.ResetState();
                    slots[i].active = false;
                    slots[i].relGain = 0f;
                }
                ring.Clear();
                directTap.ResetGain(0f);
            }
        }

        public void ClearBuffer()
        {
            ring.Clear();
            for (int i = 0; i < Reflections; i++)
            {
                if (slots[i].tap) slots[i].tap.ResetState();
                slots[i].active = false;
                slots[i].relGain = 0f;
            }
        }

        public void ResetTraceTimer() => traceTimer = 0f;

        public void ResetAcoustics()
        {
            traceTimer = 0f;
            rawEnclosure = rawObstruction = 0f;
            smoothEnclosure = smoothObstruction = 0f;
            lastCar = null;
            ClearBuffer();
        }

        public static Vector3 SpeakerPosition(Transform car, Vector3 vehicleBounds)
        {
            return car.TransformPoint(0f, Mathf.Clamp(vehicleBounds.y * 0.58f, 0.65f, 1.15f), vehicleBounds.z * 0.12f);
        }

        public static Vector3 ProbePosition(Transform car, Vector3 vehicleBounds)
        {
            // Probe just above the cabin/wing colliders so the car's own layer-0 colliders never self-occlude BlastPaths rays.
            return car.TransformPoint(0f, vehicleBounds.y + 0.35f, 0f);
        }

        public static float ComputeDirectCutoff(float baseCutoff, float obstruction, float distance)
        {
            float obCutoff = Mathf.Lerp(baseCutoff, 850f, Mathf.Sqrt(Mathf.Clamp01(obstruction)));
            return Mathf.Clamp(obCutoff * Mathf.Exp(-distance / 290f), 380f, 22000f);
        }

        public static float ComputeEchoCutoff(float echoCutoff, float echoDistance)
        {
            return Mathf.Clamp(echoCutoff * Mathf.Exp(-echoDistance / 290f), 380f, 22000f);
        }

        /// <summary>Shared trace helper used at runtime and by editor verification tests.</summary>
        public static float TraceForCar(Transform car, Vector3 vehicleBounds, Vector3 listenerPos,
            BlastPaths.Echo[] results, out int count, out float obstruction, out bool inCabin, bool cockpit)
        {
            Vector3 speakerPos = SpeakerPosition(car, vehicleBounds);
            float directDist = Vector3.Distance(speakerPos, listenerPos);
            inCabin = cockpit || directDist < CockpitDistance;
            Vector3 probePos = ProbePosition(car, vehicleBounds);
            float enclosure = BlastPaths.Trace(probePos, listenerPos, results, out count, out obstruction);
            if (inCabin) obstruction = 0f;
            return enclosure;
        }

        public void UpdateAcoustics(RallyCar car, Transform ears, bool cockpit, float baseVolume, float dt)
        {
            if (!car || !ears) return;

            if (lastCar != car.transform)
            {
                lastCar = car.transform;
                traceTimer = 0f;
            }

            Vector3 speakerPos = SpeakerPosition(car.transform, car.vehicleBounds);
            directSource.transform.position = speakerPos;

            Vector3 listenerPos = ears.position;
            float directDist = Vector3.Distance(speakerPos, listenerPos);
            bool inCabin = cockpit || directDist < CockpitDistance;

            traceTimer -= dt;
            if (traceTimer <= 0f)
            {
                traceTimer = TraceInterval;
                rawEnclosure = TraceForCar(car.transform, car.vehicleBounds, listenerPos, traced, out int count, out rawObstruction, out inCabin, cockpit);
                AssignEchoSlots(count, directDist);
            }
            else if (inCabin)
            {
                rawObstruction = 0f;
            }

            float targetBlend = inCabin ? 0.55f : 1f;
            float targetSpread = inCabin ? 150f : 55f;
            float targetMinDist = inCabin ? 4.5f : 8.5f;
            float baseCutoff = inCabin ? 22000f : 14500f;
            float reflectionScale = inCabin ? 0.42f : 0.85f;

            directSource.spatialBlend = Mathf.MoveTowards(directSource.spatialBlend, targetBlend, dt * 4f);
            directSource.spread = Mathf.MoveTowards(directSource.spread, targetSpread, dt * 200f);
            directSource.minDistance = Mathf.MoveTowards(directSource.minDistance, targetMinDist, dt * 10f);

            smoothObstruction = Mathf.MoveTowards(smoothObstruction, rawObstruction, dt * 4f);
            smoothEnclosure = Mathf.MoveTowards(smoothEnclosure, rawEnclosure, dt * 2.5f);

            float directGain = Mathf.Clamp01(baseVolume * (1f - 0.65f * smoothObstruction));
            directTap.SetTargetGain(directGain);
            directFilter.cutoffFrequency = ComputeDirectCutoff(baseCutoff, smoothObstruction, directDist);

            float enclosureBoost = Mathf.Lerp(0.75f, 1.30f, smoothEnclosure);
            float distScale = Mathf.Min(1f, directSource.minDistance / Mathf.Max(1f, directDist));
            int sr = ring.SampleRate;

            for (int i = 0; i < Reflections; i++)
            {
                ref var slot = ref slots[i];
                if (slot.active)
                {
                    if (slot.tap.CurrentGain < 0.005f) slot.source.transform.position = slot.targetPoint;
                    else slot.source.transform.position = Vector3.Lerp(slot.source.transform.position, slot.targetPoint, Mathf.Clamp01(dt * 8f));
                    slot.filter.cutoffFrequency = Mathf.MoveTowards(slot.filter.cutoffFrequency, slot.targetCutoff, dt * 16000f);
                    float gain = Mathf.Clamp01(baseVolume * slot.relGain * reflectionScale * enclosureBoost * distScale);
                    slot.tap.SetTarget(gain, slot.delaySec * sr);
                }
                else
                {
                    slot.tap.SetTarget(0f, slot.delaySec * sr);
                }
            }
        }

        void AssignEchoSlots(int count, float directDist)
        {
            for (int i = 0; i < Reflections; i++) { slotMatched[i] = false; tracedUsed[i] = false; }

            // Pass 1: keep active slots locked to their nearest reflection point within 25 m so echoes don't hop.
            for (int s = 0; s < Reflections; s++)
            {
                if (!slots[s].active) continue;
                int best = -1;
                float bestSqr = MatchDistanceSqr;
                for (int t = 0; t < count; t++)
                {
                    if (tracedUsed[t]) continue;
                    float sqr = (traced[t].point - slots[s].targetPoint).sqrMagnitude;
                    if (sqr < bestSqr) { bestSqr = sqr; best = t; }
                }
                if (best >= 0)
                {
                    ApplyTracedToSlot(s, traced[best], directDist);
                    slotMatched[s] = true;
                    tracedUsed[best] = true;
                }
            }

            // Pass 2: assign remaining traced echoes to unmatched slots.
            for (int t = 0; t < count; t++)
            {
                if (tracedUsed[t]) continue;
                int pick = -1;
                float lowestGain = float.PositiveInfinity;
                for (int s = 0; s < Reflections; s++)
                {
                    if (slotMatched[s]) continue;
                    float g = slots[s].tap.CurrentGain;
                    if (g < lowestGain) { lowestGain = g; pick = s; }
                }
                if (pick < 0) break;
                ApplyTracedToSlot(pick, traced[t], directDist);
                slotMatched[pick] = true;
                tracedUsed[t] = true;
            }

            for (int s = 0; s < Reflections; s++)
            {
                if (slotMatched[s]) continue;
                slots[s].active = false;
                slots[s].relGain = 0f;
            }
        }

        void ApplyTracedToSlot(int slotIndex, in BlastPaths.Echo echo, float directDist)
        {
            ref var slot = ref slots[slotIndex];
            slot.active = true;
            slot.targetPoint = echo.point;
            slot.delaySec = Mathf.Clamp((echo.distance - directDist) / SpeedOfSound, 0.008f, 2.0f);
            slot.relGain = echo.gain;
            slot.targetCutoff = ComputeEchoCutoff(echo.cutoff, echo.distance);
        }
    }
}
