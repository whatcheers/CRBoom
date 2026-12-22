# High Water

Put away since 2026-12-21, when the game became a shooter. The code is kept: start the exe with `-crFlood` to play it, alone or as host and client (all need the switch).

## Rules

A Season floats over the roof of every building, about 5,500 of them, in five colours for the City of Five Seasons. The city is yours to play in until somebody takes the first one. That starts the flood.

- The water leaves the river after about 45 seconds and climbs to 33 m by 6:30. Low roofs go under first. About 420 roofs stay above it.
- A Season is gone once the water covers it or the roof under it breaks. Buildings also crack and fail on their own as the water rises.
- One of each colour makes a set and holds the water for 10 seconds.
- At 5:00 a helicopter picks a roof. It boards from 6:00 to 6:30. Get out and you keep everything you took. Drown or stay behind and you keep half. The best is saved.
- Enter starts another round in a fresh city. Online, only the host can. Flying, fast travel and the howitzer are off while the flood is on.
* Banked runs also hold the water back: 1 s per 100 points, at most 10 s a run and 3 minutes a round, until 5:00.

## Getting out

* Leave street level before the flood reaches you. Cars stall in the water. Grab a wall or rocket jump clear within two seconds of contact.
* Listen for cracking and watch for shaking. A damaged building can take your escape route down with it.
* At 5 minutes, follow the rescue marker. Watch for changes if the roof collapses.
* From 6 minutes until departure at 6 minutes 30 seconds, reach the ladder within four metres horizontally and up to nine metres above the marked roof. Boarding is automatic. Everyone who boards wins.
* After elimination, press Space to switch between surviving players.

## Regression run

Run [TestHighWater.ps1](TestHighWater.ps1) with the -Build switch from PowerShell to build and test the standalone game. Omit the switch to reuse the existing test build. The exercise advances the host clock and moves the host rig through water contact, escape, roof selection, collapse, relocation and boarding. A second run connects a local LAN client who stays in the flood. Check the logs under Build/HighWaterLogs.

Add `-Exe Build/CRBoom/CRBoom.exe` to test the shipped game. -crFloodExercise is for automated runs: it starts the flood by itself. The LAN run also checks that a Season the host takes is gone for the client.
