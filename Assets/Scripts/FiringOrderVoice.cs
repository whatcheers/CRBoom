using System;
using System.Threading;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Streams a live native firing-order physical engine instance through Unity's AudioSource via OnAudioFilterRead.
    /// Zero allocations on the audio thread.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class FiringOrderVoice : MonoBehaviour
    {
        static AudioClip silentClip;

        readonly object handleLock = new object();
        IntPtr handle;
        volatile bool active;
        int currentPreset = -1;

        public AudioSource Source { get; private set; }
        public int CurrentPreset => currentPreset;

        void Awake()
        {
            EnsureSilentClip();
            Source = GetComponent<AudioSource>();
            Source.clip = silentClip;
            Source.loop = true;
            Source.playOnAwake = false;
            Source.priority = 0;
            Source.volume = 1f;
            Source.minDistance = 10f;
            Source.dopplerLevel = 0f;
            Source.rolloffMode = AudioRolloffMode.Logarithmic;
            Source.maxDistance = 3000f;
        }

        static void EnsureSilentClip()
        {
            if (silentClip) return;
            silentClip = AudioClip.Create("FO_SilentDrive", 48000, 2, 48000, false);
        }

        public void SetPreset(int presetId, uint seed)
        {
            if (!FiringOrderNative.Available || presetId < 0) return;
            if (presetId == currentPreset && handle != IntPtr.Zero) return;

            int sr = AudioSettings.outputSampleRate;
            if (sr <= 0) sr = 48000;
            IntPtr next = FiringOrderNative.fo_create(presetId, seed, sr);
            IntPtr old;
            lock (handleLock)
            {
                old = handle;
                handle = next;
                currentPreset = presetId;
            }
            if (old != IntPtr.Zero) FiringOrderNative.fo_destroy(old);
        }

        public void SetPlaying(bool play)
        {
            if (!Source) return;
            if (play)
            {
                if (handle != IntPtr.Zero) FiringOrderNative.fo_warm_start(handle);
                active = true;
                if (!Source.isPlaying) Source.Play();
            }
            else
            {
                active = false;
                if (Source.isPlaying) Source.Stop();
            }
        }

        public void SetState(float rpm, float throttle, bool sparkCut, bool ignition,
                             float glideSec, int mic, float levelControl, float gain)
        {
            IntPtr h = handle;
            if (h == IntPtr.Zero) return;
            FiringOrderNative.fo_set_state(h, rpm, throttle, sparkCut ? 1 : 0, ignition ? 1 : 0,
                                           glideSec, mic, levelControl, gain);
        }

        public void ShiftClick(float strength)
        {
            IntPtr h = handle;
            if (h == IntPtr.Zero) return;
            FiringOrderNative.fo_shift_click(h, strength);
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!active || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            if (!Monitor.TryEnter(handleLock))
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            try
            {
                if (handle == IntPtr.Zero)
                {
                    Array.Clear(data, 0, data.Length);
                    return;
                }
                FiringOrderNative.fo_render(handle, data, data.Length / channels, channels);
            }
            finally
            {
                Monitor.Exit(handleLock);
            }
        }

        void OnDestroy()
        {
            active = false;
            if (Source && Source.isPlaying) Source.Stop();
            IntPtr old;
            lock (handleLock)
            {
                old = handle;
                handle = IntPtr.Zero;
                currentPreset = -1;
            }
            if (old != IntPtr.Zero) FiringOrderNative.fo_destroy(old);
        }
    }
}
