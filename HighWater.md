# High Water

Open the pause menu with Esc and select **High Water** for solo play. Starting a round reloads downtown and clears sandbox damage. Use **Restart Round** to try again or **Return to Sandbox** to leave.

For LAN play, open **Multiplayer**, choose **Host, or join by address**, enable **High Water** and select **Host LAN**. Up to eight people can play, including the host. Everyone needs the same build. Join through the server browser. The clock starts when the host enters the city, so restart from **Players & Session** once everyone is connected.

## Getting out

* Leave street level before the flood reaches you. Cars stall in the water. Grab a wall or rocket jump clear within two seconds of contact.
* Listen for cracking and watch for shaking. A damaged building can take your escape route down with it.
* At 5 minutes, follow the rescue marker. Watch for changes if the roof collapses.
* From 6 minutes until departure at 6 minutes 30 seconds, reach the ladder within four metres horizontally and up to nine metres above the marked roof. Boarding is automatic. Everyone who boards wins.
* After elimination, press Space to switch between surviving players.

## Regression run

Run [TestHighWater.ps1](TestHighWater.ps1) with the -Build switch from PowerShell to build and test the standalone game. Omit the switch to reuse the existing test build. The exercise advances the host clock and moves the host rig through water contact, escape, roof selection, collapse, relocation and boarding. A second run connects a local LAN client who stays in the flood. Check the logs under Build/HighWaterLogs.

Use -crHighWater alone for a normal solo launch or pair it with -crHost for a LAN host. The host sends the mode to clients. Reserve -crFloodExercise for automated runs.
