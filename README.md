# CRBoom

Downtown Cedar Rapids in Unity, with buildings you can blow up. It started as a demo of one breakable building, the Alliant Tower.

**Version: Alpha .01.** You can walk around downtown, get in and out of six rally cars, and blow up the buildings.

## Play without Unity
Run [CRBoom-Setup.exe](Release/CRBoom-Setup.exe) on 64-bit Windows with at least 3 GB free. Windows may show an unknown publisher warning because the installer is unsigned. Launch CRBoom from the Start menu or the optional desktop shortcut. Remove it from Windows Settings under Installed apps. The older ZIP contains the one-car demo.

In Unity, **Alliant Tower > Build Windows Game** writes `Build/CRBoom/`. From this project folder, run `ISCC.exe CRBoom.iss` with Inno Setup 7 to package the whole build. Share the single `Release/CRBoom-Setup.exe` file.

| Input | Does |
|---|---|
| On foot: mouse, WASD, Shift, Space | Look, walk, run, jump |
| E | Get in the car next to you, or out of it. Getting out at speed throws you |
| Tab | Switch to the flying camera and back |
| 1, 2 or mouse wheel | Rocket launcher, sticky charges |
| Left click | Fire a rocket at the crosshair (at the mouse while flying), or stick a charge on a building |
| Hold right mouse, on foot | Take aim with the launcher |
| F | Set off the charges. Stand back |
| Esc | Menu: resume, restart, quit, volume |
| Driving: WASD, Space, Shift, R | Drive, brake, handbrake, flip the car upright. Hit a wall at about 25 km/h or more to go through it |
| Driving: C, Q/V, B | Cycle five views, look left/right, look back |
| Driving: X/Z, N | Shift up/down in semi-auto or sequential mode, select neutral |
| Flying: hold right mouse, WASD, Q/E, Shift, R | Look, move, down/up, faster, restart the city |

## Mount Trashmore howitzer

Press **M** and select **Mount Trashmore** on foot. Press **E** at the gun to take the sight. Move the mouse to aim and use the predicted impact marker to line up the shot. Right-click to zoom and left-click to fire. The sight stays on the summit through impact. Press **R** to start a ten-second reload. Ammunition is unlimited. Press **E** to step away.

## The cars
- `Assets/CarPhysics`: the cars' handling data, taken from the NGP physics mod for Richard Burns Rally.
- `Assets/Impreza555`: the rally car model and its six paint jobs.

Large files use Git LFS: install it before cloning.

## Original tower demo
1. Install Unity Hub, sign in, and add editor **6000.6.12f1** (another Unity 6 version should offer to convert the project).
2. In Hub: Add > Add project from disk > this `unity` folder. Open it.
3. Menu: **Alliant Tower > Generate Demo Scene**. It writes `Assets/Generated/`, and replaces it each time you run it.
4. Press Play.

| Input | Does |
|---|---|
| Left click | Stick a charge on the building |
| F or Space | Detonate, in the order placed |
| Right mouse + move | Look |
| WASD, Q/E, Shift | Fly, down/up, faster |
| R | Reset |

One charge between columns only makes a hole. Two on the river face, about 14 m apart near the middle of the wall, bring down a section. Cut all eight columns on a floor to drop everything above.

## How it works
- `TowerLayout` lists all 837 pieces and what each rests on. `TowerGenerator` (editor) turns the list into a scene.
- `Piece` has health and `Break()`. It gets a Rigidbody only when it breaks.
- `SupportSolver` floods support up from the ground. `StructureGraph` runs it after breaks and drops what is no longer held, floor by floor.
- A slab needs both of its columns (`minSupport` 2). Set it to 1 for a plain "any path to the ground" rule, where far more stays up.
- `FloorMesh` draws each untouched floor as one mesh and splits it on the first break. Remove the component and the collapse is unchanged.
- `DebrisManager` freezes sleeping debris and removes the oldest past 300. Wall fragments have their own cap of 500.

## Sound
`GameAudio` starts itself and plays clips from `Assets/Resources/Sounds`; a missing clip is silent. Farther sounds are quieter, duller and later. `CarAudio` handles the car. All recordings are CC0: see [the credits](Assets/Resources/Sounds/CREDITS.md).

## The player
- `Player` decides whether he is on foot, in a car or knocked down, and which camera runs. `PlayerWalk` moves and animates him, `PlayerCamera` looks over his shoulder, `PlayerRagdoll` handles falling.
- Blasts, cars, fast rubble and falls of about 4 m make him go limp. Once he lies still he stands up at the nearest clear spot. He cannot die.
- The man is Male_Adult_20 from the [Microsoft Rocketbox](https://github.com/microsoft/Microsoft-Rocketbox) library, with its animations: [MIT license](Assets/Player/LICENSE.md).
- Handy fields: `walkSpeed`, `runSpeed` and `jumpSpeed` on `PlayerWalk`; `distance`, `shoulder` and `lookSpeed` on `PlayerCamera`.

## Weapons
- `Weapons` adds itself to the player and handles choosing, aiming, firing and reloading. `LauncherPose` puts the launcher on his shoulder and his hands on the grips, on top of the walk animation.
- `Rocket` flies straight and sets off an `Explosive` where it hits. A building starts splitting when a rocket is fired at it, or once you take aim at it with the right mouse button. The largest landmarks take up to about 7 seconds to split, and the hole appears when that is done.
- Blasts throw cars, from charges too.
- **Tools > Cedar Rally > Set Up Weapons** makes the prefabs in `Assets/Resources/Weapons` from the model: see [the credits](Assets/Resources/Weapons/CREDITS.md).

## Smashing through walls
`CarRam` (added by `RallyCar`) splits a building as the car heads for it, then breaks what is in the way just before contact. Walls give way from 22 km/h straight on and cost some speed; a column takes about 52 km/h, or several hits. Raised floors stop the car.

## Things to tune
| Where | Field | Effect |
|---|---|---|
| Explosive.cs | `radius`, `damage`, `pushSpeed` | Blast size, strength, throw of a charge |
| Rocket prefab | `radius`, `damage`, `pushSpeed`, `startSpeed`, `topSpeed` | The same for rockets, and how fast they fly |
| Weapons.cs | `reloadSeconds` | Time between rockets |
| Explosive.cs | `CarPush` | How hard blasts throw cars |
| Alliant Tower object | `delayPerFloor` | Speed of the collapse wave. Near 0, a full collapse hits the debris cap at once and pieces vanish in mid-air |
| Debris Manager object | `maxDebris`, `maxFragments` | Debris caps |
| BreakableWall.cs | `FragmentHealth` | Higher means smaller holes |
| Piece.cs | `CrushPerMomentum` | How hard falling debris hits |
| TowerGenerator.cs | `Health()` | Toughness by piece type |

## What is real and what is a guess
The outline, the heights and the two brick cores come from the lidar-based model in `../../alliant-tower`. How the 21 floors split up, the columns and the slabs are made up for the demo. The Alliant Energy sign is not modelled.

## Downtown scene
Open `Assets/DowntownWalk/DowntownWalk.unity` and press Play. Same controls. The Alliant Tower, all 473 plain buildings the 22 skywalks and the 16 detailed landmarks (Quaker Oats, Veterans Memorial, the courthouse and so on) break. River bridges, streets and trees do not.

You start on foot by one of six parked cars. **Build Downtown Scene** removes the player and the cars; put them back with **Tools > Cedar Rally > Add Cars And Player**. Without `Assets/CarPhysics` it adds only the player. It uses the Impreza model if the project has it, and plain box cars if not.

### Breakable city buildings
- A building stays one solid model until a charge is placed on or near it. `BuildingCutter` then splits it into walls, slabs and columns on a background thread, and `BreakableBuilding` swaps the pieces in.
- The cut uses the model's own triangles and texture coordinates, so new facade images show up on the rubble with no extra work. After a new FBX export, run **Build Downtown Scene** again.
- `BreakableWall`: a wall that is hit hard becomes up to 24 fragments in one mesh, one bone each.
- Falling debris damages what it lands on (`crushing` on the building's `StructureGraph`), neighbours included: a heavy piece hitting a solid building splits it (two at a time) and breaks it where it was hit.
- A building with one side blown out falls toward that side. `leanPerMetre` on the `StructureGraph` sets how strongly; 0 is straight down.
- In this scene the Alliant Tower follows the same rules: its panels chip, its debris crushes, and it leans. `crushResistance` (8) keeps its heavy floors from bringing everything down after one charge. The demo scene keeps the original tower.
- `storeyFails` on a building: the share of one storey's columns that can go before that storey gives way with everything above it.
- `Skywalk` falls in sections when most of the wall and floor holding one end is gone, or when hit directly.
- The city model keeps the windows of plain buildings inside the detailed buildings' meshes. The scene builder gives each building its own, saved in `Assets/Generated/Downtown/Meshes.asset`. `landmarks.json` (outlines from `downtown-walk/data/world.bin`) tells it which windows to leave alone.
- Landmarks are too detailed to cut directly. `Tools~/landmark_cores.py` works out a plain solid inside each one (`landmark_cores.json`). That solid is what gets cut, and the real surface is hung on its pieces. Quaker Oats is divided into 25 sections that break separately.
- The Quaker Oats conveyors (`landmark_bridges.json`) and the McGrath Amphitheatre canopy fall like skywalks.
- After a new FBX export that changes a landmark: Build Downtown Scene, run `landmark_cores.py`, then Build Downtown Scene again.
- Known flaw: the open ground floor of the HR Green building fills in with plain wall once the building is split.
- River View Condos is in the city model twice, once inside the Ground Transportation Center. The inner copy is switched off.

- **Alliant Tower > Build Downtown Scene** rebuilds it from scratch and replaces any hand edits to that scene. It copies the tower, camera and debris objects from `Assets/Generated/AlliantTowerDemo.unity`.
- The city sits at Y rotation 180. `DowntownWalk/README.md` says 0, but the FBX imports facing south.
- The sun is 1.05, not the 3.3 in that README, which is a three.js value.
- The model's own tower is still there, switched off, under the "Alliant Tower" object.
- The Blender file is in `Assets/DowntownWalk/Source~`. Unity ignores folders ending in `~`; without Blender installed it could not import the file.

## Rally controls

Edit `Assets/CarPhysics/Resources/RbrControls.asset` in Unity before building. A profile assigned directly to a RallyCar takes priority. Automatic shifting and auto-clutch are enabled by default. ABS, traction control and stability control start off. Enable Override Car Setup to replace the imported differential settings and left-foot braking threshold.

In sequential mode, downshift from first at a stop to reverse. In H-pattern mode, use numpad 0 for reverse and 1 through 6 for forward gears. Hold Left Ctrl to disengage a manual clutch. Separate pedal axes must exist in Unity's Input Manager. Clutch reads 0 fully depressed and 1 released.

Wheel integrations can read RallyCar.ForceFeedback (signed, normalized) or SteeringRackTorqueNm. Hardware output requires a device driver integration.

### Summit performance checks

Run the Windows player with `-summitTest -logFile summit.log` from a writable capture directory. Use a graphics-enabled player with continuous rendering for FPS measurements. Batch mode is useful for checking game logic, but it skips normal frame rendering. The test writes arrival, sight and blast PNGs to the working directory. Use separate folders to preserve each run.

- Add `-summitQuaker` to aim at the tallest Quaker section and `-summitWide` to keep the wide sight.
- Add `-summitFull` for three rounds and two minutes of recovery. Add `-summitNoCapture` for timing without screenshots.
- Inspect `SUMMIT PERF` by phase. A successful process exit checks gameplay, while timing misses are reported independently. Use the full run for aftermath statistics.

The mounted gun limits active structural and fragment bodies to 96 and 48 respectively, with overflow using ballistic motion. Each shot selects at most one intact building within 64 m for detailed destruction. Distant landmarks tip in textured sections. The shared atmospheric field uses 48 m horizontal cells and 24 m vertical cells, advances four times per second and fades out 120 seconds after the last shot.
On displays taller than 1440 pixels, the wide mounted view renders at 1440p and upscales behind the native UI. Zoom and dismount restore native rendering. The benchmark uncaps VSync for the test process only.
