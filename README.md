# CRBoom

Downtown Cedar Rapids in Unity, with buildings you can blow up. It started as a demo of one breakable building, the Alliant Tower.

**Version: Alpha .01.** You can walk around downtown, get in and out of eight rally cars, and blow up the buildings, alone or with up to eight players on a local network.

## Play without Unity
The installer is not hosted here. If you have been given `CRBoom-Setup.exe`, run it on 64-bit Windows with at least 5 GB free. Windows may show an unknown publisher warning because the installer is unsigned. Launch CRBoom from the Start menu or the optional desktop shortcut. To update, run a newer CRBoom-Setup.exe over the old version. Remove it from Windows Settings under Installed apps. The older ZIP in `Release/` contains the one-car demo.

In Unity, **Alliant Tower > Build Windows Game** writes `Build/CRBoom/`. From this project folder, run `ISCC.exe CRBoom.iss` with Inno Setup 7 to package the whole build. Share the single `Release/CRBoom-Setup.exe` file.

| Input | Does |
|---|---|
| On foot: mouse, WASD, Space | Look, run, jump |
| Shift | Boost: 9.5 m/s instead of 6 on foot, more push in the air and while limp, faster up a wall |
| 3 | Holster or draw your weapon on foot |
| Hold W + Space while holstered | Face a wall to climb. Keep holding to pull yourself onto a clear ledge. Release to drop. |
| WASD in the air | Steer relative to the camera. Release to coast. Land on your feet from any height, including after rocket jumps. |
| T in the air | Go limp until you land and settle. Use WASD to steer and spin during the tumble, including when a blast launches you. |
| 1, then Space + left click | Rocket jump. Aim at your feet for height or just behind you to launch forward. Steer with WASD in the air. |
| E | Get in the car next to you, or out of it. Getting out at speed throws you. Players in a car can be seen at their seats through the glass |
| Tab | Switch to the flying camera and back. Playing alone with the dev tools on (F8), this also works in matches and the campaign |
| F9 | Show or hide the HUD |
| F8 | Developer tools on or off: marker wheel, pins, flying in matches and the campaign |
| 1, 2 or mouse wheel | Rocket launcher, sticky charges (selected at spawn) |
| Left click | Fire a rocket at the crosshair (at the mouse while flying), or stick a charge on a building |
| Hold right mouse, on foot | Take aim with the launcher |
| F | Set off the charges. Stand back |
| G | Playing alone: add or remove a practice bot that keeps throwing itself into the air. Rocket hits on it in mid-air are counted |
| Esc | Menu: resume, restart, quit, volume |
| Driving: WASD, Space, Shift, R | Drive, brake, handbrake, flip the car upright. Hit a wall at about 25 km/h or more to go through it |
| Driving: C, Q/V, B | Cycle five views, look left/right, look back |
| Driving: X/Z, N | Shift up/down in semi-auto or sequential mode, select neutral |
| Flying: hold right mouse, WASD, Q/E, Shift, R | Look, move, down/up, faster, restart the city (R only outside matches and the campaign) |

## Multiplayer

Up to eight players on the same network. Press **Esc** and choose **MULTIPLAYER** to see the games being hosted, and double-click one to join. To host, choose **HOST, OR JOIN BY ADDRESS**, then **Host LAN**. Allow CRBoom through Windows Firewall when asked. Everyone needs the same version of the game. Playing over the internet is not supported yet. Details are in [Tools/Multiplayer.md](Tools/Multiplayer.md).

## The game: a five-minute shooter

The city is free to play in until Enter starts a match. Online, the host starts it. Most points after five minutes wins, and Enter plays again in the same city, holes and all. Pause menu > New game gives a fresh one.

- Everyone has 100 health. It comes back after six seconds without a hit.
- A near miss shoves you, a close one knocks you down, and a direct hit nearly kills. Your own blasts throw you but never hurt you. Cover takes most of a blast.
- Dead means 3.5 s out, then back on an open street 45 m or more from the others, safe for 2 s.
- Flying, fast travel and the howitzer are off during a match.

| Kill | Points |
|---|---|
| Rocket or charge | 100 |
| Hit out of the air: one rocket, whatever their health | 150 |
| Made them fall 18 m or more | 150 |
| Buried by a building you hit | 200 |
| Run over | 100 |

**Multipliers.** Six gold beams stand on downtown roofs. Each one you reach raises everything you score by one, up to x5. Dying loses them all. One that is taken, or whose roof is blown up, comes back after 30 s on a different roof.

**Coming back.** For 2 s after you return nothing hurts you or knocks you about, and the same goes for everyone else.

**The end.** The view pulls back over the damage for 15 s. Mouse looks, wheel zooms, WASD moves, Space goes back down, Enter starts the next match.

### The rival developer

Iowa's most ambitious urban renewal project has a competitor. Alone, you play against one rival developer in a black jacket, run by the computer. It has your rocket and health, and plays through the same commands your keys give.

- It only knows what it has seen, heard or been hit from. Lose it and it searches where you were last. After a while with no trail (see the table) it gets a rough idea of where you are, to about 32 m and closer each time, since you can see it on your minimap.
- It leads moving targets, less so on Easy. Normal and Hard often aim at your feet, where a near miss still hurts. Only Hard keeps shooting for a moment at the wall you ducked behind. It misjudges some shots at people in the air, most often on Easy.
- It climbs walls, crosses roofs and drops off edges to get to you, catching the wall on a long way down. It cannot shoot while climbing, the same as you. It finds its way by feeling out the city as it stands, so nothing needs preparing after a collapse.
- With nobody about it goes for the multiplier that is the least trouble to reach, and its multiplier shows beside its score. Killing it takes them away. After each one it spends a while looking for you before it goes for the next.
- Esc, Rival developer: Easy, Normal or Hard, at any time. Health and rockets are the same on all three.
- On Normal and Hard it brings down a building you stay on too long ([AI/BotBrain.Wreck.cs](Assets/Scripts/AI/BotBrain.Wreck.cs)). Hard also drops buildings on people in the street, and those with a multiplier somebody else would reach first.

| | Easy | Normal | Hard |
|---|---|---|---|
| Reacts after | 0.9 s | 0.5 s | 0.25 s |
| Off by up to | 8 degrees | 6 | 1.5 |
| Waits between shots, beyond the reload | 0.6 to 2.2 s | 0.4 to 1.5 s | 0.1 to 0.2 s |
| Gets a rough idea where you are after | 12 s | 6 s | 4 s |
| Drops the building you are on after | never | 8 s | 3 s |
| Waits between demolitions | - | 45 s | 25 s |
| Goes for multipliers | close by, stops at x2 | a block or so away, stops at x3 | across downtown, stops at x4 |
| Hunts between them for | 45 s | 40 s | 10 s |

The practice bot (G) is for free play and leaves when a match starts.

### The billboard

The board on the roof northwest of the start carries the project's sign, on both sides (`Billboard.cs`, picture in `Assets/Resources/Billboards`). The board belongs to the building's model, so the picture comes down with it and stays on it in the rubble. If that building is ever moved, the log says "BILLBOARD the board is not where it was".

### Runs

Solo only. Leaving the ground by rocket jump, blast or tumble starts a run, shown at the top of the screen while you are in the air. Tricks raise its multiplier; land on your feet to bank it. In a match a banked run adds up to 25 style points, times your multiplier.

| Where | What |
|---|---|
| [Match.cs](Assets/Scripts/Match.cs) | Health, damage, kills, points, the clock, and all their numbers |
| [Boosts.cs](Assets/Scripts/Boosts.cs) | Which roofs have a multiplier |
| [AI/BotBrain.cs](Assets/Scripts/AI/BotBrain.cs) | What the computer knows, wants and does, and its skill numbers |
| [AI/BotPath.cs](Assets/Scripts/AI/BotPath.cs), [AI/BotAim.cs](Assets/Scripts/AI/BotAim.cs), [AI/Rival.cs](Assets/Scripts/AI/Rival.cs) | Finding a way through the city as it stands; leading a target; putting the opponent in the city |
| [GameHUD.Match.cs](Assets/Scripts/GameHUD.Match.cs) | What is drawn |
| [RunScore.cs](Assets/Scripts/RunScore.cs) | Run rules |

Checks: `-executeMethod RunScoreCheck.Run` and `BotAimCheck.Run`, and `TempMatchTest.cs.txt`, `TempMatchNetTest.cs.txt`, `TempEndTest.cs.txt`, `TempTripTest.cs.txt`, `TempCollectTest.cs.txt`, `TempLevelTest.cs.txt` and `TempAiTest.cs.txt` in `../sound-samples`.

## What is on the screen

At rest there is only the reticle and a small map. Health shows when you are hurt, the score sign in a match, the key **F** and a count when charges are armed, speed in a car, the jump score in the air, CamBot's armour (bar) and eye (three lights) in his fight. A campaign objective stays up 10 seconds; **M** shows it again. Prompts for grabbing on, climbing and leaving the howitzer stop after five showings (`Hint_*` in PlayerPrefs).

The look comes from the project's billboard and is all in [Ui.cs](Assets/Scripts/Ui.cs): colours, signs, keys, markers, letters. Letters are drawn at the screen's true size. The font is Barlow Condensed (SIL Open Font License, `Assets/Resources/UI/BarlowCondensed-OFL.txt`).

For pictures of every screen, run `testcopy.sh <scratch> sound-samples/TempHud.cs.txt`, then `hudtest.ps1 <Build/Test exe> <folder>` in the folder above. It takes about a minute, keeps its windows off the screen and restores your saved progress.

## Campaign

**CAMPAIGN** in the menu starts the story "CamBot V3", from the storyboard Draft 01 Revised. It runs in the same city, alone, and remembers the mission you reached. The dialogue is text on the screen, word for word from the storyboard.

1. **City Hall.** Walk to the Mayor at 101 First Street SE, then put a chip in each of five cameras. Camera 04 is reached by climbing the scaffold sheeting, then the wall through the gap in the cornice. Back with the Mayor for your pay, you get C4.
2. **Penford.** Drive to the starch plant in any car and bring it down, piece by piece or the quick way: C4 on at least six of its 14 tanks and silos, set off together, lights the dust and the whole plant goes, as in 1919 (`PlantBlast.cs`; also outside the campaign, not online). The tanks are not marked. Stand well back. Then the Mayor turns your C4 into C5, and Otto's rally car takes you to Quaker Oats.
3. **The delivery.** Drive a tall load from Quaker Oats to the Czech Museum without tipping it. The worker at Receiving waves you in and tells you what it is before you may take it. A load that goes off throws you back to the Quaker bay; there are three, and losing the third starts the campaign again. With the developer tools on, F10 in the Jeep drives it for you. At the museum Otto takes the load on the blue car and you follow in the red one: he does not wait, and 143 Flock cameras line the way, most of them on walls and roofs and there only for this drive. Break enough of them: once 40% have reported the gunpowder the drive starts again, with 10% more allowed each time.
4. **Greene Square.** Otto brings down the church beside his data center sign, a building tips across the road, and the ambulance needs a way to Mercy: clear the fallen building and the heaps along the way, 24 things in all, with C5, on the straight road there. At Mercy, Otto's chip gives you endless rockets that cannot hurt you.
5. **Mount Trashmore.** The Mayor comes in on Mount Vernon Road, drifts three laps of the roundabout and stops with a handbrake turn. Ride with her, like a rally stage, while you look round, or drive yourself. Fire the demonstration cannon at the old Clarion. Go back by pickup or Jeep, or climb the tower (W + Space) and take the zip line.
6. **The ribbon.** Three data centers start, CamBot rises, and you have to break his eye three times before he reaches the Tree of Five Seasons. Bomb Jeeps are supplied at the Quaker loading bay. After the story the view pulls back and the camera is yours to fly; Enter returns to the city.

In any mission, bringing down the Tree of Five Seasons starts that mission again.

The Mayor's driving is the `Rally` profile of `StoryDrive.cs`: racing line, late braking, the handbrake at sharp corners. `Careful` in `Campaign.Finale.cs` lists the bends where she holds back.

**Flock cameras:** 41 stand about the city in every mode and turn after whoever comes within about 40 m, on foot or in a car, but not through buildings. A car, a rocket or C4 breaks them. `FlockCameras.cs` makes them from `Assets/Resources/flock_cameras.json`, which `../sound-samples/flock_cameras.py place` writes and `check` checks. The spots are invented. The extra ones for Otto's drive are in `Assets/Resources/Campaign/route_cameras.json`.

**Skip to an act:** F7, or the button in the Esc menu, lists 17 places to start the campaign from. What came before is taken as done. F8 hides it with the other developer tools. `Campaign.Acts.cs` has the list and the jumps.

Code is in `Assets/Scripts/Campaign`: `Campaign.cs` (state and saving), one file for each chapter (`Campaign.CityHall.cs`, `.Otto.cs`, `.Greene.cs`, `.Finale.cs`, `.Ribbon.cs`, `.Epilogue.cs`), `Campaign.Missions.cs`, `CampaignPlaces.cs` (positions), `CampaignCars.cs` (Jeep, load, Bomb Jeep), `Blockage.cs` (debris on the road), and `StoryTalk.cs`, `StoryStage.cs`, `StoryPerson.cs`, `StoryDrive.cs`, `StoryCyclist.cs` (dialogue, cameras, people, driverless cars). The wording is in `Assets/Resources/Campaign/story_lines.txt`. `GameHUD.Campaign.cs` and `GameHUD.Story.cs` draw it.

The plant and the data center are swapped in at build time by `Assets/Editor/CampaignSite.cs` from the lists in `Assets/Campaign`, so the scene file keeps its plain buildings. The data center stands behind the casino; its lights, sign and fans are `Assets/Scripts/DataCenter.cs`. The ambulance route comes from `downtown-walk/campaign_places/museum_mercy.py`. Other models are in `Assets/Resources/Campaign`. `YardProps.cs` stands tank cars, trailers and drums about the plant from `penford_yard_places.txt`, in every mode.

To test it without touching the normal exe, build with `GameBuilder.BuildStory`, then run `storycopy.sh <scratch folder> <test>` with `sound-samples/TempStory1.cs.txt` or `TempStory2.cs.txt`. Test copies start through `quietrun.ps1`: no window, no change of resolution, no keyboard focus. Delete `Build/CRBoomStory` and `Build/StoryTest` afterwards. `Assets/Editor/ClockTowerFix.cs` repairs the Czech Village clock tower at import; do not export a whole tile again to change one building.

Building outlines, streets and the river: OpenStreetMap contributors, ODbL.

## CamBot

A separate mode, solo only. Pause menu > **CAMBOT** loads a fresh city and sends in a giant walking camera robot, 87 m tall. He walks about 680 m west through downtown, breaks the buildings in his way, and destroys the Tree of Five Seasons: he starts to burn it with the laser in his eye, stops, and smashes it with his hands.

**He is not meant to be beaten yet.** With today's rocket launcher nobody should get through his three eyes before the tree is gone. Better weapons and armour for the player are for later.

- **Armour.** Every rocket that hits him, wherever it lands, takes off a twentieth of it. After 20 it is all gone and the teal joints in his knees show.
- **Knees.** 10 rockets on one joint put him on that knee.
- **His eye** is open for the 10 seconds he is down. Then he shakes it off, grows new armour in a few seconds, and it starts again. Damage to the eye stays.
- **His temper.** The first hits make him look at you and strike back now and then. Keep at him and he attacks more often, from farther away and for longer, and in the end drops what he is doing to get you. Leave him alone and he calms down.
- **A building dropped on him** can also put him down.
- **Arms** come off at the shoulder. With none left he cannot throw.
- **His laser** goes through buildings and burns away only the pieces it touches. He fires it at you if you hurt him from within 150 m (300 m when furious), and each time he is brought to his knee. A hit leaves you a skeleton that cannot move for 5 seconds.
- **He throws pieces of buildings** at you, from 30 to 250 m. Stand still and it lands on you; keep moving sideways and it misses.
- **Marked buildings.** A marker with the landmark's name shows which building he goes for next.
- **Stay out from under him.** His foot flattens you.

You lose if he destroys the tree. There is no rival and no match while he is about, and he ends when you start a new game.

| Where | What |
|---|---|
| [CamBotRaid.cs](Assets/Scripts/CamBot/CamBotRaid.cs) | His route and the order of events |
| [CamBotRig.cs](Assets/Scripts/CamBot/CamBotRig.cs) | Walking, turning and kneeling |
| [CamBotLaser.cs](Assets/Scripts/CamBot/CamBotLaser.cs) | The laser: aiming at you, and sawing through buildings |
| [PlayerBones.cs](Assets/Scripts/PlayerBones.cs) | The skeleton you become when it hits you |
| [CamBotFight.cs](Assets/Scripts/CamBot/CamBotFight.cs) | His knees, arms, panel and eye, and the health of each |
| [CamBotArmour.cs](Assets/Scripts/CamBot/CamBotArmour.cs) | Cuts his skin into plates that come off |
| [CamBotCrush.cs](Assets/Scripts/CamBot/CamBotCrush.cs) | What he breaks |
| [CamBotThrow.cs](Assets/Scripts/CamBot/CamBotThrow.cs) | Picking up and throwing pieces |
| [CamBotLoad.cs](Assets/Scripts/CamBot/CamBotLoad.cs) | Lower rubble and shadow limits, only while he walks |
| [CamBotVoice.cs](Assets/Scripts/CamBot/CamBotVoice.cs) | His sounds |

The model is in `Assets/CamBot`. After changing it, run Unity with `-executeMethod CedarRally.EditorTools.CamBotBuild.Build` to make `Assets/Generated/CamBot` and `Resources/CamBotGiant.prefab` again.

**Results on 2026-12-24**, one scripted fight each, without a window: 7 in 10 aim lost the tree after 14 minutes and 19 kneels with no eye broken. Perfect aim that stops while knocked down had broken one eye when the 15 minute test ended, with him 79 m from the tree. Only perfect aim that nothing can interrupt won, after 14 minutes and about 1,400 rockets.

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
`GameAudio` starts itself and plays clips from `Assets/Resources/Sounds`; a missing clip is silent. Farther sounds are quieter, duller and later. `CarAudio` handles the car. `Player` plays `knocked-over` each time she is knocked down (not for a tumble with T). The scream after a long fall is not cleared for reuse either. CamBot's clips mix CC0 recordings with made tones. All other recordings are CC0: see [the credits](Assets/Resources/Sounds/CREDITS.md).

`GameMusic` shuffles the tracks in `Assets/Resources/Music`; period (.) skips to the next. The Music slider in the Esc menu sets its level, and 0 turns it off. The music is not all CC0: see [the music credits](Assets/Resources/Music/CREDITS.md).

## The player
- [BlueSuit](Assets/Player/BlueSuit.fbx) uses a Humanoid rig. [PlayerWalk](Assets/Scripts/PlayerWalk.cs) drives the capsule and [procedural poses](Assets/Scripts/PlayerWalk.Pose.cs) drive the bones directly. Leave the Animator controller empty.
- Blasts, cars, fast rubble and falls of about 4 m trigger [ragdoll physics](Assets/Scripts/PlayerRagdoll.cs). The player recovers at the nearest clear spot.
- After editing the rig, run Unity with `-executeMethod CedarRally.EditorTools.AvatarBuild.Build` to replace the downtown player, refresh the prefab and build the reduced game. The scene supplies the fly and chase camera references.
- Run the standalone game with `-avatarCheck -logFile avatar.log` to test simulated 30, 60 and 120 Hz movement and save seven portraits alongside the executable. Use `-reducedMapCheck` separately for city and car checks.
- The previous [Rocketbox](https://github.com/microsoft/Microsoft-Rocketbox) assets remain under their [MIT license](Assets/Player/LICENSE.md).
- Handy fields: `walkSpeed`, `runSpeed` and `jumpSpeed` on `PlayerWalk`; `distance`, `shoulder` and `lookSpeed` on `PlayerCamera`.

## Weapons
- `Weapons` handles choosing, aiming, firing and reloading. `LauncherPose` positions the launcher and both hands after the gait update.
- `Rocket` flies straight and sets off an `Explosive` where it hits. A building starts splitting when a rocket is fired at it, or once you take aim at it with the right mouse button. The largest landmarks take up to about 7 seconds to split, and the hole appears when that is done.
- Rockets also go off on other players, standing, knocked down or tumbling through the air, so a ragdolled player can be kept airborne. Passing within `BodyReach` (Rocket.cs) counts as a hit. They pass through people when the host turns knockback off.
- `PracticeBot` (G) is a second player rig without a keyboard, for solo games only. How high and how often it goes up are the constants at the top of the file.
- Blasts throw cars, from charges too.
- **Tools > Cedar Rally > Set Up Weapons** makes the prefabs in `Assets/Resources/Weapons` from the model: see [the credits](Assets/Resources/Weapons/CREDITS.md).

## Smashing through walls
`CarRam` (added by `RallyCar`) splits a building as the car heads for it, then breaks what is in the way just before contact. Walls give way from 22 km/h straight on and cost some speed; a column takes about 52 km/h, or several hits. Raised floors stop the car. A car that hits another car hard, about 36 km/h or more (parked ones too), throws it and damages what is around the point of impact much as a rocket would, without hurting players (`RallyCar.cs`).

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

McKinley School and the Linn County Recorder have new models, put into the scene by [Dec25Models.cs](Assets/Editor/Dec25Models.cs) from `downtown-walk/fixes_staging/dec26`.

### Getting out of a building
A rocket fired while you are inside a building opens walls and furniture but leaves that building's columns and floors near you, so they do not come down on your head. Among loose rubble that shuts you in, a rocket clears the pieces close to the hit. Shooting from outside works as before. The switches are at the top of [Explosive.cs](Assets/Scripts/Explosive.cs).

### Streets
Faulty road paint (stop bars on the wrong side, doubled crosswalks, stray stubs and lines over crosswalks) is corrected while the ground models import, by [StreetMarkingFix.cs](Assets/Editor/StreetMarkingFix.cs) from `StreetMarkingFix.json`. The FBX files are not changed. After changing the JSON run `StreetMarkingFix.Reimport`, then `GameBuilder.BatchRefreshAndBuild`: the scene keeps its own cut copies of the paint, so a plain `Build` still shows the old lines. `../../downtown-walk/scripts/street_audit.py` writes the JSON.

The ground under the bridges, which the map models leave open, comes from [BridgeGround.cs](Assets/Editor/BridgeGround.cs) and `BridgeGround.json`, made by `downtown-walk/scripts/bridge_ground.py` (steps in `downtown-walk/campaign_review/GROUND.md`). It is laid with the I-380 scenery on every scene refresh. The same file lifts two pits in the crossing of 1st Avenue and 4th Street at import. It also replaces the broken shore joints of the 12th and 16th Avenue bridges and lays the median and the ramp at the foot of the A Avenue NE bridge.

### Under Interstate 380
[I380Builder.cs](Assets/Editor/I380Builder.cs) lays the interstate over the city model, and [I380Under.cs](Assets/Editor/I380Under.cs) builds what is under the bridges: green plate girders with cross frames, hammerhead piers, sloped paving, gravel, the parking lot and the LOW CLEARANCE signs. Menu: **Alliant Tower > Build I-380 Dressing**. A tile refresh runs it again.

### Mercury Diner
The Mercury Diner & Drinks building in the East tile has its own brick and stone front, cornice and sign, built by `../../downtown-walk/scripts/build_mercury_blender.py`. It breaks like any other building.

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

### Cedar Crossing Casino

Rebuilt 2026-12-19 from the November 2026 county aerial views. The photos were used for measuring only. It breaks like a plain building and has its own glass and rooms.

- `downtown-walk/scripts/casino_layout.py` holds the measurements and writes `data/casino_parts.json`. `generate_casino_textures.py` makes the `Hero_Casino_*` textures. `build_casino_blender.py` builds the model and exports the FBX (add `-- --preview <folder>` for pictures only).
- Then run `DowntownSceneBuilder.CasinoInSavedScene` in Unity. It updates only the casino in the saved scene. The full Build does the same step.
- The model has four objects. `Cedar Crossing Casino` is walls and roofs, which get cut up. `Cedar Crossing Casino trim` is glass, signs, panels and roof units, and `AttachTrim` hands it to the building as its `details`. Any building can use the same " trim" name. `Landscape Casino` is the grounds and does not break. `Casino plants` is the shrubs, which have no collider.

**The grounds** (lots, roundabout, drives, walks, planting; 2026-12-19) are traced from the same photos, about 9.7 hectares.
- `downtown-walk/scripts/casino_site.py` holds every outline in map metres. It writes the triangles (`data/casino_site.json.gz`), the site outline (`Assets/DowntownWalk/casino_site_cut.json`), and the trees and lamps (`Resources/CityLife/casino_trees.bytes`, `casino_props.bytes`). Add a picture name as second argument to get the lines drawn over the photo.
- It needs the old ground's heights: run `dump_casino_ground.py` in Blender first. The new surface meets the old ground at the edge and is level at the building.
- Order: `dump_casino_ground.py`, `casino_layout.py`, `casino_site.py`, `build_casino_blender.py`, then `CasinoInSavedScene`.
- `Assets/Editor/CasinoSite.cs` cuts the old streets out of the downtown and west tile ground. It starts from the imported meshes each time, so the FBX files keep their full ground and it is safe to repeat.
- `CityLifeManager.CasinoSite` is a copy of the outline that keeps the old trees and poles away. If the outline changes, copy it there too.
- Check: `sound-samples/TempCasinoSite.cs.txt` (run like the other room tests, with `SITECUT` set to the outline file) looks for holes, steps at the edge, and takes pictures.
- Not modelled: parked cars, the construction work on the gravel lot, overhead wires. Lamp and tree positions are approximate.

### First Presbyterian and Grace Episcopal churches

Rebuilt 2026-12-21 from the November 2026 county aerial views and the county lidar (roof slopes). The photos were used for measuring only. Both break, and the parts with clear glass have rooms.

- `downtown-walk/scripts/generate_church_textures.py` makes the `Hero_Church_*` textures. `build_churches_blender.py` holds every measurement, builds both churches and exports the FBX (add `-- --preview <folder>` for pictures only).
- Then run `DowntownSceneBuilder.ChurchesInSavedScene` in Unity. It updates only the churches in the saved scene.
- Each church has two objects, as the casino does: `<name>` is walls and roofs, `<name> trim` is everything hung on them. The steep main roofs are in the first, so they are solid. The tower cap, dormers and rooflight are trim and have no collider.
- `Landscape Churches` is the steps, the canopy, the garden walls and the patches that fill the ground where the old outlines were larger. It does not break.
- Stained glass is a painted panel on a solid wall, with no room behind it.
- Guesses: window spacing on First Presbyterian's shaded street side, its hall windows facing the building next door, and everything inside.
- Check: `sound-samples/TempChurches.cs.txt`, run like the other room tests.

### Mercy Medical Center

Rebuilt 2026-12-24 from the November 2026 county aerial views and the 2019 county lidar. The photos were used for measuring only. Everything here breaks except the ground patches and the yard.

- `downtown-walk/scripts/mercy_layout.py` holds every measurement: outlines, heights, window bays, canopies and skywalks. Change numbers there.
- `generate_mercy_textures.py` draws the `Hero_MercyMC_*` wall and roof textures. `mercy_ground.py` fills the ground where the old outline was larger. `build_mercy_blender.py` builds the models and exports the FBX (`-- --out <folder>` writes somewhere else; `--preview <folder> <photos-local/mercy>` draws it from the photo cameras).
- Then run `DowntownSceneBuilder.MercyInSavedScene` in Unity. It updates only Mercy in the saved scene.
- `Landscape Mercy` holds the ground patches and the raised yard east of the tower (4.7 m, with retaining walls down to the parking at 0.8 m).
- The hospital is five touching buildings, so each part falls on its own: the tower, the main building (`Building_162767986`), the north wing, the east wing and the Hall-Perrine Cancer Center. Both parking ramps, the plant, two canopies and two skywalks were redone too.
- Blocks have hidden floors at the lower roof levels. `BuildingCutter` needs them: each roof level must cover at least the area of the ones above it.
- Guesses: ground floors, the stair tower by the main door and skywalk A (newer than the lidar), and walls that face each other in the courts. The windows are painted, with no rooms behind them.
- Check: `sound-samples/TempMercy.cs.txt`, run with `hudtest.ps1` and `-parts look`, then `ground`, `breakA`, `breakB` and `time`, one at a time: each copy of the game takes about 5 GB.

### Real windows and rooms

Every ordinary downtown building has real openings in its walls, separate glass, and furnished rooms with floors, ceilings, walls and lamps. The rooms are made while the game is being built, on a temporary copy of the scene, so `DowntownWalk.unity` keeps the plain painted windows.

**How it is made** (`Assets/Editor/RealRooms.cs`, called from `RealWindows.Build`)
1. Finds the windows. Painted ones come from `walls.csv` and the mesh's third and fourth UV sets (position on the wall in metres, and wall number). Modelled ones are the `Detailed_Glass` triangles. Glass buried behind an unbroken wall is left out.
2. Cuts each opening out of the wall mesh, then adds frames, window bars and clear glass to the building's `details`, so they break off with the wall.
3. Places rooms behind the openings, under the roof and clear of each other. Windows at a corner share one room. Any part of an opening with no room behind it gets a plain wall, so nobody can see through a building.
4. Furnishes each room as an office, meeting room, sitting room, shop or parking deck. The choice comes from the room's position, so it is the same in every build.

**The Alliant Tower** (`Assets/Editor/TowerRooms.cs`, called right after `RealRooms.Apply`) is made of coloured boxes instead of painted walls, so it has its own way in.
- `PieceMeshes` with `open` on builds the same panels with clear panes as a second submesh. Every pane must stay a whole box of 24 vertices, added after all the solid ones, because `ShatteredWall` tells glass from wall by that order.
- A dull strip behind the glass hides the edge of each floor slab.
- Rooms are planned from the panels on each floor and furnished by the same code as downtown. The ground floor is a lobby. The long sides own the corner rooms.
- Each room hangs on the floor slab under it, and the ground floor on the slab above. An untouched floor draws its rooms as one mesh; `FloorMesh.Unmerge` swaps in the separate ones at the first break on that floor.
- The saved scene and `TowerMeshes.asset` keep the plain dark glass.
- The build log line starting `Tower rooms:` must report 0 for openings with no room, overlaps and missing slabs.

**The landmarks** (`Assets/Editor/LandmarkRooms.cs`, run by `RealRooms.Apply` after the ordinary buildings) are modelled in detail, and their surface is already open behind the glass.
- The surface keeps its mesh and its material order. Only the `Detailed_Glass` slot changes, to clear glass.
- The rooms are planned and furnished by the downtown code. The inner sides of each window belong to the room mesh. The CRST garage gets parking decks.
- `LandmarkBake` cuts the pieces during the build. `BuildingCutter.OpenGlass` then takes the glass area out of each wall piece and always leaves a 12 cm border, so piece sizes and supports do not change.
- The Veterans Memorial Building is limestone, so it has its own material, `Detailed_Facade_Limestone`, instead of the brick pattern the other landmarks share. The scene builder assigns it (`Limestone` in `DowntownSceneBuilder.cs`). The pattern comes from `downtown-walk/scripts/generate_limestone_texture.py`.
- `BuildingInterior.Bake` hangs the rooms on the floor slabs, hidden until the first hit.
- `CheckRooms` logs `Check landmarks:`, which must report 0 landmarks that differ. The `Landmark rooms:` line lists windows and rooms for each one.

**In the game**
- `BuildingInterior`: when a building splits, each room is attached to the floor piece under it and falls with it.
- `RoomView`: draws furniture only within 130 m of the camera (`furnitureReach`). The rooms themselves are always drawn.
- `RoomInterior.shader`: sky light fades with distance from the window, the sun comes in through the openings, and about half the rooms have their lamps on, more at night.
- `RoomGlass.shader`: `_Tint` sets the colour and darkness of the glass.
- `RoomMesh.cs`: builds every room and furniture mesh, in the build and when a building splits, with small normals and half precision room coordinates (28 bytes a vertex instead of 44). `Rooms.asset` takes 449 MB in the build instead of 595.

**Keep these, or the windows will not be found:** the `Facade_*` and `Detailed_Glass*` material names, `walls.csv`, and all four UV sets on the downtown FBX.

**Checking a change**
- Run Unity in batch mode with `-executeMethod AlliantTower.EditorTools.RealWindows.CheckRooms`. It makes the rooms without building the game, cuts up every building with its old and new walls, and logs the totals. Lines starting `Check:` must report 0 buildings with pieces on nothing.
- **Alliant Tower > Build Real Rooms Test** writes `Build/RoomTest/`, on the full map.
- For pictures, frame times and a collapse: copy `Assets/DowntownWalk/Tools~/RoomsTest.cs.txt` to `Assets/Scripts/TempRooms.cs`, build the test, run it with the environment variable `ROOMTEST` set to an existing folder, then delete the copy.

**Results on 2026-12-19:** 382 buildings, 20,766 painted windows and 6,666 modelled panes opened, 13,214 rooms, 4.25 million triangles. At 4K on an RTX 3060, one street view took 10.4 ms a frame with real rooms and 9.9 ms with fake ones. The fake rooms, and the **G** key that swapped to them, were removed later that day. One building was broken in the game, with a worst frame of 47 ms while it split. Frame rate during the collapse was not measured.

**Alliant Tower, 2026-12-19:** 338 panels, 834 panes, 396 rooms, 101,474 triangles. At 4K on an RTX 3060 the tower views averaged 8.5 to 8.7 ms a frame. At 1920x1080 the worst frame was 13 ms when one panel was smashed and 38 ms when the tower was brought down. Furniture still touches a column in 6 rooms. The slits on floor 4 are still dark slots, not windows.

**Landmarks, 2026-12-19:** 39 sections (Quaker Oats is 25 of them), 2,685 panes opened, 2,604 rooms, 421,340 triangles, 5 openings with no room. All 26,251 pieces are the same with and without the openings. At 4K the worst frame was 54 ms when a landmark wall was blown open and 33 ms while the CRST Building collapsed. The wide view of Quaker Oats took 14.0 ms a frame with the rooms and 13.9 ms without them, so its cost is the plant itself.

**Not done yet**
- The outer areas. For the outer areas, `downtown-walk/data/tiles/*/atlas_uvs.npz` should be enough to find the painted windows without exporting the tiles again, which would wipe the landmarks.
- Nobody can walk or drive in through an opening: the collider is still the solid building.
- 909 downtown rooms and 308 landmark rooms are only half a metre deep, mostly where rooms meet at a corner or there is no roof above.
- Quaker Oats has 286 window-like panels with no glass in the model. They stay solid. McGrath Amphitheatre has no glass at all.
- 56 painted windows could not be opened and stay painted on the wall.

**Trap:** wall directions must be level (`Level` in `RealRooms.cs`). Thin slivers have normals that tip a degree or two. Positions are measured from the world's origin, so a tipped wall a few hundred metres out put whole rows of rooms metres up in the air, around the Veterans Memorial Building and a few other landmarks (fixed 2026-12-19). After the fix the landmarks have 2,695 panes opened, 2,596 rooms, 308 of them shallow, and 4 openings with no room.

**Trap:** cutting leaves hairline slivers of wall. `BuildingCutter.Sort` skips them. Without that it takes some for roofs, and 96 buildings had pieces resting on nothing.

## Graphics quality and memory

- **Presets** (`Assets/Scripts/GraphicsPreset.cs`): Low, Medium, High and Ultra on the display settings page set shadows, smoothing and the texture budget. The first launch picks Ultra on a card with 10 GB or more, and Medium otherwise. `-crQuality 0` to `3` overrides the saved choice for a test run.
- **Texture streaming:** `Facade_*` textures load at full size only near the camera. `DowntownWalkSetup.cs` switches it on at import. Unity picks the size from how large the texture lies on each mesh, so a wall mesh made by script must call `RecalculateUVDistributionMetric`, or it can stay blurred. `RealWindows.Build` does this for the scene.
- **Trees and props** (`CityLifeManager.cs`): out of view but within shadow range they still cast a shadow. Past shadow range they cast none.

**Results on 2026-12-21**, 1920x1080 on an RTX 3060, Ultra: game memory with 100 rockets fell from 7.1 to about 5.1 GB, after a howitzer shot from about 8 to 6.2 GB, and graphics memory from 3.9 to 2 GB. Frame rate did not change measurably. The howitzer shockwave is still the slowest moment, at about 20 or 36 FPS from run to run.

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

### Destruction diagnostics and stress runs

Press **F3** to toggle [debris diagnostics](Assets/Scripts/DebrisManager.cs). The overlay samples every quarter second. Bodies counts managed structural, major fragment and Summit bodies. Flight counts simplified trajectories. World + rubble reports application payload KiB/s across the structural channels, including structural changes. It excludes transport headers and cannot isolate cosmetic savings.

[Local chips](Assets/Scripts/CosmeticDebris.cs) use camera bands of 50, 150 and 300 metres. The respective caps are 400, 200 and 75. Lifetimes are 12, 6 and 3 seconds, including a one-second opacity fade. Leaving range or overflowing a band can retire a chip immediately. [Protocol 4](Assets/Scripts/Networking/Core/NetworkProtocol.cs) records the damaged section for late joiners. Only fresh events produce visual chips.

Run the graphics-enabled [Windows game](Build/CRBoom/CRBoom.exe) from separate writable directories with these [benchmark flags](Assets/Scripts/SummitCheck.cs).

- Use `-summitTest -summitAftermath` for the downtown artillery sequence, street and aerial captures, and frame statistics.
- Add `-debrisStress` to replace artillery with 100 rocket detonations. The run checks allocated pool size throughout and waits 13 seconds for expiry.
- Add `-debrisSoak` to the rocket run for 30 minutes of repeated shots. The logged memory figure covers the whole Unity player.

See the [multiplayer verification scripts](Tools/Multiplayer.md) for loopback coverage.
