# CRBoom

A physics-driven destruction sandbox, competitive shooter, and story campaign set in a real-scale 3D downtown Cedar Rapids, Iowa, built in Unity.

**Version: Alpha 1.1** (Windows 64-bit)

Every downtown building can be blown apart — complete with clear windows, furnished interior rooms, skywalks, and detailed local landmarks including the Alliant Tower, Quaker Oats, Cedar Crossing Casino, Mercy Medical Center, and the Federal Courthouse, which you can walk through on all eight floors. Get around on foot with rocket jumping and wall climbing, drive eight rally cars powered by *Richard Burns Rally* NGP handling physics, place sticky charges, or fire the Mount Trashmore howitzer. Play solo through the story campaign, face off against an AI rival or up to eight players on LAN, or take on the standalone CamBot boss mode.

## Game Modes

- **Free Play** — Explore downtown on foot or by rally car, demolish buildings and skywalks, rocket jump, spawn a solo airborne practice bot (`G`), or fast-travel (`M`) to the Mount Trashmore howitzer.
- **Campaign (*CamBot V3*)** — Six-chapter solo story across downtown Cedar Rapids, from City Hall and the Penford plant through Quaker Oats, Czech Village, Greene Square, Mount Trashmore, and the finale. Mission progress is saved automatically.
- **5-Minute Match (Solo & LAN Multiplayer)** — Competitive shooter against an AI rival developer (Easy / Normal / Hard) in solo play, or up to eight players over a local network. Score points for rocket/charge kills (`100`), mid-air rocket hits (`150`), 18 m+ fall kills (`150`), collapsing buildings onto opponents (`200`), and roadkills (`100`), multiplied up to `x5` by capturing rooftop beacons. Solo play also tracks airborne trick runs.
- **CamBot Mode** — Solo survival encounter against an 87-meter giant camera robot marching through downtown toward the Tree of Five Seasons.

## Controls

### On Foot & Combat

| Input | Action |
|---|---|
| `WASD` / Mouse / `Space` | Move, look, jump |
| `Shift` | Sprint, stronger air/tumble steering, faster climbing |
| `1` / `2` / Mouse Wheel | Select rocket launcher or sticky charges |
| `Left Click` | Fire rocket or place sticky charge |
| `Hold Right Click` | Aim rocket launcher |
| `F` | Detonate placed charges |
| `3` | Holster or draw weapon |
| `Hold W + Space` (holstered) | Climb walls and mantle onto ledges |
| `T` (in air) | Go limp into a ragdoll tumble (`WASD` to steer/spin) |
| `E` | Enter/exit rally car or Mount Trashmore howitzer |
| `M` | Map, fast travel, or reshow campaign objective |
| `G` | Toggle solo free-play practice bot |

### Driving

| Input | Action |
|---|---|
| `WASD` / `Space` / `Shift` | Drive, brake, handbrake (ram walls at ~25 km/h+ to smash through) |
| `R` | Flip car upright |
| `C` | Cycle five camera views |
| `Q` / `V` / `B` | Look left, right, or back |
| `X` / `Z` / `N` | Shift up/down (semi-auto or sequential) and neutral |

### Camera, HUD & General

| Input | Action |
|---|---|
| `Tab` | Toggle free-fly camera (outside matches/campaign, or anywhere with dev tools on); `Right Click + WASD / Q / E / Shift` to fly, `R` to reset city |
| `F9` | Show or hide HUD |
| `F8` | Toggle developer tools (marker wheel, free-fly, and `F7` campaign act skip) |
| `.` | Skip to next music track |
| `Esc` | Pause menu, multiplayer, settings, and game modes |

## Playing on Windows (No Unity Required)

The standalone installer (`CRBoom-Alpha-1.1-Setup.exe`) is not hosted in this repository. If you have a copy:

- Requires **64-bit Windows** and at least **5 GB** of free disk space.
- Windows SmartScreen may show an unknown publisher warning because the installer is unsigned.
- To update, run a newer installer over the existing installation. To uninstall, use **Windows Settings > Installed apps**.

### LAN Multiplayer

Up to eight players on the same local network (same game version required):

1. Press `Esc` and open **MULTIPLAYER**.
2. To host, open **HOST, OR JOIN BY ADDRESS** and select **Host LAN**. Allow CRBoom through Windows Firewall if prompted.
3. To join, double-click a listed host in the browser or enter its IP address.

Internet/WAN play is not yet supported. See [Tools/Multiplayer.md](Tools/Multiplayer.md) for ports, server browser behavior, and automated test scripts.

## Building from Source

### Prerequisites

- **Git LFS** (install before cloning — the repository stores large binary assets)
- **Unity `6000.6.12f1`** via Unity Hub
- **Inno Setup 7** (`ISCC.exe`), optional, to package the Windows installer

### Editor & Standalone Build

1. In Unity Hub, add this folder (`cr-destruction/unity`) and open it.
2. Open `Assets/DowntownWalk/DowntownWalk.unity` and press Play.
3. To build the Windows player, run **Alliant Tower > Build Windows Game** (writes to `Build/CRBoom/`).
4. To package the installer, run `ISCC.exe CRBoom.iss` from this folder (writes `Release/CRBoom-Alpha-1.1-Setup.exe`). Pass `/DBuildDir=Build\CRBoomAlpha11` to package from an alternate build directory.

The scene the built game uses, `Assets/Generated/Reduced/DowntownWalk.unity`, is not in the repository. **Build Windows Game** makes it. Before a headless network build on a fresh copy, make it with **Alliant Tower > Generate Reduced Downtown Scene**.

For headless network builds and loopback verification, see [Tools/Multiplayer.md](Tools/Multiplayer.md).

## Credits & Licenses

- **Map data** (building outlines, streets, and river): OpenStreetMap contributors (ODbL)
- **Rally physics**: NGP physics mod for *Richard Burns Rally* (`Assets/CarPhysics`)
- **UI typeface**: Barlow Condensed — SIL Open Font License ([BarlowCondensed-OFL.txt](Assets/Resources/UI/BarlowCondensed-OFL.txt))
- **Sound effects**: [Assets/Resources/Sounds/CREDITS.md](Assets/Resources/Sounds/CREDITS.md)
- **Music**: [Assets/Resources/Music/CREDITS.md](Assets/Resources/Music/CREDITS.md)
- **Weapon models**: [Assets/Resources/Weapons/CREDITS.md](Assets/Resources/Weapons/CREDITS.md)
- **Legacy avatar assets**: Microsoft Rocketbox ([Assets/Player/LICENSE.md](Assets/Player/LICENSE.md))
