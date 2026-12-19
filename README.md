# Cheats Menu

Cheats for Wobbly Life's free-roam worlds. The host turns them on per world and decides which ones players may use; everyone uses those from the in-game mods menu.

Needs [ModdingToolkit](https://github.com/Wobbly-CWAN/ModdingToolkit) 0.5.0 or later. Works on game 0.9.6.5 to 1.2.

## Turning cheats on

1. Load a world.
2. Pause, then **Mods**. On the **This world** tab, pick **Cheats Menu**.
3. Switch on **Cheats on in this world**, choose the rules, and press **Apply**.
4. Confirm. **Turning cheats on switches Steam achievements off in that world for good**, even if you turn cheats off later. The toolkit backs the world's save up first, to `CWAN-backups` next to your saves.

Each world keeps its own choices; a new world starts with cheats off. Only player 1 on the host's PC can change them.

The page has two groups:

| For everyone (off until you turn them on) | What it does |
|---|---|
| Infinite money | Purchases are free and money never goes down. The money counter shows ∞ |
| No job time limits | Jobs don't fail when the time runs out |
| No knockouts | Hits, falls and explosions don't knock anyone out |
| No drowning | Nobody drowns in deep water |
| Presents on the map | Everyone sees the presents they haven't collected yet on their own map and minimap (the island's 120, Space's 51; ones inside buildings at the entrance) |
| Museum artifacts on the map | Everyone sees where the museum artifacts this world hasn't found yet can be had: dig spots and loose items, cave, lab and temple entrances, sewer grates, fishing waters, and the three treasure map vendors. The text under an icon gives the collection and a hint, not the full answer. An icon goes when the artifact is found. The island (51 artifacts) and Space (12). Mosquito in Amber and the Ancient Wobbly Bomb aren't in the game before 1.0, so they're not marked on 0.9.6.5 |
| Uncaught fish on the map | Every fishing water of the island that still has a fish this world hasn't caught gets an icon: "Uncaught fish: 4", and tapping it lists them, rare first. The icon goes when you've caught them all there. Nothing in Space, where the game keeps no fish record |
| Easy fishing | The fish doesn't fight back, a bite waits for you, and holding the reel brings it in within a few seconds |
| Easy disco job | Wrong steps cost half as much |
| Easy arcade games | Speedway forgives two hits and speeds up slowly, Worm Boppers gives you five lives and stays slow, and the Plumbers cabinet's water rises at half speed (the two Space games need game 1.0 or later) |

| Allowed in the mods menu (on until you turn them off) | What players can do |
|---|---|
| Allow teleporting to the map marker | Land at the marker they placed on the map: on top of whatever is there, or on a flat open spot up to 6 m away when the marker is on a roof slope or under cover |
| Allow travelling to space | "Go to space" on the island, "Back to the island" in Space: the game's own trip, so everyone votes Yes or No and the astronaut training must be done. This only hides the button; the NPC by the rocket is always there |
| Allow adding money | Add 100, 1,000, 10,000 or 100,000 to their own balance. The money stays after cheats are off |
| Allow spawning things | The arcade's menu of props and vehicles. In Space there's also a "Space vehicles" list: the 14 ships, three hovercraft, the Moon Buggy and the Asteroid Rover. The game has no names or icons for these, so the names are the mod's own (`spawn list` shows them) |
| Allow clearing spawned things | Remove everything spawned from the menu, everyone's |
| Allow noclip | Fly through walls |
| Allow speed boost, Allow jump boost | 0.5x to 3x |
| Allow changing the time, Allow changing the weather | For everyone in the world. An earlier time starts the next day, like sleeping |
| Allow unlocking shop items | Unlock every clothes piece and vehicle the shops sell, for their own character, in one go per kind. Mission and museum rewards stay to be earned. It can't be undone, so the world is backed up first (to `CWAN-backups`). Island vehicles unlock on the island and Space ships in Space, the way the game's shops sell them |

## Using them

Open the mods menu with **R3** (click the right stick), **Tab** or **F2**, then **Cheats**. It lists the actions the host allows, and a line saying which "for everyone" rules are on. Cheats work in free roam only, never in arcade.

Teleporting takes the player out of a vehicle seat first. Seats the game locks (taxi, news and quiz jobs, the magic carpet and a few in Space) can't be left, so the teleport is refused there. Leaving a seat at speed knocks the player out, as in the game, unless "No knockouts" is on.

## Console

F6 opens the console.
- Actions: `tp marker`, `tp x y z`, `travel`, `money <amount>`, `spawn <name>` (`spawn list [filter]` shows the names), `clearspawned`, `noclip`, `speed <x>`, `jump <x>`, `time <hour>`, `weather <name>`.
- Map icons: `presents`, `artifacts` and `fish` say how many icons you see. They're world settings, so there is nothing to switch from the console.
- Unlocks: `unlock` shows what's left, `unlock clothes confirm` and `unlock vehicles confirm` unlock it.
- Rules, player 1 on the host: `config cwan.cheatsmenu` lists them, `config cwan.cheatsmenu Rules.InfiniteMoney on` changes one. Switching cheats on from the console is `config cwan.cheatsmenu Toolkit.Active on confirm`.

## Multiplayer

Tested on two PCs across all host/guest combinations (both modded, host-only, guest-only, vanilla host/guest, and mixed versions). The host decides. With Cheats Menu on the host:

- Players who have the mod get every action the host allows, and infinite money if it's on. Money they add and things they unlock go into their own save. Their own achievements are switched off in that world too.
- A player's character is saved in one of their own worlds, so the first unlock or free purchase also marks that world as cheated, on their own PC, after backing it up. The unlock asks first; for free purchases, a notice says so when they join a world with infinite money on.
- Players without it still get no knockouts, no drowning, no job time limits, the easy disco job and the easier Speedway (the host runs those), but not the menu, any money cheat, presents on the map, easy fishing, museum artifacts or uncaught fish on the map, Worm Boppers or the Plumbers cabinet (those run on each player's own PC).
- The first time one of these cheats helps a player who joined, their own world is marked as cheated too, the same as for unlocks and free purchases.
- The museum and fish icons follow each player's own record. A joining player's own world has its own found artifacts and caught fish, so an artifact the host already deposited can stay marked on a client's map. A deposit only counts on the machines of players within 20 m of the museum's collection point, so a client who stood far away may not have it either.

If the host doesn't have Cheats Menu, nothing applies.

## Building

`dotnet build CheatsMenu/CheatsMenu.csproj`. Game types come from the WobblyLife.GameLibs package; private game members are reached through HarmonyLib only.

## License

LGPL-3.0.
