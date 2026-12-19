#!/usr/bin/env bash
# One Cheats Menu self-test run through ModdingToolkit's runner (tools/selftest/run), which refuses while a game runs,
# parks every other plugin, snapshots the copy's saves and config, and puts everything back on any exit. Settings come
# from local.env at the repo root.
# Usage: [ST_...=1] CheatsSelfTest/run.sh [runner options]   e.g.  --on laptop    or   --on laptop --edition gp --gp-loader fork794 --slot 1
# Builds the mod and the test for both editions first (against TOOLKIT_PACKAGE and KIT_DIR), then runs the edition's
# builds: net472 for Steam, net6.0 for --edition gp. Any runner option passes through (--help lists them).
# The optional sections, each one [SelfTest] key of the test's cfg:
#   ST_SPACE=1      also travel to Space and back (needs a world with the astronaut training done; travelling saves it)
#   ST_UNLOCK=1     also unlock the shop items (rewrites PlayerData_N.sav; with ST_SPACE the Space ships too)
#   ST_PRESENTS=1   presents on the map (one marked collected in memory and put back, never saved)
#   ST_ARTIFACTS=1  museum artifacts on the map (one marked found in memory and put back, never saved)
#   ST_FISH=1       uncaught fish on the map (read only)
#   ST_MINIGAMES=1  the easy mini-games (patches applied, easy fish, disco interval, Plumbers speed; writes nothing)
# The test forces a 1280x720 window (a postfix on SaveGraphicsData.PostLoad); the copy's Graphics.sav isn't touched.
set -euo pipefail
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 2; }
. "$repo/local.env"
: "${TOOLKIT_REPO:?set TOOLKIT_REPO in local.env}" "${KIT_DIR:?set KIT_DIR in local.env}"
props=(-c Release -nologo -v q -p:KitDir="$KIT_DIR")
[ -n "${TOOLKIT_PACKAGE:-}" ] && props+=(-p:ToolkitPackageVersion="$TOOLKIT_PACKAGE")
[ -n "${NUGET_CONFIG:-}" ] && props+=(-p:RestoreConfigFile="$NUGET_CONFIG")
dotnet build "$repo/CheatsSelfTest/CheatsSelfTest.csproj" "${props[@]}"   # builds the mod too

tfm=net472; tk=${TK:-}
for a in "$@"; do [ "$a" = gp ] && { tfm=net6.0; tk=${TK_IL2CPP:-}; }; done
args=("$repo/CheatsSelfTest/bin/Release/$tfm/CheatsSelfTest.dll"
      --kit "$KIT_DIR/$tfm/ModdingToolkit.Testing.dll"
      --plugin "CheatsMenu=$repo/CheatsMenu/bin/Release/$tfm/CheatsMenu.dll")
limit=${TIMEOUT:-1500}
[ -n "${ST_SPACE:-}" ] && { args+=(--cfg 'Space = true'); limit=$((limit + 900)); }
[ -n "${ST_UNLOCK:-}" ] && { args+=(--cfg 'Unlock = true'); limit=$((limit + 600)); }
[ -n "${ST_PRESENTS:-}" ] && { args+=(--cfg 'Presents = true'); limit=$((limit + 180)); }
[ -n "${ST_ARTIFACTS:-}" ] && { args+=(--cfg 'Artifacts = true'); limit=$((limit + 240)); }
[ -n "${ST_FISH:-}" ] && { args+=(--cfg 'Fish = true'); limit=$((limit + 120)); }
[ -n "${ST_MINIGAMES:-}" ] && { args+=(--cfg 'Minigames = true'); limit=$((limit + 120)); }
args+=(--timeout "$limit")
[ -n "$tk" ] && args+=(--tk "$tk")
exec "$TOOLKIT_REPO/tools/selftest/run" "${args[@]}" "$@"
