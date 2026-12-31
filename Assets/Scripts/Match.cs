using System.Collections.Generic;
using AlliantTower;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The shooter: health, kills, points and a five-minute clock. Rockets, charges, falling buildings, cars and long falls all kill.
    /// Everything scored is multiplied by the boosts carried, and dying loses them.
    /// Health always counts. Points only count while a match is on. The host decides everything.
    /// </summary>
    [DefaultExecutionOrder(140)]
    public sealed class Match : MonoBehaviour
    {
        public enum Cause : byte { Blast, Aerial, Buried, RunOver, Fall }

        public struct Fighter : INetworkSerializeByMemcpy
        {
            public ulong id;
            public float health, back, safe;                                      // back: the clock time he returns, 0 while alive; safe: nothing touches him until then
            public int score;
            public ushort kills, deaths, hits;
            public byte multiplier;
        }

        /// <summary>Somebody died.</summary>
        public struct Kill : INetworkSerializeByMemcpy
        {
            public ushort serial;
            public ulong by, victim;
            public Cause cause;
            public bool credited;
            public int points;
        }

        struct Hit { public ulong by; public float when; }
        struct Blasted { public Vector3 at; public ulong by; public float when; public bool fell; }   // fell: a building came down here, and this is who did it

        public const float FullHealth = 100, Length = 300, ArenaRadius = 350;     // s; m around the start point
        public const int MostMultiplier = 5;
        const float DeadFor = 3.5f, SafeFor = 2f, HealAfter = 6f, HealPerSecond = 15f;
        const float DirectHit = 30f, Covered = .35f, KnockedDownAt = 40f;         // damage; the share that gets through cover; less than this only shoves
        const float FallCredit = 8f, DebrisCredit = 15f, DebrisWithin = 60f, BlastReach = 12f;   // s, s, m, m past the walls
        const float RunShare = .01f;
        const int MostStyle = 25;
        const string BestKey = "Match_Best";

        static readonly int[] Worth = { 100, 150, 200, 100, 150 };
        static readonly string[] Did = { "ROCKETED", "SHOT OUT OF THE AIR", "BURIED", "RAN OVER", "DROPPED" };

        static Match current;
        readonly Dictionary<ulong, Fighter> people = new();
        readonly Dictionary<ulong, Hit> lastHit = new();
        readonly List<Blasted> blasts = new();
        readonly List<Kill> kills = new();
        readonly List<ulong> ids = new(), gone = new();
        NetworkManager net;
        string channel;
        bool replica, on, over;
        float ends, nextSend;
        ushort serial;

        public static bool Exists => current;
        /// <summary>The clock is running.</summary>
        public static bool Active => current && current.on;
        /// <summary>The last match has ended and no other has begun.</summary>
        public static bool Over => current && current.over;
        public static bool CanStart => current && !current.on && !current.replica && !CamBotRaid.Active && !Campaign.Active;
        public static float Left => Active ? Mathf.Max(0, current.ends - SessionManager.Clock) : 0;
        public static Boosts Boosts { get; private set; }
        /// <summary>The last few deaths, oldest first.</summary>
        public static IReadOnlyList<Kill> Kills => current ? current.kills : System.Array.Empty<Kill>();
        public static IEnumerable<Fighter> Fighters => current ? current.people.Values : System.Array.Empty<Fighter>();
        public static Fighter Of(ulong id) => current && current.people.TryGetValue(id, out var f) ? f : Fresh(id);
        public static bool Dead(ulong id) => current && current.people.TryGetValue(id, out var f) && f.back > 0;
        public static float Wait(ulong id) => Mathf.Max(0, Of(id).back - SessionManager.Clock);
        /// <summary>How much longer someone who has just come back cannot be hurt or knocked about.</summary>
        public static float SafeLeft(ulong id) => current && current.people.TryGetValue(id, out var f) && f.back <= 0 ? Mathf.Max(0, f.safe - SessionManager.Clock) : 0;
        public static string Verb(Cause cause) => Did[(int)cause];
        public static int Best => PlayerPrefs.GetInt(BestKey, 0);
        public static bool NewBest { get; private set; }

        public static string NameOf(ulong id)
        {
            var p = PlayerRegistry.LookupPlayer(id);
            return p && p.IsLocal ? "YOU" : Rival.Is(p) ? "RIVAL DEVELOPER" : PracticeBot.Is(p) ? "PRACTICE BOT" : id == 0 ? "HOST" : $"PLAYER {id + 1}";
        }

        static Fighter Fresh(ulong id) => new() { id = id, health = FullHealth, multiplier = 1 };

        internal void Initialize(NetworkManager manager)
        {
            current = this;
            net = manager;
            replica = net && !net.IsServer;
            NewBest = false;
            channel = SessionManager.Channel("cr.match");
            Boosts = gameObject.AddComponent<Boosts>();
            Boosts.Initialize(replica);
            gameObject.AddComponent<MatchOverview>();
            if (replica) net.CustomMessagingManager.RegisterNamedMessageHandler(channel, Receive);
            Debug.Log("MATCH ready " + (replica ? "client" : net ? "host" : "solo"));
        }

        void OnDisable()
        {
            if (replica && net && net.CustomMessagingManager != null)
                net.CustomMessagingManager.UnregisterNamedMessageHandler(channel);
            if (current != this) return;
            current = null;
            Boosts = null;
        }

        // ---------------------------------------------------------------- The round
        public static void Begin()
        {
            if (CanStart) current.StartRound();
        }

        /// <summary>Restarts the round immediately (host or solo).</summary>
        public static void Restart()
        {
            if (current && !current.replica) current.StartRound();
        }

        /// <summary>Ends an active solo match and returns cleanly to Free Play.</summary>
        public static void Leave()
        {
            if (!current || current.replica || current.net) return;
            current.on = false;
            current.over = false;
            NewBest = false;
            current.kills.Clear();
            current.blasts.Clear();
            current.lastHit.Clear();
            if (Rival.Body) Destroy(Rival.Body.gameObject);
            var me = Player.Instance;
            if (me) current.people[me.PlayerId] = Fresh(me.PlayerId);
        }

        void StartRound()
        {
            PracticeBot.Clear();
            if (!net) Rival.Ensure();
            on = true;
            over = NewBest = false;
            ends = SessionManager.Clock + Length;
            kills.Clear();
            blasts.Clear();
            lastHit.Clear();
            Roll();
            foreach (ulong id in ids) people[id] = Fresh(id);
            foreach (ulong id in ids) Return(id);
            Boosts.Deal();
            Arm();
            Debug.Log($"MATCH started with {ids.Count}");
        }

        static void Arm()
        {
            var me = Player.Instance;
            if (me && me.Loadout) me.Loadout.Select(Weapon.Rockets);
        }

        void Finish()
        {
            on = false;
            over = true;
            Keep();
            Debug.Log("MATCH over");
        }

        void Keep()
        {
            if (!Player.Instance) return;
            int mine = Of(Player.Instance.PlayerId).score;
            NewBest = mine > Best;
            if (!NewBest) return;
            PlayerPrefs.SetInt(BestKey, mine);
            PlayerPrefs.Save();
        }

        // Who is here now
        void Roll()
        {
            ids.Clear();
            foreach (var p in PlayerRegistry.ConnectedPlayers) if (p) ids.Add(p.PlayerId);
            foreach (ulong id in ids) if (!people.ContainsKey(id)) people[id] = Fresh(id);
            gone.Clear();
            foreach (ulong id in people.Keys) if (!ids.Contains(id)) gone.Add(id);
            foreach (ulong id in gone) { people.Remove(id); lastHit.Remove(id); }
        }

        void Update()
        {
            if (!GameMenu.Open && (!GameHUD.BlocksGameplay || MatchOverview.Active) && CanStart && Input.GetKeyDown(KeyCode.Return)
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt)) StartRound();
        }

        void LateUpdate()
        {
            if (net && !net.IsListening || replica) return;
            float now = SessionManager.Clock;
            Roll();
            foreach (ulong id in ids)
            {
                var f = people[id];
                if (f.back > 0) { if (now >= f.back) Return(id); continue; }
                if (f.health < FullHealth && (!lastHit.TryGetValue(id, out var hit) || now > hit.when + HealAfter))
                {
                    f.health = Mathf.Min(FullHealth, f.health + HealPerSecond * Time.deltaTime);
                    people[id] = f;
                }
                if (!on) continue;
                var p = PlayerRegistry.LookupPlayer(id);
                if (PracticeBot.Is(p) || !Boosts.Take(p.Now == Player.State.OnFoot ? p.Position + Vector3.up * .95f : p.Position)) continue;
                f.multiplier = (byte)Mathf.Min(MostMultiplier, f.multiplier + 1);
                people[id] = f;
                Debug.Log($"MATCH P{id} multiplier x{f.multiplier}");
            }
            if (on && now >= ends) Finish();
            if (!net || now < nextSend) return;
            nextSend = now + .1f;
            Send();
        }

        // ---------------------------------------------------------------- Getting hurt. Host only
        static bool Mortal(Player p) => current && !current.replica && p && !p.Flying && p.Now != Player.State.Artillery && p.Now != Player.State.InMachine
            && SessionManager.AllowKnockback && !Dead(p.PlayerId) && !(Campaign.Immune && p.IsLocal)
            && SafeLeft(p.PlayerId) <= 0;

        /// <summary>A rocket met this person. Called before it goes off.</summary>
        internal static void Direct(Player victim, Player by)
        {
            if (!Mortal(victim)) return;
            bool aerial = victim.Tumbling || victim.Now == Player.State.OnFoot && victim.GetComponent<PlayerWalk>().RocketJumping
                && !Physics.Raycast(victim.Position + Vector3.up * .2f, Vector3.down, 1.4f, Player.World, QueryTriggerInteraction.Ignore);   // a shove barely lifts him
            Hurt(victim, by, aerial ? FullHealth : DirectHit, aerial ? Cause.Aerial : Cause.Blast);
        }

        /// <summary>Notes who set this off, so that whatever it brings down is his doing too.</summary>
        internal static void Remember(Vector3 centre, Player by)
        {
            if (!current || current.replica || !by) return;
            if (current.blasts.Count >= 64) current.blasts.RemoveAt(0);
            current.blasts.Add(new Blasted { at = centre, by = by.PlayerId, when = SessionManager.Clock });
        }

        /// <summary>Part of a building lets go here: down to whoever's blast was last at it, or brought down what fell on it.</summary>
        internal static void Toppled(Vector3 middle, float reach)
        {
            if (!current || current.replica) return;
            float now = SessionManager.Clock;
            var all = current.blasts;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var b = all[i];
                if (now - b.when > DebrisCredit) return;
                if (Flat(b.at - middle).magnitude > (b.fell ? DebrisWithin : reach + BlastReach)) continue;
                if (b.fell && Flat(b.at - middle).magnitude < 5) all.RemoveAt(i); // the same one, still going
                else if (all.Count >= 64) all.RemoveAt(0);
                all.Add(new Blasted { at = middle, by = b.by, when = now, fell = true });
                return;
            }
        }

        // Who brought a building down near here lately
        static Player Toppler(Vector3 at, float within)
        {
            for (int i = current.blasts.Count - 1; i >= 0; i--)
            {
                var b = current.blasts[i];
                if (SessionManager.Clock - b.when > within) return null;
                if (b.fell && Flat(b.at - at).sqrMagnitude < DebrisWithin * DebrisWithin) return PlayerRegistry.LookupPlayer(b.by);
            }
            return null;
        }

        /// <summary>What a blast does to this person. Returns false if it is too weak to knock him over.</summary>
        /// <param name="clear">Nothing solid was in between when it went off.</param>
        internal static bool Splash(Player victim, Player by, Vector3 centre, float radius, float most, bool clear, bool rocket)
        {
            if (!current) return true;
            if (victim == by && !(rocket ? Campaign.OwnRocketHurts : Campaign.OwnBlastHurts) || !Mortal(victim)) return true;   // your own blasts throw you, but only hurt in the campaign, until each has its chip
            float damage = most * (1 - Mathf.Clamp01((Vector3.Distance(Middle(victim), centre) - .5f) / radius)) * (clear ? 1 : Covered);
            if (victim == by && !rocket) damage *= 1.6f;                                     // campaign: standing by your own charge kills
            if (victim.Now == Player.State.InCar) damage *= .5f;
            if (damage < 1) return true;
            Hurt(victim, by, damage, Cause.Blast);
            return damage >= KnockedDownAt || Dead(victim.PlayerId);
        }

        internal static Vector3 Middle(Player p) => p.Now == Player.State.OnFoot ? p.Position + Vector3.up : p.Position;

        static Player FindDebrisCredit(Vector3 at)
        {
            Player by = Toppler(at, DebrisCredit);                      // not whoever fired last while it came down
            float now = SessionManager.Clock;
            for (int i = current.blasts.Count - 1; i >= 0 && !by; i--)
            {
                var b = current.blasts[i];
                if (now - b.when > DebrisCredit) break;
                Vector3 off = b.at - at;
                off.y = 0;
                if (off.sqrMagnitude < DebrisWithin * DebrisWithin) by = PlayerRegistry.LookupPlayer(b.by);
            }
            return by;
        }

        /// <summary>Something heavy ran into him.</summary>
        internal static void Struck(Player victim, RallyCar car, float speed, float share)
        {
            if (!Mortal(victim)) return;
            Player by = null;
            if (car)
            {
                foreach (var p in PlayerRegistry.ConnectedPlayers) if (p && p != victim && p.Car == car) by = p;
            }
            else
            {
                by = FindDebrisCredit(victim.Position);
            }
            float damage = Mathf.Max(0, speed - 3.5f) * share * 7f;
            Hurt(victim, by, by == victim && !Campaign.Active ? damage * .5f : damage, car ? Cause.RunOver : Cause.Buried);
        }

        /// <summary>A large airborne chunk landed directly on him: half his health.</summary>
        internal static void Crushed(Player victim)
        {
            if (!Mortal(victim)) return;
            Hurt(victim, FindDebrisCredit(victim.Position), FullHealth * .5f, Cause.Buried);
        }

        /// <summary>He fell far enough to go flat. In a match that is the end of him.</summary>
        internal static void Fell(Player victim)
        {
            if (!Active || current.replica || !victim || Dead(victim.PlayerId)) return;
            current.people.TryGetValue(victim.PlayerId, out var f);
            Player by = current.lastHit.TryGetValue(victim.PlayerId, out var hit) && SessionManager.Clock - hit.when < FallCredit
                ? PlayerRegistry.LookupPlayer(hit.by) : null;
            if (!by || by == victim) by = Toppler(victim.Position, FallCredit); // the roof went from under him
            current.Die(victim, by, Cause.Fall);
        }

        public static void Hurt(Player victim, Player by, float damage, Cause cause)
        {
            if (damage <= 0 || !Mortal(victim)) return;
            ulong id = victim.PlayerId;
            if (!current.people.TryGetValue(id, out var f)) f = Fresh(id);
            f.health = Mathf.Max(0, f.health - damage);
            current.people[id] = f;
            float now = SessionManager.Clock;
            if (by && by != victim)
            {
                current.lastHit[id] = new Hit { by = by.PlayerId, when = now };
                var shooter = Of(by.PlayerId);
                shooter.hits++;
                current.people[by.PlayerId] = shooter;
            }
            else if (current.lastHit.TryGetValue(id, out var before)) current.lastHit[id] = new Hit { by = before.by, when = now };
            else current.lastHit[id] = new Hit { by = id, when = now };
            BotBrain.Hurt(victim, by);
            if (f.health <= 0) current.Die(victim, by, cause);
        }

        void Die(Player victim, Player by, Cause cause)
        {
            ulong id = victim.PlayerId;
            if (by == victim) by = null;
            var f = Of(id);
            f.health = 0;
            f.back = SessionManager.Clock + DeadFor;
            f.multiplier = 1;
            if (on) f.deaths++;
            people[id] = f;
            var kill = new Kill { serial = ++serial, victim = id, cause = cause, credited = by, by = by ? by.PlayerId : 0 };
            if (by && on)
            {
                var k = Of(by.PlayerId);
                kill.points = Worth[(int)cause] * k.multiplier;
                k.score += kill.points;
                k.kills++;
                people[by.PlayerId] = k;
            }
            if (kills.Count >= 4) kills.RemoveAt(0);
            kills.Add(kill);
            victim.Die();
            Debug.Log($"MATCH P{id} died cause={cause} by={(by ? by.PlayerId.ToString() : "nobody")} points={kill.points}");
        }

        void Return(ulong id)
        {
            var p = PlayerRegistry.LookupPlayer(id);
            if (!people.TryGetValue(id, out var f) || !p) return;
            f.back = 0;
            f.health = FullHealth;
            f.safe = SessionManager.Clock + SafeFor;
            people[id] = f;
            lastHit.Remove(id);
            if (!FindSpot(p, out var at, out float yaw)) { at = p.GetComponent<PlayerWalk>().Safe; yaw = p.transform.eulerAngles.y; }
            p.Respawn(at, yaw);
            if (PracticeBot.Is(p)) PracticeBot.Moved(at);
            if (p.Brain) p.Brain.Reborn(yaw);
        }

        /// <summary>The computer has got itself stuck: a fresh spot, same life.</summary>
        internal static void PutBack(Player p)
        {
            if (!current || !FindSpot(p, out var at, out float yaw)) return;
            p.Respawn(at, yaw);
            if (p.Brain) p.Brain.Reborn(yaw);
        }

        // Open street, near enough to the others to find them and far enough not to land in their sights
        static bool FindSpot(Player who, out Vector3 at, out float yaw)
        {
            if (Campaign.Spot(who, out at, out yaw)) return true;
            yaw = Random.Range(0, 360f);
            at = default;
            var area = PlayableArea.Active;
            var me = Player.Instance;
            if (!me) return false;
            Vector3 middle = me.DowntownStart, around = middle;
            float least = 0, most = 90;
            Player near = null;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
                if (p && p != who && !Dead(p.PlayerId) && (!near || p.IsLocal)) near = p;
            if (near && Flat(near.Position - middle).magnitude < ArenaRadius) { around = near.Position; least = 45; most = 110; }
            for (int i = 0; i < 60; i++)
            {
                Vector3 way = Quaternion.Euler(0, Random.Range(0, 360f), 0) * Vector3.forward;
                Vector3 to = around + way * Random.Range(least, most + i);
                if (Flat(to - middle).magnitude > ArenaRadius) continue;
                bool found = area ? area.TryLanding(to, Quaternion.identity, null, out at)
                    : Player.Ground(new Vector3(to.x, 220, to.z), 320, out at) && Player.Clear(at);
                if (!found || Mathf.Abs(at.y - middle.y) > 5 || !Dry(at)) continue;
                at += Vector3.up * .15f;
                if (near) yaw = Quaternion.LookRotation(Flat(near.Position - at)).eulerAngles.y;
                return true;
            }
            return false;
        }

        // Neither in the river nor down on its bank
        static bool Dry(Vector3 at)
        {
            var river = RiverPhysics.Instance;
            if (!river) return true;
            for (int i = 0; i < 8; i++)
                if (river.SampleWaterY(at + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * 14, out float water) && at.y < water + 4) return false;
            return !river.SampleWaterY(at, out _);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        /// <summary>A little for a run landed during a match. Returns the points, multiplied.</summary>
        internal static int Style(ulong id, int run)
        {
            if (!Active || current.replica || Dead(id)) return 0;
            var f = Of(id);
            int points = Mathf.Min(MostStyle, Mathf.RoundToInt(run * RunShare)) * f.multiplier;
            f.score += points;
            current.people[id] = f;
            return points;
        }

        // ---------------------------------------------------------------- Network
        void Send()
        {
            using var w = new FastBufferWriter(1200, Allocator.Temp);
            w.WriteValueSafe(on);
            w.WriteValueSafe(over);
            w.WriteValueSafe(ends);
            w.WriteValueSafe((byte)people.Count);
            foreach (var f in people.Values) w.WriteValueSafe(f);
            w.WriteValueSafe((byte)kills.Count);
            foreach (var k in kills) w.WriteValueSafe(k);
            Boosts.Write(w);
            foreach (var id in net.ConnectedClientsIds)
                if (id != 0) net.CustomMessagingManager.SendNamedMessage(channel, id, w, NetworkDelivery.UnreliableSequenced);
        }

        void Receive(ulong sender, FastBufferReader r)
        {
            if (sender != NetworkManager.ServerClientId) return;
            bool was = on;
            r.ReadValueSafe(out on);
            r.ReadValueSafe(out bool done);
            r.ReadValueSafe(out ends);
            r.ReadValueSafe(out byte count);
            people.Clear();
            for (int i = 0; i < count; i++) { r.ReadValueSafe(out Fighter f); people[f.id] = f; }
            r.ReadValueSafe(out count);
            kills.Clear();
            for (int i = 0; i < count; i++) { r.ReadValueSafe(out Kill k); kills.Add(k); }
            Boosts.Read(r);
            bool ended = done && !over;
            over = done;
            if (on && !was) Arm();
            if (ended) Keep();
        }
    }
}
