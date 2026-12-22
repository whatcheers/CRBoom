using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// "Don't Touch Downtown": everything done between leaving the ground and touching it again is one run.
    /// Land on your feet and it is banked. Get up from a crash landing and half is. Splat or go in the river and it is gone.
    /// </summary>
    public sealed class RunScore
    {
        public enum Result { None, Banked, Rough, Lost }

        /// <summary>What the player is doing this frame.</summary>
        public struct Sample
        {
            public Vector3 at;
            public bool off;                                                      // flying camera, car, gun: no run
            public bool airborne, standing, rising, splatted, wet;
            public bool tumbling, latched, riding, climbing;
            public int piece, jumps, aerials, broken, grabs;                             // the piece held (0: none), and counters that only go up
        }

        // Points
        const float PerMetreUp = 10, PerMetreAlong = 5, PerSecondRiding = 60, PerPiece = 5;
        const int MostPieces = 400, DemolitionPieces = 40;
        const float HangFree = 1.5f, HangDrain = .5f;                             // s of holding on to something still before the multiplier drops, and how much it drops a second
        const float RideFor = .3f;                                                // s a piece has to carry you to count
        const float FarOff = 8f;                                                  // m in one frame: put back by the game, not flown
        const int LeastShown = 150;                                               // a stumble is not worth a message

        public const string RocketJump = "ROCKET JUMP", Tumble = "TUMBLE", Latch = "LATCH", Catch = "DEBRIS CATCH",
            RideDown = "RODE IT DOWN", Swap = "PIECE TO PIECE", Aerial = "AERIAL", Demolition = "DEMOLITION", Grab = "SEASON GRAB";
        static readonly Dictionary<string, int> Worth = new()
        {
            { RocketJump, 100 }, { Tumble, 50 }, { Latch, 100 }, { Catch, 300 },
            { RideDown, 600 }, { Swap, 500 }, { Aerial, 500 }, { Demolition, 300 }, { Grab, 200 }
        };

        public bool Active { get; private set; }
        public float Points { get; private set; }
        public float Multiplier { get; private set; } = 1;
        public int Total => Mathf.RoundToInt(Points * Multiplier);
        public bool Draining { get; private set; }
        public int Best { get; set; }
        public string LastTrick { get; private set; }
        public int LastWorth { get; private set; }
        public bool LastWasNew { get; private set; }
        public float SinceTrick { get; private set; } = 99;

        public Result Ended { get; private set; }
        public int EndedWith { get; private set; }                                // banked, or lost
        public bool NewBest { get; private set; }
        public float SinceEnd { get; private set; } = 99;

        readonly Dictionary<string, int> done = new();
        Sample last;
        bool hasLast, counted, heldStill;
        Vector3 origin;
        float height, distance, hung, ridden;
        int brokenAtStart, pieces, lastRidden;

        /// <summary>Forgets everything but the best.</summary>
        public void Reset()
        {
            Active = hasLast = false;
            Ended = Result.None;
            SinceEnd = SinceTrick = 99;
        }

        public void Step(Sample now, float dt)
        {
            SinceEnd += dt;
            SinceTrick += dt;
            if (!hasLast) { last = now; hasLast = true; }
            bool moved = (now.at - last.at).magnitude > Mathf.Max(FarOff, 120 * dt);
            if (Active) Run(now, moved, dt);
            else if (now.airborne && !now.off && !now.splatted && !now.wet && !moved) { Begin(); Run(now, false, dt); }
            last = now;
        }

        void Begin()
        {
            Active = true;
            Points = 0;
            Multiplier = 1;
            Draining = false;
            origin = last.at;
            height = distance = hung = 0;
            brokenAtStart = last.broken;
            pieces = lastRidden = 0;
            counted = heldStill = false;
            ridden = 0;
            done.Clear();
            LastTrick = null;
            SinceTrick = 99;
        }

        void Run(Sample now, bool moved, float dt)
        {
            if (now.off) { Active = false; return; }
            if (now.splatted || now.wet) { End(Result.Lost); return; }
            // Getting up may lift him onto the rubble, but never carries him far sideways. That is the game putting him back.
            Vector3 aside = now.at - last.at;
            aside.y = 0;
            if (now.rising) { End(aside.magnitude > FarOff ? Result.Lost : Result.Rough); return; }
            if (moved) { End(Result.Lost); return; }

            Vector3 flat = now.at - origin;
            float up = flat.y;
            flat.y = 0;
            if (up > height) { Points += (up - height) * PerMetreUp; height = up; }
            if (flat.magnitude > distance) { Points += (flat.magnitude - distance) * PerMetreAlong; distance = flat.magnitude; }

            for (int i = last.jumps; i < now.jumps; i++) Did(RocketJump);
            for (int i = last.aerials; i < now.aerials; i++) Did(Aerial);
            for (int i = last.grabs; i < now.grabs; i++) Did(Grab);
            if (now.tumbling && !last.tumbling && !last.latched && !done.ContainsKey(Tumble)) Did(Tumble);
            int fell = Mathf.Min(MostPieces, now.broken - brokenAtStart);
            if (fell > pieces)
            {
                Points += (fell - pieces) * PerPiece;
                pieces = fell;
                if (pieces >= DemolitionPieces && !done.ContainsKey(Demolition)) Did(Demolition);
            }
            Hold(now, dt);

            Draining = false;
            if (now.latched && !now.riding || now.climbing)
            {
                hung += dt;
                if (hung > HangFree)
                {
                    Draining = Multiplier > 1;
                    Multiplier = Mathf.Max(1, Multiplier - HangDrain * dt);
                }
            }
            else hung = Mathf.Max(0, hung - dt);                                  // letting go for a moment does not start it afresh

            if (now.standing) End(Result.Banked);
        }

        void Hold(Sample now, float dt)
        {
            if (!now.latched) return;
            if (!last.latched)
            {
                ridden = 0;
                counted = false;
                heldStill = !now.riding;
                if (heldStill) Did(Latch);
            }
            if (!now.riding) return;
            Points += PerSecondRiding * dt;
            ridden += dt;
            if (counted || ridden < RideFor) return;
            counted = true;
            if (heldStill) Did(RideDown);
            else if (lastRidden != 0 && lastRidden != now.piece) Did(Swap);
            else Did(Catch);
            lastRidden = now.piece;
        }

        // The first of each kind raises the multiplier. After that each one is worth half the one before.
        void Did(string trick)
        {
            done.TryGetValue(trick, out int before);
            done[trick] = before + 1;
            LastTrick = trick;
            LastWasNew = before == 0;
            LastWorth = Mathf.RoundToInt(Worth[trick] * Mathf.Pow(.5f, before));
            SinceTrick = 0;
            Points += LastWorth;
            if (LastWasNew && done.Count > 1) Multiplier++;
        }

        void End(Result how)
        {
            Active = false;
            Draining = false;
            int total = Total;
            if (total < LeastShown) return;
            Ended = how;
            EndedWith = how == Result.Rough ? total / 2 : total;
            SinceEnd = 0;
            NewBest = how != Result.Lost && EndedWith > Best;
            if (NewBest) Best = EndedWith;
        }

        /// <summary>Seconds the last banked run held the water back.</summary>
        public float Held { get; private set; }

        /// <summary>Match points the last banked run gave.</summary>
        public int Style { get; private set; }

        // ---------------------------------------------------------------- The local player, in solo games
        const string BestKey = "Run_Best";
        Player who;
        PlayerWalk walk;
        PlayerRagdoll ragdoll;

        /// <summary>Not online yet: there the counters are not only his doing.</summary>
        public static bool Playing => !SessionManager.Online;

        public void Load() => Best = PlayerPrefs.GetInt(BestKey, 0);

        public void Watch(Player player, float dt)
        {
            if (!player || !Playing) { Reset(); return; }
            if (dt <= 0) return;
            if (player != who)
            {
                who = player;
                walk = player.GetComponent<PlayerWalk>();
                ragdoll = player.GetComponent<PlayerRagdoll>();
                Reset();
            }
            var at = player.Position;
            bool down = player.Now == Player.State.Down, foot = player.Now == Player.State.OnFoot;
            var held = player.Latched ? ragdoll.LatchedPiece : null;
            int best = Best;
            Step(new Sample
            {
                at = foot ? at + Vector3.up * .95f : at,                          // hips, as when he is down
                off = player.Flying || player.Eliminated || player.Dead || !foot && !down && !player.Splatted,
                airborne = walk.RocketJumping || player.Tumbling,
                standing = foot && walk.Grounded && !walk.RocketJumping && !player.Climbing,
                rising = foot && ragdoll.Rising,
                splatted = player.Splatted,
                wet = (foot || down) && walk.InWater(at, out _),
                tumbling = player.Tumbling,
                latched = player.Latched,
                riding = player.RidingDebris,
                climbing = player.Climbing,
                piece = held ? held.GetHashCode() : 0,
                jumps = walk.RocketJumps,
                aerials = PracticeBot.Hits,
                broken = StructureGraph.TotalBrokenPieces,
                grabs = HighWater.Got(player.PlayerId)
            }, dt);
            if (SinceEnd == 0)
            {
                Held = Ended == Result.Lost ? 0 : HighWater.HoldBack(EndedWith);
                Style = Ended == Result.Lost ? 0 : Match.Style(player.PlayerId, EndedWith);
            }
            if (Best == best) return;
            PlayerPrefs.SetInt(BestKey, Best);
            PlayerPrefs.Save();
        }
    }
}
