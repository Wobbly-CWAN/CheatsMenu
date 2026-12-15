# mapdata

Writes `CheatsMenu/Data/artifacts.tsv` and `CheatsMenu/Data/fish-areas.tsv`, the icon places for "Museum artifacts on the map" and "Uncaught fish on the map".

    python3 -I tools/mapdata/gen.py [--strict] [--research DIR] [--places FILE] [--out DIR]

- Needs Python 3 with Pillow and numpy. It reads no game files: the input is `places.tsv` (hand-curated) and `research/` (extracts from the 1.2 bundles, see its README). Paths default to the folders next to the script.
- Edit `places.tsv`, never the output. Its header explains the columns.
- The generator stops with exit code 2 and no output when a rule is broken:
  - two mod icons, or a mod icon and one of the game's Treasure Hunt, Museum or Fishing Job icons, less than 40 m apart (a `waive` row allows one exception, with the reason);
  - a fish point or a fishing artifact that isn't inside its area on the decoded fishing texture;
  - an artifact GUID or place that isn't in `research/artifact_sources.tsv`, or one listed twice.
- Artifacts with no place yet are listed. `--strict` turns that into a failure. Today those are 8 Space interior artifacts, waiting for their entrances: add one row each under the "Space: interiors" comment in `places.tsv`.
- `offset45@<area>` in the `derive` column makes the generator move a base point 45 m inside the area, in the direction with the most room (used for the Pearl and the Turtle Shell).
- The self-test (`CheatsSelfTest`, `ST_FISH=1`) checks every fish point against the game's own `FishingSystem.SampleArea`, so a texture misread shows up in game.
