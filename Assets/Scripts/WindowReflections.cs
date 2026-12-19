using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// Takes a picture of the street for the window glass to reflect in the parts of town near the player, one at a time
    /// and one face a frame, so there is no pause. A new one is taken when the time of day changes. Elsewhere glass shows the sky.
    /// </summary>
    public class WindowReflections : MonoBehaviour
    {
        const float Reach = 320;
        const int GiveUp = 120;                                                   // frames
        static readonly int Night = Shader.PropertyToID("_NightFactor");
        public ReflectionProbe[] probes;
        int[] taken;                                                              // time of day each picture was taken at
        int preset = -1, current = -1, job, frames, wait;
        public bool Busy => current >= 0 || wait > 0 || Next() >= 0;

        void Awake()
        {
            taken = new int[probes.Length];
            for (int i = 0; i < taken.Length; i++) { taken[i] = -1; probes[i].enabled = false; }   // one without a picture reflects black
        }

        void Update()
        {
            Shader.SetGlobalFloat(Night, AtmosphereController.NightFactor);
            if (preset != AtmosphereController.PresetIndex)
            {
                preset = AtmosphereController.PresetIndex;
                for (int i = 0; i < probes.Length; i++)
                    if (i != current && Distance(i) > Reach) { probes[i].enabled = false; taken[i] = -1; }
                wait = 3;                                                         // a few frames for the sky and light to settle
            }
            if (current >= 0)
            {
                if (!probes[current].IsFinishedRendering(job) && ++frames < GiveUp) return;
                current = -1;
            }
            if (wait > 0) { wait--; return; }
            current = Next();
            if (current < 0) return;
            probes[current].enabled = true;
            taken[current] = preset;
            frames = 0;
            job = probes[current].RenderProbe();
        }

        float Distance(int i) => Camera.main ? Vector3.Distance(Camera.main.transform.position, probes[i].transform.position) : float.MaxValue;

        int Next()
        {
            if (taken == null || !Camera.main) return -1;
            Vector3 eye = Camera.main.transform.position;
            int best = -1;
            float near = Reach * Reach;
            for (int i = 0; i < probes.Length; i++)
            {
                float d = (probes[i].transform.position - eye).sqrMagnitude;
                if (taken[i] != preset && d < near) { near = d; best = i; }
            }
            return best;
        }
    }
}
