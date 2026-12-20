using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace CedarRally
{
    public sealed class SteamLobbyManager : MonoBehaviour
    {
        public enum Visibility { Public, Friends, Invite }
        public struct Listing { public ulong id; public string name, build; public int players, limit; public bool friend; }
        Lobby? current;
        bool initialized;
        uint activeApp, generation;
        public event Action<ulong> JoinRequested;
        public ulong LobbyId => current.HasValue ? (ulong)current.Value.Id : 0;
        public static ulong StartupLobbyId
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "+connect_lobby");
                return i >= 0 && i + 1 < args.Length && ulong.TryParse(args[i + 1], out var id) ? id : 0;
            }
        }

        public void Initialize(uint appId)
        {
            if (initialized)
            {
                if (appId != activeApp) throw new InvalidOperationException("Restart to change Steam App ID.");
                return;
            }
            // Dispatch on the Unity thread so callbacks can safely touch NGO.
            SteamClient.Init(appId, false);
            initialized = true;
            activeApp = appId;
            SteamFriends.OnGameLobbyJoinRequested += Requested;
            SteamNetworkingUtils.SendBufferSize = 4 * 1024 * 1024;                // a full buffer drops the connection
            SteamNetworkingUtils.InitRelayNetworkAccess();
        }

        void Requested(Lobby lobby, SteamId inviter) => JoinRequested?.Invoke(lobby.Id);
        void Update() { if (initialized) SteamClient.RunCallbacks(); }

        public async Task<SteamTransport> HostAsync(uint appId, string name, int limit, Visibility visibility, string build)
        {
            Initialize(appId);
            Leave();
            uint attempt = generation;
            var lobby = Adopt(await SteamMatchmaking.CreateLobbyAsync(Mathf.Clamp(limit, 2, 8)), attempt);
            if (!(visibility == Visibility.Public ? lobby.SetPublic() : visibility == Visibility.Friends ? lobby.SetFriendsOnly() : lobby.SetPrivate()) ||
                !lobby.SetData("name", name ?? "CRBoom") ||
                !lobby.SetData("crboom", "1") || !lobby.SetData("crboom-build", build) ||
                !lobby.SetData("crboom-host", ((ulong)SteamClient.SteamId).ToString()) ||
                !lobby.SetJoinable(true))
            {
                Leave();
                throw new InvalidOperationException("Steam could not configure the lobby.");
            }
            return Configure(lobby);
        }

        /// <summary>Public lobbies, plus the ones friends are in, which Steam leaves out of the public list.</summary>
        public async Task<List<Listing>> FindAsync(uint appId)
        {
            Initialize(appId);
            var found = new Dictionary<ulong, Listing>();
            void Take(Lobby lobby, bool friend)
            {
                if (lobby.GetData("crboom") != "1") return;
                found[lobby.Id] = new Listing { id = lobby.Id, name = lobby.GetData("name"), build = lobby.GetData("crboom-build"),
                    players = lobby.MemberCount, limit = lobby.MaxMembers, friend = friend };
            }
            var open = await SteamMatchmaking.LobbyList.WithKeyValue("crboom", "1").FilterDistanceWorldwide().WithMaxResults(50).RequestAsync();
            if (!this || !initialized) return new List<Listing>();
            foreach (var lobby in open ?? Array.Empty<Lobby>()) Take(lobby, false);
            foreach (var friend in SteamFriends.GetFriends())
            {
                if (!friend.IsPlayingThisGame || friend.GameInfo?.Lobby is not Lobby lobby) continue;
                Take(lobby, true);
                lobby.Refresh();                                                  // details arrive later and show on the next search
            }
            return found.Values.ToList();
        }

        public async Task<SteamTransport> JoinAsync(uint appId, ulong lobbyId)
        {
            Initialize(appId);
            Leave();
            uint attempt = generation;
            var lobby = Adopt(await SteamMatchmaking.JoinLobbyAsync(lobbyId), attempt);
            if (lobby.GetData("crboom-host") != ((ulong)lobby.Owner.Id).ToString() ||
                lobby.IsOwnedBy(SteamClient.SteamId))
            {
                Leave();
                throw new InvalidOperationException("No active CRBoom host in this lobby.");
            }
            return Configure(lobby);
        }

        Lobby Adopt(Lobby? lobby, uint attempt)
        {
            if (attempt != generation)
            {
                if (initialized) lobby?.Leave();
                throw new OperationCanceledException();
            }
            current = lobby ?? throw new InvalidOperationException("Steam lobby unavailable. Check invitation and available slots.");
            return current.Value;
        }

        SteamTransport Configure(Lobby lobby)
        {
            var transport = GetComponent<SteamTransport>() ?? gameObject.AddComponent<SteamTransport>();
            transport.Host = lobby.Owner.Id;
            transport.Admit = id => current.HasValue && current.Value.Members.Any(member => (ulong)member.Id == id);
            return transport;
        }

        public void InviteFriends() { if (current.HasValue) SteamFriends.OpenGameInviteOverlay(current.Value.Id); }
        public void Leave()
        {
            ++generation;
            current?.Leave();
            current = null;
        }

        void OnDestroy()
        {
            if (!initialized) return;
            GetComponent<SteamTransport>()?.Shutdown();
            Leave();
            SteamFriends.OnGameLobbyJoinRequested -= Requested;
            SteamClient.Shutdown();
            initialized = false;
        }
    }
}
