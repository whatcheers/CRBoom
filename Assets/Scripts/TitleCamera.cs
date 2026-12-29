using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Live cinematic camera over downtown Cedar Rapids for the title screen.
    /// Cycles through curated aerial shots with smooth cross-fades behind the UI,
    /// keeps roof clearance, and glides smoothly down to the player when entering Free Play.
    /// </summary>
    [DefaultExecutionOrder(60)]
    public sealed class TitleCamera : MonoBehaviour
    {
        const float ShotDuration = 15f;
        const float FadeDuration = 0.65f;
        const float MaxFadeAlpha = 0.85f;
        const float GlideOut = 0.75f;
        const float Clearance = 12f;
        const float TitleYawBias = -6f;
        const int ShotCount = 4;

        /// <summary>Subtle dark-navy veil drawn behind the title UI during shot cuts (0..0.85).</summary>
        public float FadeAlpha { get; private set; }

        int shotIndex;
        float shotTime;
        float totalTime;
        float share;

        void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!GameMenu.OnTitle)
            {
                share = 0f;
                FadeAlpha = 0f;
            }
        }

        /// <summary>Immediately positions the camera on the title sequence starting shot.</summary>
        public void SnapOn()
        {
            share = 1f;
            shotIndex = 0;
            shotTime = 0f;
            totalTime = 0f;
            FadeAlpha = 0f;
        }

        /// <summary>Immediately releases the camera (used when starting a mode that reloads or cuts immediately).</summary>
        public void SnapOff()
        {
            share = 0f;
            FadeAlpha = 0f;
        }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            if (GameMenu.OnTitle)
            {
                share = 1f;
                shotTime += dt;
                totalTime += dt;
                if (shotTime >= ShotDuration)
                {
                    shotTime -= ShotDuration;
                    shotIndex = (shotIndex + 1) % ShotCount;
                }

                float fade = 0f;
                if (shotTime > ShotDuration - FadeDuration)
                {
                    float t = Mathf.InverseLerp(ShotDuration - FadeDuration, ShotDuration, shotTime);
                    fade = Mathf.SmoothStep(0f, 1f, t);
                }
                else if (totalTime >= FadeDuration && shotTime < FadeDuration)
                {
                    float t = Mathf.InverseLerp(FadeDuration, 0f, shotTime);
                    fade = Mathf.SmoothStep(0f, 1f, t);
                }
                FadeAlpha = fade * MaxFadeAlpha;
            }
            else
            {
                FadeAlpha = 0f;
                share = Mathf.MoveTowards(share, 0f, dt / GlideOut);
            }

            if (share <= 0f) return;

            var me = Player.Instance;
            Transform rig = me && me.fly ? me.fly.transform : Camera.main ? Camera.main.transform : null;
            if (!rig) return;

            EvaluateShot(shotIndex, shotTime / ShotDuration, out Vector3 pos, out Vector3 lookAt);

            if (Physics.Raycast(new Vector3(pos.x, 400f, pos.z), Vector3.down, out var roof, 420f, Player.World, QueryTriggerInteraction.Ignore))
                pos.y = Mathf.Max(pos.y, roof.point.y + Clearance);

            Vector3 dir = lookAt - pos;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
            Quaternion turn = Quaternion.LookRotation(dir);
            if (GameMenu.OnTitle && GameMenu.ShowingTitleCard)
                turn = Quaternion.AngleAxis(TitleYawBias, Vector3.up) * turn;

            if (share >= 0.999f)
            {
                rig.SetPositionAndRotation(pos, turn);
            }
            else
            {
                float k = Mathf.SmoothStep(0f, 1f, share);
                rig.SetPositionAndRotation(Vector3.Lerp(rig.position, pos, k), Quaternion.Slerp(rig.rotation, turn, k));
            }
        }

        static void EvaluateShot(int index, float t, out Vector3 pos, out Vector3 lookAt)
        {
            float seconds = t * ShotDuration;
            switch (index)
            {
                case 0:
                {
                    // Downtown & Alliant Tower gentle orbit
                    lookAt = new Vector3(-40f, 32f, -20f);
                    float angle = (215f + seconds * 3.2f) * Mathf.Deg2Rad;
                    pos = new Vector3(lookAt.x + Mathf.Cos(angle) * 230f, 78f, lookAt.z + Mathf.Sin(angle) * 230f);
                    break;
                }
                case 1:
                {
                    // Cedar River, Mays Island & Tree of Five Seasons glide
                    float s = Mathf.SmoothStep(0f, 1f, t);
                    pos = Vector3.Lerp(new Vector3(-315f, 52f, -155f), new Vector3(-305f, 56f, 170f), s);
                    lookAt = Vector3.Lerp(new Vector3(-145f, 16f, -35f), new Vector3(-180f, 18f, 105f), s);
                    break;
                }
                case 2:
                {
                    // Quaker Oats & North Downtown sweep
                    lookAt = new Vector3(-210f, 26f, 360f);
                    float angle = (235f - seconds * 3.0f) * Mathf.Deg2Rad;
                    pos = new Vector3(lookAt.x + Mathf.Cos(angle) * 215f, 70f, lookAt.z + Mathf.Sin(angle) * 215f);
                    break;
                }
                default:
                {
                    // High skyline panorama over river bend, bridges, and I-380 corridor
                    lookAt = new Vector3(10f, 20f, -35f);
                    float angle = (140f + seconds * 2.6f) * Mathf.Deg2Rad;
                    pos = new Vector3(lookAt.x + Mathf.Cos(angle) * 305f, 112f, lookAt.z + Mathf.Sin(angle) * 305f);
                    break;
                }
            }
        }
    }
}
