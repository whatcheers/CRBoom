using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Tracks avatar launches (rocket jumps, blasts, car/debris hits, car ejections, tumbles)
    /// and maintains per-game peak height and horizontal distance high scores.
    /// </summary>
    public sealed class LaunchMeter
    {
        const float MinHeight = 0.5f;
        const float MinDistance = 1.0f;

        public bool Active { get; private set; }
        public bool Airborne { get; private set; }
        public bool HasLaunch { get; private set; }
        public float Height { get; private set; }
        public float Distance { get; private set; }
        public float BestHeight { get; private set; }
        public float BestDistance { get; private set; }
        public bool NewBestHeight { get; private set; }
        public bool NewBestDistance { get; private set; }
        public bool NewBest => NewBestHeight || NewBestDistance;

        Player trackedPlayer;
        PlayerWalk walk;
        PlayerRagdoll ragdoll;

        Vector3 origin;
        Vector3 prevPos;
        bool hasPrev;
        bool prevValid;
        bool prevDown;

        bool wasRocketJump;
        float liveHeight;
        float liveDistance;

        bool savedHasLaunch;
        float savedHeight;
        float savedDistance;
        bool savedNewBestH;
        bool savedNewBestD;
        float priorBestH;
        float priorBestD;

        public void Reset()
        {
            Active = false;
            Airborne = false;
            HasLaunch = false;
            Height = 0f;
            Distance = 0f;
            BestHeight = 0f;
            BestDistance = 0f;
            NewBestHeight = false;
            NewBestDistance = false;

            trackedPlayer = null;
            walk = null;
            ragdoll = null;

            origin = Vector3.zero;
            prevPos = Vector3.zero;
            hasPrev = false;
            prevValid = false;
            prevDown = false;

            wasRocketJump = false;
            liveHeight = 0f;
            liveDistance = 0f;

            savedHasLaunch = false;
            savedHeight = 0f;
            savedDistance = 0f;
            savedNewBestH = false;
            savedNewBestD = false;
            priorBestH = 0f;
            priorBestD = 0f;
        }

        public void Sample(Player player, float dt)
        {
            if (!player)
            {
                if (Active) Finish();
                return;
            }

            if (player != trackedPlayer)
            {
                if (Active) Finish();
                trackedPlayer = player;
                walk = player.GetComponent<PlayerWalk>();
                ragdoll = player.GetComponent<PlayerRagdoll>();
                hasPrev = false;
                prevValid = false;
                prevDown = false;
            }

            // Use pelvis consistently so OnFoot -> Down doesn't shift vertically by ~0.95 m.
            Vector3 bodyPos = ragdoll && ragdoll.Pelvis
                ? ragdoll.Pelvis.position
                : player.transform.position + Vector3.up * 0.95f;

            bool invalid = player.Flying
                        || player.Eliminated
                        || player.Now == Player.State.InCar
                        || player.Now == Player.State.Artillery
                        || player.Climbing;

            bool rocketJump = walk && walk.RocketJumping;
            bool down = player.Now == Player.State.Down;
            bool airborne = rocketJump || player.Tumbling || player.RidingDebris;

            Step(bodyPos, rocketJump, down, airborne, invalid, dt);
        }

        public void Step(Vector3 bodyPos, bool rocketJump, bool down, bool airborne, bool invalid, float dt)
        {
            float maxStep = Mathf.Max(6f, 120f * Mathf.Max(dt, 0.02f));
            bool jumpedFar = hasPrev && Vector3.Distance(bodyPos, prevPos) > maxStep;

            if (invalid)
            {
                if (Active) Finish();
                prevPos = bodyPos;
                prevValid = false;
                prevDown = false;
                hasPrev = true;
                return;
            }

            bool launchingNow = rocketJump || down;

            if (!Active)
            {
                if (launchingNow)
                {
                    origin = (hasPrev && prevValid && !jumpedFar) ? prevPos : bodyPos;
                    savedHasLaunch = HasLaunch;
                    savedHeight = Height;
                    savedDistance = Distance;
                    savedNewBestH = NewBestHeight;
                    savedNewBestD = NewBestDistance;
                    priorBestH = BestHeight;
                    priorBestD = BestDistance;

                    Active = true;
                    wasRocketJump = rocketJump;
                    liveHeight = 0f;
                    liveDistance = 0f;
                    Height = 0f;
                    Distance = 0f;
                    NewBestHeight = false;
                    NewBestDistance = false;
                    Airborne = airborne;

                    if (!jumpedFar) Measure(bodyPos);
                }
                else
                {
                    Airborne = false;
                }

                prevPos = bodyPos;
                prevValid = true;
                prevDown = down;
                hasPrev = true;
                return;
            }

            // Active launch
            if (jumpedFar)
            {
                Finish();
                prevPos = bodyPos;
                prevValid = true;
                prevDown = down;
                hasPrev = true;
                return;
            }

            if (!launchingNow)
            {
                // Skip sampling after ragdoll recovery so StandingRoom pops don't grant fake height.
                if (!prevDown) Measure(bodyPos);
                Finish();
                prevPos = bodyPos;
                prevValid = true;
                prevDown = down;
                hasPrev = true;
                return;
            }

            wasRocketJump |= rocketJump;
            Airborne = airborne;
            Measure(bodyPos);

            prevPos = bodyPos;
            prevValid = true;
            prevDown = down;
            hasPrev = true;
        }

        void Measure(Vector3 bodyPos)
        {
            float h = Mathf.Max(0f, bodyPos.y - origin.y);
            float d = Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(bodyPos.x, bodyPos.z));

            if (h > liveHeight) liveHeight = h;
            if (d > liveDistance) liveDistance = d;

            Height = liveHeight;
            Distance = liveDistance;

            if (liveHeight >= MinHeight && liveHeight > BestHeight)
            {
                BestHeight = liveHeight;
                if (priorBestH >= MinHeight) NewBestHeight = true;
            }

            if (liveDistance >= MinDistance && liveDistance > BestDistance)
            {
                BestDistance = liveDistance;
                if (priorBestD >= MinDistance) NewBestDistance = true;
            }
        }

        void Finish()
        {
            Active = false;
            Airborne = false;

            if (wasRocketJump || liveHeight >= MinHeight || liveDistance >= MinDistance)
            {
                HasLaunch = true;
                Height = liveHeight;
                Distance = liveDistance;
            }
            else
            {
                HasLaunch = savedHasLaunch;
                Height = savedHeight;
                Distance = savedDistance;
                NewBestHeight = savedNewBestH;
                NewBestDistance = savedNewBestD;
            }
        }
    }
}
