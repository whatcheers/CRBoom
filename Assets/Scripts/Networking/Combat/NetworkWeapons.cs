using System.Collections.Generic;
using System.Runtime.InteropServices;
using AlliantTower;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    public sealed class NetworkWeapons : MonoBehaviour
    {
        readonly string Channel = SessionManager.Channel("cr.combat");
        enum Op : byte { Rocket, Charge, Detonate, Aim, Fire, Reload, Gun, Blast, Summit, Shell, Remove, RingEars }
        [StructLayout(LayoutKind.Sequential)]
        struct Packet : INetworkSerializeByMemcpy
        {
            public Op action;
            public int id;
            public byte update;
            public ulong owner;
            public Vector3 at, origin;                                            // origin: where a client's shot is aimed from
            public Quaternion rotation;
            public float value, push;                                             // push: above 0 when a blast rocket-jumps its owner
            public double tick;
        }
        sealed class Track
        {
            public Transform body;
            public Packet state;
            public Vector3 target;
            public Quaternion rotation;
        }
        static NetworkWeapons live;
        NetworkManager net;
        readonly Dictionary<int, Track> items = new();
        readonly List<int> gone = new();
        readonly Dictionary<ulong,float> nextCharge = new();
        int serial;
        float next;
        double gunTime;
        static bool Client => live && live.net && !live.net.IsServer;

        public void Initialize(NetworkManager manager)
        {
            live = this;
            net = manager;
            net.CustomMessagingManager.RegisterNamedMessageHandler(Channel, Receive);
            net.OnClientConnectedCallback += Joined;
            if (Application.isBatchMode && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-crCombatExercise") >= 0)
                StartCoroutine(Exercise());
        }
        void OnDestroy()
        {
            if (live == this) live = null;
            if (net)
            {
                net.OnClientConnectedCallback -= Joined;
                net.CustomMessagingManager?.UnregisterNamedMessageHandler(Channel);
            }
            foreach (var item in items.Values)
                if (item.body) Destroy(item.body.gameObject);
        }
        void Joined(ulong id)
        {
            if (!net.IsServer || id == 0) return;
            foreach (var item in items.Values)
                if (item.body) Send(item.state, id);
        }
        void Send(Packet p, ulong to = ulong.MaxValue, bool reliable = true)
        {
            if (!net.IsListening || !net.IsConnectedClient) return;
            p.tick = net.ServerTime.Time;
            if (!reliable) p.update = 1;
            using var writer = new FastBufferWriter(128, Allocator.Temp);
            writer.WriteValueSafe(p);
            var delivery = reliable ? NetworkDelivery.ReliableSequenced : NetworkDelivery.UnreliableSequenced;
            if (!net.IsServer) net.CustomMessagingManager.SendNamedMessage(Channel, 0, writer, delivery);
            else if (to != ulong.MaxValue) net.CustomMessagingManager.SendNamedMessage(Channel, to, writer, delivery);
            else foreach (ulong id in net.ConnectedClientsIds)
                if (id != 0) net.CustomMessagingManager.SendNamedMessage(Channel, id, writer, delivery);
        }
        public static bool CanMount(Player p)
        {
            if (Match.Active || p.Dead || !Campaign.GunOpen) return false;
            var gun = Player.Instance ? Player.Instance.Gun : null;
            if (!gun || Vector3.Distance(p.Position, gun.transform.position) >= 5.2f) return false;
            foreach (var other in PlayerRegistry.ConnectedPlayers)
                if (other && other != p && other.Now == Player.State.Artillery) return false;
            return true;
        }
        internal static int ActiveChargeCount
        {
            get
            {
                if (!live) return 0;
                int n = 0;
                foreach (var item in live.items.Values)
                    if (item.state.action == Op.Charge && item.body) ++n;
                return n;
            }
        }
        internal static int LocalCharges
        {
            get
            {
                if (!Client) return 0;
                int n = 0;
                foreach (var item in live.items.Values)
                    if (item.state.action == Op.Charge && item.state.owner == live.net.LocalClientId) ++n;
                return n;
            }
        }
        internal static bool Request(bool rocket, Ray aim)
        {
            if (!Client) return false;
            live.Send(new Packet { action = rocket ? Op.Rocket : Op.Charge, at = aim.direction, origin = aim.origin });
            return true;
        }

        // The client's camera sits beside or behind what it follows. Believe it within reach of that,
        // with room for what has moved since the last update.
        static Ray Sight(Player player, Packet p)
        {
            Vector3 eye = player.GetComponent<PlayerCamera>().Eye;
            float reach = player.Flying ? 40 : player.Now == Player.State.InCar ? 25 : 8;
            return new Ray((p.origin - eye).sqrMagnitude <= reach * reach ? p.origin : eye, p.at);
        }

        /// <summary>For the test harness: whether a charge of this client's sits here.</summary>
        internal static bool OwnChargeNear(Vector3 at, float within)
        {
            if (!Client) return false;
            foreach (var item in live.items.Values)
                if (item.state.action == Op.Charge && item.state.owner == live.net.LocalClientId &&
                    (item.state.at - at).sqrMagnitude < within * within) return true;
            return false;
        }
        internal static bool Detonate()
        {
            if (!Client) return false;
            live.Send(new Packet { action = Op.Detonate });
            return true;
        }
        internal static bool Operate(SummitGun gun, bool reload)
        {
            if (!Client) return false;
            live.Send(new Packet { action = reload ? Op.Reload : Op.Fire, at = gun.Angles });
            return true;
        }
        internal static void RingEars(ulong owner)
        {
            if (live && live.net.IsServer && live.net.ConnectedClients.ContainsKey(owner))
                live.Send(new Packet { action = Op.RingEars }, owner);
        }
        internal static void Blast(Vector3 point, float radius, bool summit = false, Player jumper = null, float push = 0)
        {
            if (!live || !live.net.IsServer) return;
            live.Record(summit ? Op.Summit : Op.Blast, 0, point);
            live.Send(new Packet { action = summit ? Op.Summit : Op.Blast, at = point, value = radius,
                owner = jumper ? jumper.PlayerId : 0, push = jumper ? push : 0 });
        }
        internal static void TrackShot(Transform body, Player owner, bool charge = false)
        {
            if (!live || !live.net.IsServer) return;
            var p = new Packet { id = ++live.serial, owner = owner ? owner.PlayerId : 0,
                action = charge ? Op.Charge : body.GetComponent<Rocket>() ? Op.Rocket : Op.Shell,
                at = body.position, rotation = body.rotation };
            live.Record(p.action, p.id, p.at);
            live.items.Add(p.id, new Track { body = body, state = p });
            live.Send(p);
        }
        void LateUpdate()
        {
            if (!net || !net.IsListening || !net.IsConnectedClient) return;
            if (Client)
                foreach (var t in items.Values)
                    if (t.body) t.body.SetPositionAndRotation(Vector3.Lerp(t.body.position, t.target, Time.deltaTime * 24),
                        Quaternion.Slerp(t.body.rotation, t.rotation, Time.deltaTime * 24));
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + .05f;
            var local = Player.Instance;
            var gun = local ? local.Gun : null;
            if (gun && net.IsServer)
                Send(new Packet { action = Op.Gun, at = gun.Angles, value = gun.Remaining }, reliable:false);
            if (Client)
            {
                if (gun && local.Now == Player.State.Artillery)
                    Send(new Packet { action = Op.Aim, at = gun.Angles }, reliable:false);
                return;
            }
            gone.Clear();
            foreach (var pair in items)
            {
                var t = pair.Value;
                if (!t.body || t.state.action == Op.Charge && !PlayerRegistry.LookupPlayer(t.state.owner))
                {
                    if (t.body) Destroy(t.body.gameObject);
                    Send(new Packet { action = Op.Remove, id = pair.Key });
                    gone.Add(pair.Key);
                    continue;
                }
                if (t.state.at == t.body.position && t.state.rotation == t.body.rotation) continue;
                t.state.at = t.body.position;
                t.state.rotation = t.body.rotation;
                Send(t.state, reliable:t.state.action == Op.Charge);
            }
            foreach (int id in gone) items.Remove(id);
        }

        void Receive(ulong sender, FastBufferReader reader)
        {
            if (reader.Length - reader.Position != FastBufferWriter.GetWriteSize<Packet>())
            {
                if (exercising) Debug.Log($"CRNET combat reject size={reader.Length - reader.Position} expected={FastBufferWriter.GetWriteSize<Packet>()} sender={sender}");
                return;
            }
            reader.ReadValueSafe(out Packet p);
            if (!Player.Instance) { if (exercising) Debug.Log("CRNET combat reject no local player"); return; }
            var gun = Player.Instance.Gun;
            if (net.IsServer)
            {
                var player = PlayerRegistry.LookupPlayer(sender);
                if (!player || !player.Loadout || !float.IsFinite(p.at.sqrMagnitude) || !float.IsFinite(p.origin.sqrMagnitude))
                {
                    if (exercising) Debug.Log($"CRNET combat reject invalid player/loadout sender={sender} op={p.action}");
                    return;
                }
                if (player.Now == Player.State.Artillery)
                {
                    if (!gun) return;
                    if (p.action == Op.Aim || p.action == Op.Fire)
                        gun.SetAngles(p.at);
                    if (p.action == Op.Fire) gun.FireRemote();
                    if (p.action == Op.Reload) gun.ReloadRemote();
                    return;
                }
                if (player.Loadout.IsHolstered && p.action == Op.Detonate) { if (exercising) Debug.Log($"CRNET combat reject holstered op={p.action}"); return; }
                if (p.action == Op.Detonate)
                {
                    if (ChargePlacer.Instance) ChargePlacer.Instance.Trigger(player.Charges);
                    return;
                }
                if (p.at.sqrMagnitude < .99f || p.at.sqrMagnitude > 1.01f) { if (exercising) Debug.Log($"CRNET combat reject bad dir op={p.action} magSq={p.at.sqrMagnitude}"); return; }
                if (!player.Aiming && !player.Flying && player.Now != Player.State.InCar) { if (exercising) Debug.Log($"CRNET combat reject state={player.Now} op={p.action}"); return; }
                // The shot can overtake the movement packet that says which weapon is out.
                if (p.action == Op.Rocket || p.action == Op.Charge)
                    player.Loadout.Select(p.action == Op.Rocket ? Weapon.Rockets : Weapon.Charges);
                if (p.action == Op.Rocket)
                {
                    var shot = player.Loadout.Fire(Sight(player, p));
                    if (exercising) Debug.Log($"CRNET combat server rocket fired={shot != null} now={player.Loadout.Now} loaded={player.Loadout.Loaded}");
                }
                if (p.action == Op.Charge && ChargePlacer.Instance && player.Loadout.Now == Weapon.Charges &&
                    (!nextCharge.TryGetValue(sender, out var due) || Time.time >= due))
                {
                    nextCharge[sender] = Time.time + .1f;
                    var aim = Sight(player, p);
                    int before = player.Charges.Count;
                    ChargePlacer.Instance.Place(aim, player.Charges, player);
                    if (exercising && player.Charges.Count == before)
                        Debug.Log($"CRNET combat reject charge miss eye={aim.origin} dir={p.at}");
                }
                else if (exercising && p.action == Op.Charge)
                    Debug.Log($"CRNET combat reject charge guard placer={ChargePlacer.Instance != null} now={player.Loadout.Now}");
                return;
            }
            if (sender != 0) return;
            switch (p.action)
            {
                case Op.Gun:
                    if (gun && p.tick >= gunTime)
                    {
                        gunTime = p.tick;
                        gun.Sync(p.at, p.value);
                    }
                    break;
                case Op.RingEars: GameAudio.RingEars(); break;
                case Op.Summit: Record(p.action, 0, p.at); SummitBlast.Detonate(p.at); break;
                case Op.Blast:
                    Record(p.action, 0, p.at);
                    if (p.push > 0 && p.owner == net.LocalClientId)               // start the jump here too, instead of being dragged into it
                        Player.Instance.GetComponent<PlayerWalk>().RocketJump(p.at, p.value, p.push);
                    Explosive.Effects(p.at, p.value);
                    break;
                case Op.Remove:
                    if (items.Remove(p.id, out var removed) && removed.body) Destroy(removed.body.gameObject);
                    break;
                case Op.Charge:
                case Op.Rocket:
                case Op.Shell:
                    if (!items.TryGetValue(p.id, out var t))
                    {
                        if (p.update != 0) return;
                        Record(p.action, p.id, p.at);
                        var body = Visual(p);
                        t = new Track { body = body };
                        items.Add(p.id, t);
                        body.SetPositionAndRotation(p.at, p.rotation);
                    }
                    if (p.tick < t.state.tick) return;
                    t.state = p;
                    t.target = p.at;
                    t.rotation = p.rotation;
                    break;
            }
        }

        readonly int[] observed = new int[16];
        bool exercising;
        Vector3 chargeAt;
        void Record(Op action, int id, Vector3 at)
        {
            if (!exercising) return;
            if (action == Op.Charge) chargeAt = at;
            observed[(int)action]++;
            Debug.Log($"CRNET combat {action} id={id} position={at}");
        }

        System.Collections.IEnumerator Exercise()
        {
            exercising = true;
            int Count(Op op) => observed[(int)op];
            float until = Time.realtimeSinceStartup + 170;
            bool Expired(string stage)
            {
                if (Time.realtimeSinceStartup < until) return false;
                Debug.LogError("CRNET combat FAIL timeout " + stage);
                return true;
            }
            while (!net.IsConnectedClient || !Player.Instance || !Player.Instance.Loadout ||
                   !Player.Instance.Gun || PlayerRegistry.PlayersById.Count < 2)
            {
                if (Expired("spawn")) yield break;
                yield return null;
            }
            var local = Player.Instance;
            var gun = local.Gun;
            if (Client)
            {
                yield return new WaitForSecondsRealtime(2);
                while (local.Now != Player.State.OnFoot)
                {
                    if (Expired("standing")) yield break;
                    yield return null;
                }
                local.Loadout.Select(Weapon.Charges);
                yield return new WaitForSecondsRealtime(.5f);
                // Beside his head, like the shoulder camera: the host has to aim from here too.
                var origin = local.Position + Vector3.up * local.GetComponent<PlayerCamera>().height + local.transform.right * .5f;
                Vector3 direction = default, expected = default;
                for (int i = 0; i < 360; i += 3)
                {
                    var candidate = Quaternion.Euler(-6, i, 0) * Vector3.forward;
                    if (!Physics.Raycast(origin, candidate, out var hit, 150f, Player.World) || hit.distance < 15) continue;
                    if (!hit.collider.GetComponent<Piece>() && !hit.collider.GetComponent<BreakableBuilding>()) continue;
                    direction = candidate;
                    expected = hit.point + hit.normal * .2f;
                    break;
                }
                if (direction == default)
                {
                    Debug.LogError("CRNET combat FAIL no accessible facade");
                    yield break;
                }
                ChargePlacer.Instance.Place(new Ray(origin, direction), local.Charges, local);
                Debug.Log($"CRNET combat client sent charge origin={origin} dir={direction}");
                while (Count(Op.Charge) == 0)
                {
                    if (Expired("charge")) yield break;
                    yield return null;
                }
                if (Vector3.Distance(chargeAt, expected) > .1f)
                {
                    Debug.LogError($"CRNET combat FAIL charge at {chargeAt}, aimed at {expected}");
                    yield break;
                }
                Detonate();
                while (Count(Op.Blast) == 0)
                {
                    if (Expired("charge blast")) yield break;
                    yield return null;
                }
                local.Loadout.Select(Weapon.Rockets);
                yield return new WaitForSecondsRealtime(2);
                while (local.Loadout.Loaded)
                {
                    if (Expired("rocket launch")) yield break;
                    local.Loadout.Fire();
                    if (local.Loadout.Loaded) yield return null;
                }
                Request(true, new Ray(origin, new Vector3(0, -.08f, 1).normalized)); // The host reload timer must reject this one.
            }
            while (Count(Op.Blast) < 2 || Count(Op.Rocket) == 0)
            {
                if (Expired("rocket impact")) yield break;
                yield return null;
            }
            if (net.IsServer)
            {
                foreach (var other in PlayerRegistry.ConnectedPlayers)
                    if (other && !other.IsLocal)
                    {
                        // Place the test operator at the mount, then exercise real network aim/fire/reload.
                        if (other.Now == Player.State.Down)
                        {
                            other.GetComponent<PlayerRagdoll>().ResetStanding();
                            other.StandUp(gun.Entry);
                        }
                        other.GetComponent<PlayerWalk>().Place(gun.Entry, Vector3.zero);
                        if (!CanMount(other))
                        {
                            Debug.LogError("CRNET combat FAIL gun out of reach");
                            yield break;
                        }
                        other.UseCar();
                        break;
                    }
            }
            else
            {
                while (local.Now != Player.State.Artillery)
                {
                    if (Expired("mount")) yield break;
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(.5f);
                Operate(gun, false);
                Operate(gun, false);
                Operate(gun, true);
            }
            while (Count(Op.Summit) == 0 || !gun.Ready)
            {
                if (Expired("artillery impact or reload")) yield break;
                yield return null;
            }
            if (Count(Op.Charge) != 1 || Count(Op.Rocket) != 1 || Count(Op.Blast) != 2 ||
                Count(Op.Shell) != 1 || Count(Op.Summit) != 1)
                Debug.LogError("CRNET combat FAIL duplicate action");
            else Debug.Log("CRNET combat PASS charge=1 rocket=1 blasts=2 shell=1 summit=1 reload=ready");
            exercising = false;
        }

        Transform Visual(Packet p)
        {
            if (p.action == Op.Rocket)
            {
                var shot = Instantiate(Resources.Load<Rocket>("Weapons/Rocket"), p.at, p.rotation);
                shot.enabled = false;
                if (p.owner != net.LocalClientId && GameAudio.Instance)
                    GameAudio.Instance.Play(GameAudio.Clip("rocket-launch"), p.at, .9f, 1.12f, 25);
                return shot.transform;
            }
            if (p.action == Op.Charge) return ChargePlacer.Body(p.at, p.rotation).transform;
            var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            obj.GetComponent<Collider>().enabled = false;
            obj.transform.localScale = new Vector3(.32f,.32f,.85f);
            if (Player.Instance.Gun) Player.Instance.Gun.Recoil();
            return obj.transform;
        }
    }
}

