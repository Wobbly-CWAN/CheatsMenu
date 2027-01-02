# Changelog

## 0.6.2 (2027-01-02)

- Changing the weather now works on PC Game Pass: the Weather page in the menu and the `weather` command. Steam works as before.

## 0.6.1 (2026-12-28)

- Fixed: big things (boats, trucks, ships) no longer spawn on top of you or inside a slope. They now appear in the nearest spot with enough room, ahead of you when possible, just above the ground or the water. If there's no room nearby, a message says so and they appear where the game puts them. On the host's PC only, so players who join get it too. Not on Game Pass yet.

## 0.6.0 (2026-12-23)

Needs ModdingToolkit 0.4.9.
- "Cheats on in this world" is now the toolkit's cheats switch: `cheats on` and `cheats off` in the console do the same. Worlds where it was on stay on.
- The `money` command is now the toolkit's: `money 500` sets your money, `money +500` adds, `money -500` takes away. **Allow changing money** (before: Allow adding money) and **Infinite money** are its rules: with the first off, money can't be changed; with Infinite money on, it can't go down.
- **Add money** on a joined world needs ModdingToolkit 0.4.9 on the host too (with an older host toolkit the button is hidden and `money` says the host's toolkit is too old). It now switches achievements off for good in your own world (backed up first), like unlocking shop items and free purchases; the Add money page says so first.
- With Cheats Menu 0.5.1 on another PC, that PC keeps its old `money` command, which adds.
- On the host, the sandbox requests (spawn, noclip, speed, jump, clear) are now checked through the toolkit's RPC guard (`ModRpc`) instead of patches on the game's handlers; they work the same.
- Also builds for PC Game Pass (BepInEx 6, IL2CPP), from the same source. Not in the CWAN catalog for Game Pass yet. There, the vehicle spawn protection is off for now, and so was changing the weather before 0.6.2.

## 0.5.1

Needs ModdingToolkit 0.4.7.
- The Cheats entry in the Tab menu has a wizard hat icon.
- The Cheats page and its sub-pages have icons on their rows, the game's own map icons: a map marker for teleport, the rocket for the trip to Space, the bank (the ATM in Space) for money, keys for unlocking, a present for spawning, a parachute for noclip, the race flag for speed, jelly for jump, a bin bag for clearing, and the minimap clock's moon and weather pictures for the time and the weather.
- Messages show only in the feed at the left, not again at the top of the Cheats page, so the page stays tidy.
- The unlock confirm page reads as two short paragraphs instead of four broken lines.

## 0.5.0

Needs ModdingToolkit 0.4.5.
- Messages ("Teleported.", "Teleporting isn't allowed in this world.", "Added 10,000.") now show on screen, in the feed at the left above the minimap, in the view of the player who asked (split-screen too). The line at the top of the Cheats page stays for 15 s, for when the menu is open.
- Travelling to Space and back now goes through the toolkit's own trip. It won't start while another player's vote prompt is open, since that would count as a No for them. When it can't start, the message says why: quit your job first, someone isn't in the world yet, or a prompt is open.
- The messages between machines are unchanged, so a host or player still on Cheats Menu 0.4.0 works with 0.5.0 as before.

## 0.4.0

Needs ModdingToolkit 0.4.4.
- New world settings, under "For everyone" (off until you turn them on):
  - **Museum artifacts on the map:** every player sees where the museum artifacts this world hasn't found yet can be had, on their own map and minimap. Dig spots and loose items, the caves, the lab and the temple at their entrance, the four sewer grates, the fishing waters for the sea artifacts, and one icon on each of the three treasure map vendors. The text under an icon names the collection and gives a hint ("Inside the cave", "Wizard potion: Sleep", "Treasure maps: 5 left"). An icon goes when that artifact is found; a place with several artifacts shrinks its list. Rare random drops (vases, fences, mine ore) aren't marked. On the island and in Space, where the artifacts inside buildings are marked at the way in (the black hole, the cargo bay lift, the mining lift) or at their spot.
  - **Uncaught fish on the map:** the island's fishing waters that still hold a fish this world hasn't caught get an icon, "Uncaught fish: N". Tapping it lists the species, rare first. Junk and the museum's sea artifacts aren't counted. Nothing in Space, where the game keeps no fish record. The fish list comes from the game, so it follows its own fishing book.
- New console commands `artifacts` and `fish` (like `presents`) say how many icons a world shows.
- On a joined world, the icons come from your own world's record, and showing them marks your own world as cheated, like the other settings that help progress. A notice says so when you join.
## 0.3.0

Needs ModdingToolkit 0.4.3.
- New world settings, under "For everyone" (off until you turn them on):
  - **Presents on the map:** every player sees the presents they haven't collected yet on their own map and minimap. That's the island's 120 and Space's 51, with presents inside buildings marked at the entrance. A present's icon goes away when you collect it.
  - **Easy fishing:** the fish doesn't fight back, a bite waits until you press, and the next bite comes within 2 seconds. The reel-in prompt stays up for the whole catch, and holding the reel brings any fish in after about 3 seconds. You still cast, aim and reel.
  - **Easy disco job:** wrong or missed steps cost half as much.
  - **Easy arcade games:**
    - Speedway forgives the first two hits of a game and speeds up more slowly.
    - Worm Boppers gives you five lives and stays slow. Once you've reached the 25 worms the mission needs, the next miss ends the game as usual.
    - The Plumbers cabinet's water rises at half speed.
    - Speedway and Worm Boppers are in Space, so they need game 1.0 or later.
- A player who joins someone else's world keeps their character in one of their own worlds, so that world is marked as cheated too, after a backup. It happens the first time one of these actually helps them: a free purchase, a job finished with no time limits or on the easy disco floor, an easy fish, an easy arcade game, or present icons shown. A notice says so when they join.

## 0.2.0

- New: "Unlock shop items" in the mods menu. One click per kind unlocks every clothes piece or vehicle the shops sell, for your own character. Mission and museum rewards aren't included, so finishing a shop unlock completes no mission. The row shows how many you own ("Clothes: 120 of 291 owned"); a confirm page says it can't be undone. The game saves first and your world is backed up, then everything is unlocked and saved again. Island vehicles unlock on the island and Space ships in Space, as the game's own shops sell them. A new rule, "Allow unlocking shop items", decides whether players may. The console commands are `unlock`, `unlock clothes confirm` and `unlock vehicles confirm`.
- A player who joins someone else's world keeps their character in one of their own worlds, so an unlock there also marks that world as cheated (no achievements there), after backing it up. The confirm page says so.
- Fixed: buying for free with infinite money in someone else's world didn't mark the buyer's own world. Now the first free purchase of a session does, and a notice says so when the host's rules arrive.

## 0.1.4

Built on ModdingToolkit 0.4.0, which it now needs. Nothing changes in play.
- A cheat whose game code changed in a game update now shows as off on the Cheats Menu settings page, and in the debug screen and the console's `mods` command ("Teleport isn't available on this game version"), as well as on its own rules.
- Free roam, Space and the island are read from the toolkit, the same for every mod. During a loading screen no world counts, so rules switch off until the next world is in.

## 0.1.3

Cheats Menu in Space (game 1.0 and later).
- New: "Go to space" in the mods menu on the island, "Back to the island" in Space. It starts the game's own trip, so every player gets the game's Yes/No vote and the cutscene. The astronaut training still has to be done. If you're on a job, the game first asks whether to quit it. A new rule, "Allow travelling to space", hides the button. The console command is `travel`.
- New: a "Space vehicles" list in the spawn menu while in Space, with the 14 ships, three hovercraft, the Moon Buggy and the Asteroid Rover (text rows; the game has no icons for them). It shows only when the host has Cheats Menu 0.1.3 or later.
- Fixed: teleporting in Space was refused everywhere.
- Fixed: spawning a vehicle next to one with someone in a back seat (the Wizard Camper ship, the small cargo ship) could make it vanish with them inside.
- Time of day is hidden in Space (it looks the same at every time there), and Weather is hidden wherever the game has only one weather.

## 0.1.2

- New: "Add money" in the mods menu adds 100, 1,000, 10,000 or 100,000 to your own balance, when the host allows it (a new rule, "Allow adding money"). Unlike infinite money, the money stays after cheats are off. The console command is `money <amount>`.
- With infinite money on, the money counter at the top right shows ∞ instead of the balance.

## 0.1.1

- Works on game 0.9.6.5, 1.0 and 1.1 as well as 1.2. An automated in-game test passed every check on each, both executables where there are two.
- On 0.9, the spawn menu is built from that game's own spawn list, and teleport skips two checks the game doesn't have yet (cutscenes, the loading delay). There's no Space there.
- Needs ModdingToolkit 0.3.1, which brings the Mods window to 0.9.

## 0.1.0

First version, for free-roam worlds on game 1.2.

- Per-world cheats, switched on by player 1 on the host in pause > Mods > This world. Switching them on asks first: Steam achievements are then off in that world for good, and the save is backed up.
- For everyone: infinite money, no job time limits, no knockouts, no drowning.
- In the mods menu (R3 / Tab / F2), when the host allows them: teleport to the map marker, the arcade's spawn menu, clear spawned things, noclip, speed and jump boosts, time of day, weather.
- Console commands for each action; the rules through the toolkit's `config` command.
- Multiplayer: the host enforces everything. Players without the mod still get the host-side rules.
