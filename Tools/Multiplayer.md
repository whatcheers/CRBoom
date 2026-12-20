# CRBoom multiplayer build & verification

The [Windows build](../Build/NetworkProbe/CRBoom.exe) starts in single player. Press Escape and choose **MULTIPLAYER** for the server browser (or **PLAYERS & SESSION** once connected). The shipped game (`Build/CRBoom`, packaged by `CRBoom.iss`) has the same multiplayer plus the furnished rooms. The two builds cannot join each other.

Shared gameplay replication is active for players, rally cars, structural destruction, physical debris, city props/trees, weapons (rockets and sticky charges), Summit artillery, late joining, disconnect cleanup, host city restart, and multiplayer HUD/markers. Opening the Escape menu during multiplayer leaves simulation time and audio unpaused.

## Server browser

[ServerBrowser.cs](../Assets/Scripts/Networking/UI/ServerBrowser.cs) lists local network hosts and Steam lobbies together, and greys out full games and other game versions. The host and join-by-address controls are behind **HOST, OR JOIN BY ADDRESS**.

- LAN: [LanDiscovery.cs](../Assets/Scripts/Networking/Core/LanDiscovery.cs) broadcasts a question and each LAN host answers the sender. Ping is measured from that answer and includes a frame or two on each side.
- Ports: a host uses UDP `7777` for the game and `7778` for discovery. If either is taken, such as by another host on the same PC, it moves to `7779/7780`, `7781/7782`, then `7783/7784`. The session status shows the port. Join by address takes `ip` or `ip:port`.
- Steam: lobbies tagged `crboom=1`, plus friends' lobbies. Needs a Steam App ID, and the Steam controls stay hidden without one. Hosts choose Everyone, Friends only (default) or Invite only. No ping is shown. Not yet tested against live Steam.
- Command line: `-crName "<name>"` names a hosted game, `-crBrowse` opens the browser at start, `-crBrowseJoin` joins the first open game it finds.

## Rebuild

Run from the Unity project directory with the editor closed:

```powershell
$editor = 'C:/Program Files/Unity/Hub/Editor/6000.6.12f1/Editor/Unity.exe'
& $editor -batchmode -nographics -quit -projectPath . -executeMethod CedarRally.EditorTools.NetworkBuild.BuildProbe -logFile Library/network-build.log
```

Set `CRNET_OUT` to build to another folder, such as while a copy of the game is running.

[BuildProbe](../Assets/Editor/NetworkBuild.cs) runs input, world state, and connection approval checks before building reduced downtown into `Build/NetworkProbe/CRBoom.exe`. Check [network-build.log](../Library/network-build.log) for `CRNET preflight checks passed`, `CRNET validated 2 reserve car spawns, eight cars total`, `CRNET manifest 54742 elements`, and `CRNET build result Succeeded`. The [car generator](../Assets/Editor/CarSceneSetup.cs) has eight paint and spawn slots; for an existing six-car scene, [NetworkCarSpawns](../Assets/Editor/NetworkCarSpawns.cs) validates road clearance and adds two cloned cars to the build copy without saving changes to the source scene.

## Verification scripts

Set `CRNET_BUILD=CRBoom` to test the shipped build instead (`-Build` for Test-TwoHosts). All scripts run from `cr-destruction/unity` against `Build/NetworkProbe/CRBoom.exe`, write per-process logs under `Build/NetworkProbe/Logs-*/`, and clean up their own processes:

| Script | What it verifies | Latest result |
|---|---|---|
| [Test-LanProbe.ps1](Test-LanProbe.ps1) `-Clients 7` | Host + 7 loopback clients connect and pass approval checks | PASS (0 exceptions) |
| [Test-ServerBrowser.ps1](Test-ServerBrowser.ps1) | Host is found by name and joined through the browser; a third copy sees it full and stays out | PASS |
| [Test-TwoHosts.ps1](Test-TwoHosts.ps1) | Two hosts on one PC take different ports, both are listed, and a client joins the second. Safe while another game is hosted | PASS |
| [Test-Gameplay.ps1](Test-Gameplay.ps1) | Host, driver, and observer confirm player movement, world destruction application/verification, rally car driving (~2.05 m), and exit | PASS (16 s, 0 exceptions) |
| [Test-Combat.ps1](Test-Combat.ps1) | Sticky charge placement/detonation, rocket fire + reload rejection, both blasts, Summit artillery shell + impact, reload completion, and world checksum match (rev 134) | PASS (25 s, 0 exceptions) |
| [Test-LateJoinAndRestart.ps1](Test-LateJoinAndRestart.ps1) | Late joiner restores damaged building/piece, broken city prop, armed charge, and occupied car from compressed snapshot; disconnect releases car seat and removes armed charge; host restarts city (`epoch=1`) | PASS (0 exceptions) |
| [Test-LargeWorld.ps1](Test-LargeWorld.ps1) | Summit strike, then a late joiner restores the destroyed city without repairs | PASS (8777 records, 284011-byte snapshot) |
| [Test-Stress8.ps1](Test-Stress8.ps1) | Host + 7 concurrent clients move (`1.07–1.32 m`), apply destruction, match checksums (rev 32), and emit `CRNET stats` metrics | PASS (20 s, 0 exceptions) |
| [Test-WorldReplay.ps1](Test-WorldReplay.ps1) | Offline synthetic world replay across 7 peers and 16 latency/loss combinations ([results.csv](../Library/WorldReplay/results.csv)) | PASS (112/112) |

### Observed 8-player loopback metrics (headless `-nographics`)

From `Test-Stress8.ps1` (`CRNET stats`):
- Host (8 players): steady-state `avgMs=2.6–3.2 ms`, `maxMs=6.6–37.9 ms`, `worldCount=5`, `worldRev=32`.
- Client 7 (8 players): steady-state `avgMs=2.1–2.7 ms`, `maxMs=6.6–14.8 ms`, `worldCount=5`, `worldRev=32` (initial scene load spike ~5.3 s).

### Single-player regression checks

Run via Unity batchmode `-executeMethod` (all exited `0`):
- `RocketJumpCheck.Run`: PASS
- `CedarRally.EditorTools.RbrPhysicsVerifier.RunBatch`: 5/5 PASS + control checks PASS
- `CedarRally.EditorTests.PlayerCommandChecks.Run`: PASS
- `CedarRally.EditorTools.WorldStateCheck.Run`: PASS

## Manual LAN and Steam testing

For LAN testing on separate machines, copy `Build/NetworkProbe/` to both computers. Select **Host LAN** on one and pick it in the server browser on the other (UDP `7777` and `7778`), or enter its IPv4 address under **Join LAN**. Command-line equivalents are `-crHost -crLimit 8` and `-crJoin <host-ip>`.

For Steam testing, use two Steam clients signed in to different accounts with access to the same game. Launch through Steam or supply `-crAppId`. Select **Host Steam**, then **Invite friends**, and accept on the second computer (also test lobby code joining and cold start via `+connect_lobby`). The [lobby manager](../Assets/Scripts/Networking/Core/SteamLobbyManager.cs) handles lobby creation/joining and invitations.

## Remaining items

- **Two-machine Steam relay verification**: requires two separate PCs/Steam accounts; loopback tests do not prove Steam relay connectivity.
- **Two-PC LAN check with the shipped installer**: tests so far ran several copies on one PC.
- **Diagnostic harness**: [NetworkTestHarness.cs](../Assets/Scripts/Networking/Diagnostics/NetworkTestHarness.cs) is inactive unless `-crLateJoinExercise` or `-crStressExercise` is passed on the command line.

The [build manifest](../Library/CityManifest.json) indexes authored buildings, graphs, pieces, vehicles, and source records for vegetation and street furniture. The [world journal](../Assets/Scripts/Networking/World/WorldState.cs) retains bounded revision history and repairs out-of-sync peers with a fresh [snapshot](../Assets/Scripts/Networking/World/WorldSnapshot.cs).
