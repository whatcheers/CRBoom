using System.Collections.Generic;
using UnityEngine;

namespace CedarRally
{
    public static class FloodPlayers
    {
        public static IEnumerable<ulong> Ids => PlayerRegistry.PlayersById.Keys;
        public static ulong LocalId => Player.Instance ? Player.Instance.PlayerId : 0;
        public static Vector3 Position(ulong id) => PlayerRegistry.LookupPlayer(id).Position;
        public static bool SafeGrip(ulong id) => PlayerRegistry.LookupPlayer(id).Climbing;
    }

    public static class PlayerRegistry
    {
        static readonly Dictionary<ulong, Player> players = new();
        public static IReadOnlyDictionary<ulong, Player> PlayersById => players;
        public static IEnumerable<Player> ConnectedPlayers => players.Values;
        public static Player LocalPlayer { get; private set; }
        public static Player LookupPlayer(ulong id) => players.TryGetValue(id, out var player) ? player : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            players.Clear();
            LocalPlayer = null;
        }

        internal static bool Reserved(RallyCar candidate)
        {
            foreach (var other in players.Values)
                if (other && other.Now == Player.State.GettingIn && other.NearCar == candidate) return true;
            return false;
        }

        internal static void Register(Player player)
        {
            if (LookupPlayer(player.PlayerId) == player) return;
            ulong id = players.Count == 0 ? 0 : ulong.MaxValue;
            while (players.ContainsKey(id)) id--;
            Bind(player, id, players.Count == 0);
        }

        public static void Bind(Player player, ulong id, bool local)
        {
            if (!player) throw new System.ArgumentNullException(nameof(player));
            if (LookupPlayer(id) && LookupPlayer(id) != player)
                throw new System.InvalidOperationException("Player ID already assigned");
            if (local && LocalPlayer && LocalPlayer != player)
                throw new System.InvalidOperationException("Local player already assigned");
            Remove(player);
            players[id] = player;
            player.PlayerId = id;
            if (local) LocalPlayer = player;
        }

        internal static void Remove(Player player)
        {
            if (LookupPlayer(player.PlayerId) == player) players.Remove(player.PlayerId);
            if (LocalPlayer == player) LocalPlayer = null;
        }
    }
}
