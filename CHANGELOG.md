# Changelog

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
