using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>What a radio message sounds like: a click, static under the words, and a click when it closes.</summary>
    sealed class CampaignRadio : MonoBehaviour
    {
        const float Static = .1f, Click = .5f, Fade = .35f, Longest = 4;          // volumes; s; s of static at most
        static CampaignRadio me;
        AudioSource air, clicks;
        float until = -1;

        public static void Call(float seconds)
        {
            if (!me)
            {
                me = new GameObject("Campaign radio").AddComponent<CampaignRadio>();
                DontDestroyOnLoad(me.gameObject);
                me.air = me.Ear("campaign-radio-static", true);
                me.clicks = me.Ear("campaign-radio-click", false);
            }
            me.until = Time.unscaledTime + Mathf.Min(seconds, Longest);
            me.clicks.PlayOneShot(me.clicks.clip, Click);
            me.air.volume = Static;
            me.air.Play();
        }

        public static void Quiet()
        {
            if (!me) return;
            me.until = -1;
            me.air.Stop();
        }

        AudioSource Ear(string clip, bool loop)
        {
            var s = GameAudio.Source(gameObject);
            s.spatialBlend = 0;
            s.clip = GameAudio.Clip(clip);
            s.loop = loop;
            return s;
        }

        void Update()
        {
            if (until < 0) return;
            float left = until - Time.unscaledTime;
            air.volume = Static * Mathf.Clamp01(left / Fade);
            if (left > 0) return;
            until = -1;
            air.Stop();
            clicks.PlayOneShot(clicks.clip, Click);
        }
    }
}
