# Changelog

Release notes for players are in [Release](Release). This is the full list.

## Alpha 1.3 (January 1, 2027)

### Buildings and interiors
- Federal Courthouse: exterior from GSA plans, lidar and county photos; all eight floors inside, a public stair, working elevators, five courtrooms, law library. Plans were public for floors 2 and 4 only; the rest is from photos.
- 3rd Avenue Ramp rebuilt: drivable and breakable.
- 21 buildings on 1st Avenue West and the NewBo downtown heroes rebuilt from county photos and lidar.
- Every building has a type (house, brick, shed, frame, mill) that sets how it breaks.

### Ground
- Diggable soil under every lawn, with turf, topsoil and subsoil, down to the Iowa DNR's estimated depth to bedrock, and never less than 1 m. `-flatBed` gives the old fixed 2 m for tests.
- Bulldozer with D8H recordings; it pushes parked cars and breaches walls.
- Roads worn by the city's 2023 pavement survey; new lawns, lots and sidewalks.

### Map
- West open to its own edge, with Roosevelt School as a fast-travel stop.
- Southwest open to its own edge, with the stadiums and ImOn Ice. Detailed houses are not done yet.
- Mound View (H7) added, with Clark Field as a fast-travel stop; 23 tiles and 23,380 buildings. Basic houses.
- Sports fields take their colors from the aerial photo instead of brick paving.
- Buildings that reach over the map edge are kept whole, so no holes are left in the ground.

### Destruction
- Lumps split into chunks, chunks into shards and grains. Network protocol 8.
- Slabs over 4.5 m crack when they land, rooms on a fallen floor are crushed, and trim goes to the nearest floor instead of flying off in long strips.
- Buildings cut faster after a hit; falling chunks flatten players on foot.
- Rockets have gravity and swept impacts, and no longer hang at their fuse.

### Speed
- Resting rubble remembers what holds it up: support checks went from 2.8 to 0.17 ms a physics step. 1440p Medium: CamBot fight 21 to 24 FPS, flyover afterwards 21 to 29.
- At street level, ordinary houses are drawn out to 1,400 m.

### Sound
- Surface footsteps, outdoor ambience by area, new rocket launch, flight and echo.

### Fixes
- Federal Courthouse issues #45 to #52, black surfaces on merged wrecks, parked cars not thrown, ambulance stuck on rubble, bulldozer under the ground, a fresh map now resets digging and rubble.

## Alpha 1.2 (December 29, 2026)

See [Release/Alpha-1.2.md](Release/Alpha-1.2.md). It also brought the four-floor City Hall interior, laid out from the city's building plans.
