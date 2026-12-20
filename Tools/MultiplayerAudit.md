# CRBoom Multiplayer Audit Handoff

Findings from code and log review of `cr-destruction/unity` on 2026-12-20 (no code changes made yet). See [Multiplayer.md](Multiplayer.md) for build and test commands.

> **Status, 2026-12-20 (later the same day):** all seven high-severity bugs and all eight medium issues below have code fixes, built into `Build/NetworkProbe`. All seven multiplayer scripts and the four regression checks pass. The text below describes the code *before* those fixes.
>
> - #4 was partly wrong: Netcode 2.14 sizes its LAN send queue dynamically. The real risks were repeated repair requests and Steam's fixed buffer.
> - #5 was fixed by putting the epoch in the channel names (`SessionManager.Channel`), not in each packet.
> - Also fixed: damage done before hosting or joining was never replicated. Starting a session from the menu now reloads the city.
> - #1: `R` does nothing during a session, by the user's choice. The host restarts from the session menu.
> - Tests now cover car charges, charge aim and large snapshots (`Test-LargeWorld.ps1`).
> - Not tested: two-machine Steam, client rocket jumps and knockdowns, pre-session damage reset, menu layout.
> - Eight cars are only added by builds that call `NetworkCarSpawns.Prepare`. `GameBuilder` does not.

## Status Snapshot

- **Build matches source:** `Build/NetworkProbe/CRBoom.exe` (`2026-12-20 06:38:01`) was built after the last C# edits (`06:36:30`). `Library/network-build.log` reports `CRNET preflight checks passed`, `CRNET validated 2 reserve car spawns, eight cars total`, `CRNET manifest 54742 elements`, and `CRNET build result Succeeded`.
- **Packaged binaries:** `Facepunch.Steamworks.Win64.dll`, `steam_api64.dll`, and `Unity.Netcode.Runtime.dll` are present in `Build/NetworkProbe`.
- **Recorded tests passed (0 exceptions):**
  - Latest 5 `Build/NetworkProbe/Logs-*` runs: `Test-LanProbe`, `Test-Gameplay`, `Test-Combat`, `Test-LateJoinAndRestart`, `Test-Stress8`.
  - Offline world replay: `Library/WorldReplay/results.csv` (`112/112` rows `True`).
  - Single-player regression logs: `RocketJumpCheck.Run`, `RbrPhysicsVerifier.RunBatch`, `PlayerCommandChecks.Run`, `WorldStateCheck.Run`.

## High-Severity Bugs

### 1. Host pressing `R` while flying breaks the session
- **Where:** `Assets/Scripts/ChargePlacer.cs:44-45`
- **Root cause:** `if (!SessionManager.IsReplica && !blocked && Flying && LocalPlayerInput.Restart) SceneManager.LoadScene(...)` runs directly on the host, bypassing `SessionManager.TriggerRestart()`. It destroys `Shared Downtown` (`StructuralReplication`, `NetworkPlayer`, `NetworkVehicle`, `NetworkWeapons`, `MultiplayerHUD`) while `NetworkManager` stays listening and never notifies clients.
- **Suggested fix:** Route through `SessionManager.TriggerRestart()` when `SessionManager.Online` (or block the hotkey online so only the Escape menu triggers restart).

### 2. Client weapon aiming mismatch & rocket switch race
- **Where:** `Assets/Scripts/ChargePlacer.cs:55-56`, `Assets/Scripts/Weapons.cs:134-152`, `Assets/Scripts/Networking/Combat/NetworkWeapons.cs:194-214`, `Assets/Scripts/PlayerCamera.cs:23`
- **Root cause:**
  - **In-car charges:** Client casts from `cam.ScreenPointToRay` (chase camera) and sends only `aim.direction`. Server casts from `view.Eye` (`Car.transform.position + Vector3.up * 1.47f`), so shots miss what was clicked or stick to the player's own car.
  - **On-foot parallax (charges & rockets):** Client casts from the over-the-shoulder camera (`0.5 m` right); server casts from avatar center (`player.Position + Vector3.up * height`).
  - **Rocket switch race:** Client plays recoil/sound/reload immediately in `Weapons.Fire`, while server silently drops `Op.Rocket` if it arrives before the unreliable `cr.move` packet selects `Weapon.Rockets` or before `LauncherPose` ramps `weight > 0.9f`.
- **Suggested fix:** Send a validated ray origin (bounded near the player/camera) + direction (or target point) for weapon requests. Either send weapon selection reliably or include the selected weapon on `Op.Rocket`/`Op.Charge`, and relax the server-side `LauncherPose` `Ready` gate for validated remote shots.

### 3. Skywalk (`Span`) index bug in `StructuralReplication.Apply`
- **Where:** `Assets/Scripts/Networking/World/StructuralReplication.cs:219-227`
- **Root cause:** When a `Span` section is missing from `objects`, `type == Building` is false so execution falls through to `map.graphs[i]` using a **skywalk** index `i` — causing `IndexOutOfRangeException`, `InvalidDataException`, or mutating an unrelated `StructureGraph`.
- **Suggested fix:** If `type == Span`, return `false` to retry until `ActionKind.Bridge`/`FarBridge` populates `objects` (and explicitly guard `type == Graph`).

### 4. Large world snapshots can overflow `UnityTransport`'s send queue
- **Where:** `Assets/Scripts/Networking/World/StructuralReplication.cs:273-288`, `Assets/Scripts/Networking/Core/SessionManager.cs:79-81`
- **Root cause:** `Snapshot()` sends every 1,050-byte `ReliableSequenced` chunk synchronously in one frame over default UTP queue limits. `Test-LateJoinAndRestart` only tested 285 bytes (6 records); heavy demolition / Summit strikes (>64 KB) can overflow the queue and trigger repeated `Repair()` storms.
- **Suggested fix:** Pace snapshot chunks across frames/ticks and/or raise UTP `MaxSendQueueSize` / `MaxPacketQueueSize`.

### 5. Post-restart stale packet lock-out (missing epoch tags)
- **Where:** `Assets/Scripts/Networking/Core/SessionGameplay.cs:65-78`, `Assets/Scripts/Networking/Players/NetworkPlayer.cs:284,309`, `Assets/Scripts/Networking/Vehicles/NetworkVehicle.cs:145,319`
- **Root cause:** `tick` resets to `0` on host city restart, and packets carry no `epoch`. One stale in-flight epoch-0 packet arriving after reload sets `received`/`LastSnapshot` high and causes clients to drop epoch-1 snapshots until the counter catches up.
- **Suggested fix:** Stamp `epoch` onto `cr.people`, `cr.car.state`, `cr.move`, `cr.car.input`, `cr.world`, and `cr.combat.1` and discard mismatched epochs.

### 6. Local client ragdoll & rocket-jump conflicts
- **Where:** `Assets/Scripts/PlayerRagdoll.cs:217-234`, `Assets/Scripts/Networking/Players/NetworkPlayer.cs:326-338`, `Assets/Scripts/Explosive.cs:35`, `Assets/Scripts/PlayerWalk.cs:117-121`
- **Root cause:** `Player.Instance` on a client has `Replica == false`, so `PlayerRagdoll.FixedUpdate` still runs `LookForHits()` and `GetUp()` locally — allowing unauthoritative self-knockdowns and fighting the server's knockdown state (replaying knockdown audio on re-knock). Rocket-jumps only execute on the server, and `PlayerWalk.Correct` ignores server velocity below `2 m` drift.
- **Suggested fix:** Gate `LookForHits()` and `GetUp()` with `!SessionManager.IsReplica`, and replicate rocket-jump impulses or apply server velocity on large upward impulses.

### 7. Steam lobby join race condition (untested on two PCs)
- **Where:** `Assets/Scripts/Networking/Core/SteamLobbyManager.cs:61-88`, `Assets/Scripts/Networking/Core/SteamTransport.cs:40-49`
- **Root cause:** Joining clients immediately call `ConnectRelay(Host)` after `JoinLobbyAsync`. If the relay connection arrives before Steam delivers `LobbyChatUpdate_t`, `Admit(id)` returns `false` and `OnConnecting` closes the connection immediately with no retry.
- **Suggested fix:** Retry `ConnectRelay` briefly on the client and/or defer/refresh lobby membership validation on the host before rejecting.

## Medium / Polish Issues

- **Client HUD destruction stats stay `0` / `100%`:** `Assets/Scripts/GameHUD.cs:335-362` reads `DebrisManager.Count`, `StructureGraph.TotalBrokenPieces`, `DamagedBuildings`, and `g.Standing`, which `Piece.ApplyReplica` never updates.
- **Kinematic velocity write on clients:** `Assets/Scripts/Player.cs:178-190` writes `body.linearVelocity = speed` on out-of-bounds cars without checking `!body.isKinematic`.
- **Late-join wall shatter seed mismatch (non-`Cut` walls):** When `ActionKind.Shatter` overwrites `ActionKind.Loose` in `WorldState`, late joiners see `piece.IsBroken == false` (`Assets/Scripts/Networking/World/StructuralReplication.cs:237-240`) and `Assets/Scripts/BreakableWall.cs:96` hashes the original position instead of `c.position`.
- **`SessionManager.Active` omits `changing`:** `Assets/Scripts/Networking/Core/SessionManager.cs:19` allows `Connect` while `Reload(false)` is running.
- **Rejected joins reload the entire scene:** `BeginSession()` sets `initialized = true` before connection approval finishes (`Assets/Scripts/Networking/Core/SessionManager.cs:112`, `Assets/Scripts/Networking/Core/SessionGameplay.cs:55-63`).
- **Missing null check on travel response:** `Assets/Scripts/Networking/UI/MultiplayerHUD.cs:73-75` dereferences `Player.Instance` without checking for null.
- **Offline menu clipping:** `Assets/Scripts/Networking/Core/SessionManager.cs:155-197` renders ~394 px of controls inside a 410 px `GUILayout` area; a multi-line `status` error clips `"Join Steam"`.
- **Build promotion trap:** `Assets/Editor/NetworkBuild.cs:31` only runs `NetworkCarSpawns.EnsureEight` when the output path ends in `NetworkProbe/CRBoom.exe`; promoting to `Build/CRBoom/CRBoom.exe` would silently drop back to 6 cars.

## Test-Coverage Blind Spots

- `Test-Gameplay.ps1`, `Test-Combat.ps1`, and `Test-LateJoinAndRestart.ps1` bypass client `cr.use` (host calls `UseCar()` / `SetSeat()` directly) and client `ChargePlacer.Process` / `Weapons.Fire` (calling `NetworkWeapons.Request` directly).
- `Test-Combat.ps1` (`Tools/Test-Combat.ps1:20-45`) never asserts `CRNET world verified` even though `Tools/Multiplayer.md:27` cites checksum verification.
- No live test covers large snapshots (>64 KB, e.g., after a Summit strike), in-car charge aiming, rocket-jumping as a client, host `R` while flying, or two-machine Steam relay connectivity.
