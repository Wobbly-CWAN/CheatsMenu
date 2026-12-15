# Map data research extracts

These are raw extracts from Wobbly Life 1.2's Addressables bundles, read with UnityPy in December 2026. The map table generator reads them. They're kept here because the bundle scans behind them are slow and heavy.

| File | What it is |
|---|---|
| `artifact_sources.tsv` | One row per museum artifact: full GUID, collection, how it's obtained, position where fixed |
| `regions.json` | Fishing areas per world: connected regions of the baked area texture, with centroid, interior point and size |
| `catchables.json` | The catchables per fishing area |
| `fishsys.json` | Fishing areas with their catchables, rarity, fish flag and book flag |
| `icons.json` | Every `MinimapIcon` placed in the game's scenes: sprite, position, category, bundle |
| `fishmap_*.png` | The decoded fishing-area texture, for viewing (1024 px, +z up after a flip; see regions.json for the mapping) |

Fishing texture mapping (`FishingSystem.SampleArea`):
- `u = x / ortho * 0.5 + 0.5`, `v = z / ortho * 0.5 + 0.5`, on a 1024 x 1024 texture.
- Row 0 is the lowest z.
- The island's ortho is 1617.92, Space's is 1800.

The positions are in game 1.2 world metres. Game 1.0.0.3 and 1.1.0.0 match 1.2; 0.9.6.5 lacks two artifacts (Mosquito in Amber, Ancient Wobbly Bomb).
