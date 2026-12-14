# unlockdata

Generates `CheatsMenu/Data/shop-items-<ver>.tsv` for the "Unlock shop items" button: every clothes piece and vehicle the game's shops sell, minus every world-mission and museum-collection reward (those auto-complete missions and grant achievements on game 1.0+).

## Run

```
<venv>/bin/python -I tools/unlockdata/gen.py --work <scratch dir>
```

- Python: any 3.x with UnityPy (tested with UnityPy 1.25.4). Keep `-I`, the game folders are downloaded data.
- `--work DIR` holds the big pickles and json dumps (default `~/.cache/cheatsmenu-unlockdata`, or `$UNLOCKDATA_WORK`). Keep it outside the repo. A cold run indexes about 4700 bundles per version (a few minutes each); reruns reuse the cache. `--force` rebuilds it.
- `--out DIR` is where the four files go (default `CheatsMenu/Data`).
- Exit code 2 means the gate failed: some output GUID is in the reward union (or a row is malformed, or a shop item could not be resolved, or too few rewards were read). The .tsv files are deleted in that case.

## Game folders it reads (read-only)

Set two environment variables first:
- `UNLOCKDATA_STEAM_GAME`: the Steam game folder (`.../steamapps/common/Wobbly Life`), for 1.2.0.0. The bundles are in `SharedAssets/aa`.
- `UNLOCKDATA_OLD_BUILDS`: a folder holding plain downloads of the older builds, `dl-0.9.6.5`, `dl-1.0.0.3` and `dl-1.1.0.0` (for example from DepotDownloader).

| Version | Folder (holds `catalog.json` and `StandaloneWindows64/`) |
|---|---|
| 1.2.0.0 | `$UNLOCKDATA_STEAM_GAME/SharedAssets/aa` |
| 1.1.0.0 | `$UNLOCKDATA_OLD_BUILDS/dl-1.1.0.0/SharedAssets/aa` |
| 1.0.0.3 | `$UNLOCKDATA_OLD_BUILDS/dl-1.0.0.3/Wobbly Life_Data/StreamingAssets/aa` |
| 0.9.6.5 | `$UNLOCKDATA_OLD_BUILDS/dl-0.9.6.5/Wobbly Life_Data/StreamingAssets/aa` |

## Files

- `cat.py` decodes the Addressables `catalog.json`; `idx.py` and `scan.py` index every bundle; `byclass.py` maps script class to objects; `lib.py` resolves addressable keys to assets.
- `extract.py` reads one version: the clothes and vehicle registries, all `ShopClothes*Catalog` and `ShopVehiclesCatalog` assets, every `WorldMissionReward` (`rewardDatas` and `rewardDatasOnlyOnce`) and `MissionMuseumCollectionData.rewards`.
- `gen.py` builds the files and runs the gate.

## What the GUID is

The `guid` column is the game's own item GUID, not the Addressables asset GUID: `ClothingAssetReference.clothingGuidStr` and `VehicleAssetReference.guidStr` (equal to the `GUIDComponent` on the prefab). Written as 32 lowercase hex, which is `System.Guid.ToString("N")`; `Guid.Parse` accepts it. Match at runtime against `ClothingAssetReference.clothingGuid` from `ClothingManager.GetAllClothingReferences(type)` and `VehicleManager.GetVehicleReference(Guid)`.

## The gate

Rewards of 1.0.0.3, 1.1.0.0 and 1.2.0.0 are unioned (by GUID, prefab GUIDComponent, AssetGUID and prefab name) and used for all four versions. After writing, `gen.py` re-reads the files and fails if any row matches the union on any of those four keys, if a GUID is malformed or repeated, or if a shop item could not be mapped to a registry GUID.
