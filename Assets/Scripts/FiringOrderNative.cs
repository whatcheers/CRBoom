using System;
using System.Runtime.InteropServices;

namespace CedarRally
{
    /// <summary>P/Invoke bindings for the native FiringOrderUnity physical engine audio plugin.</summary>
    public static class FiringOrderNative
    {
        const string DllName = "FiringOrderUnity";

        public const int PresetSubaruGc8   = 0;
        public const int PresetTruckV8     = 1;
        public const int PresetMuscleV8    = 2;
        public const int PresetStreetI4    = 3;
        public const int PresetTruckDiesel = 4;
        public const int PresetOldJeep     = 5;
        public const int PresetAudiI5      = 6;

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        static extern int fo_has_rally_five();

        // Older v1 libraries silently map unknown IDs to the Subaru.
        static int RallyFive()
        {
            try { if (fo_has_rally_five() != 0) return PresetAudiI5; }
            catch (EntryPointNotFoundException) { }
            UnityEngine.Debug.LogError("Rebuild FiringOrderUnity with Rally Five-cylinder support.");
            return -1;
        }

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int fo_api_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_prewarm_preset(int presetId);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr fo_create(int presetId, uint seed, int outSampleRate);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_destroy(IntPtr handle);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_warm_start(IntPtr handle);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_set_state(IntPtr handle, float rpm, float throttle, int sparkCut,
                                               int ignition, float glideSec, int mic,
                                               float levelControl, float gain);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_shift_click(IntPtr handle, float strength);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void fo_render(IntPtr handle, float[] interleaved, int frames, int channels);

        static bool checkedAvailable;
        static bool available;

        public static bool Available
        {
            get
            {
                if (!checkedAvailable)
                {
                    checkedAvailable = true;
                    try { available = fo_api_version() == 1; }
                    catch { available = false; }
                }
                return available;
            }
        }

        public static int PresetForVoice(CarAudio.EngineVoice voice) => voice switch
        {
            CarAudio.EngineVoice.RallyBoxer  => PresetSubaruGc8,
            CarAudio.EngineVoice.TruckV8     => PresetTruckV8,
            CarAudio.EngineVoice.MuscleV8    => PresetMuscleV8,
            CarAudio.EngineVoice.StreetSedan => PresetStreetI4,
            CarAudio.EngineVoice.TruckDiesel => PresetTruckDiesel,
            CarAudio.EngineVoice.OldJeep     => PresetOldJeep,
            CarAudio.EngineVoice.AudiInlineFive => RallyFive(),
            _                                => -1
        };
    }
}
