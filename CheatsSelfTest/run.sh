#!/usr/bin/env bash
# Unattended CheatsSelfTest run on realcopy-1 (a CWAN copy whose saves are redirected into the prefix).
# Settings (copy to run on, Steam library, toolkit checkout, output folder) come from local.env at the repo root.
# Usage: [COPY=<copy dir>] CheatsSelfTest/run.sh [exe]   exe: "Wobbly Life_EOS.exe" (default) or "Wobbly Life.exe"
# COPY comes from local.env (realcopy-1). For any other copy the whole save folder and BepInEx/config are snapshotted and put back.
# 1. builds the toolkit (Release, default GameLibs build, refuses a DLL carrying IgnoresAccessChecksTo) and the Cheats Menu;
# 2. builds the test plugin; backs up the prefix saves, the copy's ModdingToolkit.dll and any CheatsMenu already there;
# 3. deploys toolkit + CheatsMenu + test plugin, parks CheatsProbe and ToolkitSelfTest;
# 4. starts the game (route A), waits for the RESULT line, closes only the game it started;
# 5. copies log and screenshots to runs/<time>/, then (trap EXIT, also on abort) puts the copy back as it was.
set -u
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 1; }
. "$repo/local.env"
here="$repo/CheatsSelfTest"
mod_dir="$repo"
tk_repo="${TOOLKIT_REPO:?set TOOLKIT_REPO in local.env}"
copy="${COPY:?set COPY in local.env}"
copy_name=$(basename "$copy")
plugins="$copy/BepInEx/plugins"
exe="${1:-Wobbly Life_EOS.exe}"
ll="$STEAM_LIBRARY/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames"
steam_saves="$ll/Wobbly Life/Save"
tk_dll="$tk_repo/src/ModdingToolkit/bin/Release/net472/ModdingToolkit.dll"
tk_xml="${tk_dll%.dll}.xml"
# The self-test kit (ModdingToolkit.Testing): the test reads the mods menu through its KitProbe. Deployed beside the test plugin.
kit_dll="$tk_repo/src/ModdingToolkit.Testing/bin/Release/net472/ModdingToolkit.Testing.dll"
mod_dll="$mod_dir/CheatsMenu/bin/Release/net472/CheatsMenu.dll"
# ST_DLL=<dll>: deploy another plugin in place of the self-test (it must log "[selftest] RESULT" when done). EXTRA_ARGS: more exe arguments.
# ST_SLOT=<1-5>: the world to load (default 5). ST_SPACE=1: also travel to Space and back. ST_UNLOCK=1: also unlock the shop items
# (clothes and the island's vehicles; with ST_SPACE the Space ships too). All three change the world: they need FULL_RESTORE=1.
# ST_PRESENTS=1: also check presents on the map (island, and Space with ST_SPACE). It marks one present collected in memory and puts it
# back, never saving, so it needs no FULL_RESTORE by itself.
# ST_ARTIFACTS=1: also check museum artifacts on the map (island, and Space with ST_SPACE). Marks one artifact found in memory and puts it back, never saving.
# ST_FISH=1: also check uncaught fish on the map (read only; SampleArea at every icon point; nothing in Space). Neither needs FULL_RESTORE by itself.
# The test plugin always forces a 1280x720 window (a postfix on SaveGraphicsData.PostLoad); the copy's Graphics.sav isn't touched.
# ST_MINIGAMES=1: also check the easy mini-games (patches applied, easy fish, disco interval, Plumbers speed). Writes nothing to the save.
st_dll="${ST_DLL:-$here/bin/Release/net472/CheatsSelfTest.dll}"
ts=$(date +%Y%m%d-%H%M%S)
out="$WORK/cheatsmenu-selftest/runs/$ts"; mkdir -p "$out" "$WORK/backups"
log="$copy/BepInEx/LogOutput.log"
cfg="$copy/BepInEx/config/cwan.cheatsselftest.cfg"
park="$copy/BepInEx/parked-$ts"
tk_bak="$WORK/backups/ModdingToolkit.dll.bak-$ts"
tk_xml_bak="$WORK/backups/ModdingToolkit.xml.bak-$ts"
launcher=""

# The world the tests play (slot 5 of the copy's own saves). Its Mods folder holds per-world files the tests write,
# including the toolkit's achievements mark, so it's saved before the run and put back after it.
copy_id=$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["id"])' "$copy/CWAN/instance.json" 2>/dev/null || true)
[ -n "$copy_id" ] || { echo "$copy has no CWAN/instance.json: not a CWAN copy (its saves wouldn't be redirected). Use one of the cwan-copies made by the CWAN client." >&2; exit 1; }
[ -f "$copy/winhttp.dll" ] || { echo "$copy has no BepInEx loader (winhttp.dll)." >&2; exit 1; }
slot_mods=""
[ -n "$copy_id" ] && slot_mods=$(ls -d "$ll/Wobbly Life/CWAN/$copy_id/Save"/*/GameSaves/SaveSlot_5 2>/dev/null | head -1)
[ -n "$slot_mods" ] && slot_mods="$slot_mods/Mods"
cwan_backups=""; [ -n "$copy_id" ] && cwan_backups="$ll/Wobbly Life/CWAN/$copy_id/Save/CWAN-backups"
mods_snap="$WORK/backups/SaveSlot_5-Mods.bak-$ts"
full_restore=0; [ "$copy_name" != realcopy-1 ] && [ -n "$copy_id" ] && full_restore=1
[ -n "${FULL_RESTORE:-}" ] && [ -n "$copy_id" ] && full_restore=1
if { [ -n "${ST_SLOT:-}" ] || [ -n "${ST_SPACE:-}" ] || [ -n "${ST_UNLOCK:-}" ]; } && [ $full_restore != 1 ]; then
  echo "ST_SLOT, ST_SPACE and ST_UNLOCK change the world (travel saves it, unlocks rewrite PlayerData_N.sav): run with FULL_RESTORE=1." >&2; exit 1
fi
saves_dir="$ll/Wobbly Life/CWAN/$copy_id"
saves_snap="$WORK/backups/saves-$copy_name.bak-$ts.tar.gz"
cfg_snap="$WORK/backups/config-$copy_name.bak-$ts.tar.gz"

# ---- restore: runs on every exit, so an aborted run leaves the copy as it was ----
did_tk=0; had_tk=0; did_mod=0; did_st=0; had_cfg=0; parked_probe=0; parked_tst=0
restore() {
  trap - EXIT
  if [ -n "$launcher" ] && kill -0 "$launcher" 2>/dev/null; then
    for p in $(game_pids "$copy_name"); do kill "$p" 2>/dev/null; done
    for i in $(seq 1 30); do kill -0 "$launcher" 2>/dev/null || break; sleep 2; done
  fi
  if [ $did_tk = 1 ]; then
    if [ $had_tk = 1 ]; then cp "$tk_bak" "$plugins/ModdingToolkit/ModdingToolkit.dll" && echo "restored the copy's original ModdingToolkit.dll"
    else rm -f "$plugins/ModdingToolkit/ModdingToolkit.dll"; fi
    if [ -f "$tk_xml_bak" ]; then cp "$tk_xml_bak" "$plugins/ModdingToolkit/ModdingToolkit.xml"; else rm -f "$plugins/ModdingToolkit/ModdingToolkit.xml"; fi
  fi
  if [ $did_mod = 1 ]; then
    cp -r "$plugins/CheatsMenu" "$WORK/backups/CheatsMenu-plugin.used-$ts" 2>/dev/null; rm -rf "$plugins/CheatsMenu"
    if [ -d "$WORK/backups/CheatsMenu-plugin.orig-$ts" ]; then cp -r "$WORK/backups/CheatsMenu-plugin.orig-$ts" "$plugins/CheatsMenu" && echo "restored the copy's original CheatsMenu folder"; fi
    # config the mod created during the run
    if [ -f "$copy/BepInEx/config/cwan.cheatsmenu.cfg" ] && [ ! -f "$WORK/backups/cwan.cheatsmenu.cfg.orig-$ts" ] && [ "${mod_cfg_new:-0}" = 1 ]; then
      cp "$copy/BepInEx/config/cwan.cheatsmenu.cfg" "$WORK/backups/cwan.cheatsmenu.cfg.used-$ts"; rm -f "$copy/BepInEx/config/cwan.cheatsmenu.cfg"
    fi
  fi
  if [ $did_st = 1 ]; then cp -r "$plugins/CheatsSelfTest" "$WORK/backups/CheatsSelfTest-plugin.bak-$ts" 2>/dev/null; rm -rf "$plugins/CheatsSelfTest"; fi
  if [ $parked_probe = 1 ] && [ -d "$park/CheatsProbe" ]; then
    mv "$park/CheatsProbe" "$plugins/CheatsProbe" && echo "restored the CheatsProbe plugin folder"
  fi
  if [ $parked_tst = 1 ] && [ -d "$park/ToolkitSelfTest" ]; then
    mv "$park/ToolkitSelfTest" "$plugins/ToolkitSelfTest" && echo "restored the ToolkitSelfTest plugin folder"
  fi
  rmdir "$park" 2>/dev/null
  [ -f "$cfg" ] && sed -i 's/^Auto = true/Auto = false/' "$cfg"
  if [ -n "$slot_mods" ] && [ -d "$mods_snap" ]; then
    [ -d "$slot_mods" ] && mv "$slot_mods" "$out/SaveSlot_5-Mods-after-run"
    cp -r "$mods_snap/Mods" "$slot_mods" 2>/dev/null || mkdir -p "$slot_mods"
    echo "put slot 5's Mods folder back (the run's version is in $out/SaveSlot_5-Mods-after-run)"
  fi
  if [ -n "$cwan_backups" ] && [ -d "$cwan_backups" ]; then
    for b in "$cwan_backups"/*; do
      [ -e "$b" ] || continue
      grep -qxF "$(basename "$b")" "$out/cwan-backups-before.txt" 2>/dev/null && continue
      mkdir -p "$out/cwan-backups-made"; mv "$b" "$out/cwan-backups-made/" && echo "moved the run's save backup $(basename "$b") into $out/cwan-backups-made"
    done
  fi
  if [ $full_restore = 1 ] && [ -f "$saves_snap" ] && [ -f "$cfg_snap" ]; then
    tar -czf "$out/saves-after-run.tar.gz" -C "$(dirname "$saves_dir")" "$copy_id" 2>/dev/null
    tar -czf "$out/config-after-run.tar.gz" -C "$copy/BepInEx" config 2>/dev/null
    t=$(mktemp -d /dev/shm/cheats-restore.XXXX)
    tar -xzf "$saves_snap" -C "$t" && mv "$saves_dir" "$t/replaced" && mv "$t/$copy_id" "$saves_dir" && rm -rf "$t" && echo "put $copy_name's save folder back ($(find "$saves_dir" -type f | wc -l) files; the run's version is in $out/saves-after-run.tar.gz)"
    t=$(mktemp -d /dev/shm/cheats-restore.XXXX)
    tar -xzf "$cfg_snap" -C "$t" && mv "$copy/BepInEx/config" "$t/replaced" && mv "$t/config" "$copy/BepInEx/config" && rm -rf "$t" && echo "put $copy_name's BepInEx/config back"
  fi
  echo "out: $out"
}
trap restore EXIT

if [ $full_restore = 1 ]; then
  tar -czf "$saves_snap" -C "$(dirname "$saves_dir")" "$copy_id" || { echo "save snapshot failed" >&2; exit 1; }
  tar -czf "$cfg_snap" -C "$copy/BepInEx" config || { echo "config snapshot failed" >&2; exit 1; }
  echo "$copy_name: saves ($(tar -tzf "$saves_snap" | grep -c -v '/$') files) and config snapshotted"
fi
# Snapshot slot 5's Mods folder and list the existing CWAN-backups, so restore() can undo what the run writes.
if [ -n "$slot_mods" ]; then
  mkdir -p "$mods_snap"; [ -d "$slot_mods" ] && cp -r "$slot_mods" "$mods_snap/Mods"
  echo "slot 5's Mods folder saved: $mods_snap"
else
  echo "WARNING: slot 5 of $copy_name not found; its Mods folder won't be put back" >&2
fi
[ -n "$cwan_backups" ] && ls "$cwan_backups" 2>/dev/null > "$out/cwan-backups-before.txt"

# Game processes by their first argument (Proton runs the exe as a wine process); never pgrep -f, which can
# match this script's own command line.
game_pids() { for p in /proc/[0-9]*; do a=$(tr '\0' '\n' 2>/dev/null < $p/cmdline | head -1 || true)
  case "$a" in *"$1"*.exe) case "$a" in *UnityCrashHandler*) ;; *"Wobbly Life"*) basename $p;; esac;; esac; done; }
running=$(game_pids "")
if [ -n "$running" ]; then echo "A Wobbly Life exe is already running (pids $running); not starting (shared prefix)." >&2; exit 1; fi

# ---- 1. build the toolkit, default flavour only, and the mod ----
(cd "$tk_repo" && dotnet build -c Release) > "$out/build-toolkit.log" 2>&1 || { echo "Toolkit build failed, see $out/build-toolkit.log" >&2; exit 1; }
[ -f "$tk_dll" ] || { echo "Toolkit DLL missing: $tk_dll" >&2; exit 1; }
n=$(DOTNET_ROLL_FORWARD=Major ~/.dotnet/tools/ilspycmd "$tk_dll" 2>/dev/null | grep -c IgnoresAccessChecksTo)
if [ "${n:-1}" != "0" ]; then echo "ModdingToolkit.dll carries IgnoresAccessChecksTo ($n hits): not the default GameLibs build. Refusing." >&2; exit 1; fi
echo "toolkit built (default flavour, no IgnoresAccessChecksTo): $(sha256sum "$tk_dll" | cut -c1-16)"
(cd "$tk_repo" && dotnet build src/ModdingToolkit.Testing -c Release) > "$out/build-kit.log" 2>&1 || { echo "Self-test kit build failed, see $out/build-kit.log" >&2; exit 1; }
[ -f "$kit_dll" ] || { echo "Self-test kit DLL missing: $kit_dll" >&2; exit 1; }
(cd "$mod_dir" && dotnet build CheatsMenu/CheatsMenu.csproj -c Release) > "$out/build-mod.log" 2>&1 || { echo "CheatsMenu build failed, see $out/build-mod.log" >&2; exit 1; }
[ -f "$mod_dll" ] || { echo "CheatsMenu DLL missing: $mod_dll" >&2; exit 1; }

# Optional: test released files instead of the local builds. USE_DLLS_FROM=<dir> holding ModdingToolkit/ModdingToolkit.dll and
# CheatsMenu/CheatsMenu.dll (the release zips unpacked side by side).
if [ -n "${USE_DLLS_FROM:-}" ]; then
  tk_dll="$USE_DLLS_FROM/ModdingToolkit/ModdingToolkit.dll"; tk_xml="$USE_DLLS_FROM/ModdingToolkit/ModdingToolkit.xml"; mod_dll="$USE_DLLS_FROM/CheatsMenu/CheatsMenu.dll"
  [ -f "$tk_dll" ] && [ -f "$mod_dll" ] || { echo "USE_DLLS_FROM lacks ModdingToolkit/ModdingToolkit.dll or CheatsMenu/CheatsMenu.dll" >&2; exit 1; }
  echo "using released DLLs: toolkit $(sha256sum "$tk_dll" | cut -c1-16), CheatsMenu $(sha256sum "$mod_dll" | cut -c1-16)"
fi

# ---- 2. build the test plugin ----
if [ -z "${ST_DLL:-}" ]; then (cd "$here" && dotnet build CheatsSelfTest.csproj -c Release -p:WobblyLifeDir="$GAME_REF_COPY" -p:ToolkitDll="$tk_dll" -p:KitDll="$kit_dll") > "$out/build-selftest.log" 2>&1 || { echo "Test plugin build failed, see $out/build-selftest.log" >&2; exit 1; }; fi
[ -f "$st_dll" ] || { echo "Test plugin DLL missing: $st_dll" >&2; exit 1; }

hashes() { (cd "$steam_saves" && find . -type f -print0 | sort -z | xargs -0 sha256sum); }
bak="$WORK/backups/prefix-wobbly-locallow.bak-$ts.tar.gz"
tar -czf "$bak" -C "$ll" "Wobbly Life" || { echo "Backup failed" >&2; exit 1; }
echo "prefix saves backed up: $bak ($(tar -tzf "$bak" | grep -c -v '/$') files)"
hashes > "$out/steam-saves-before.sha256"

# ---- 3. deploy ----
mkdir -p "$plugins/ModdingToolkit"
if [ -f "$plugins/ModdingToolkit/ModdingToolkit.dll" ]; then
  cp "$plugins/ModdingToolkit/ModdingToolkit.dll" "$tk_bak" || { echo "Toolkit backup failed" >&2; exit 1; }
  had_tk=1; echo "copy's ModdingToolkit.dll backed up: $tk_bak"
fi
[ -f "$plugins/ModdingToolkit/ModdingToolkit.xml" ] && cp "$plugins/ModdingToolkit/ModdingToolkit.xml" "$tk_xml_bak"
did_tk=1
cp "$tk_dll" "$plugins/ModdingToolkit/ModdingToolkit.dll"
cp "$tk_xml" "$plugins/ModdingToolkit/ModdingToolkit.xml" 2>/dev/null

mod_cfg_new=0
[ -f "$copy/BepInEx/config/cwan.cheatsmenu.cfg" ] && cp "$copy/BepInEx/config/cwan.cheatsmenu.cfg" "$WORK/backups/cwan.cheatsmenu.cfg.orig-$ts" || mod_cfg_new=1
if [ -d "$plugins/CheatsMenu" ]; then cp -r "$plugins/CheatsMenu" "$WORK/backups/CheatsMenu-plugin.orig-$ts" || { echo "CheatsMenu backup failed" >&2; exit 1; }; echo "copy's CheatsMenu folder backed up"; fi
did_mod=1
mkdir -p "$plugins/CheatsMenu"
cp "$mod_dll" "$plugins/CheatsMenu/CheatsMenu.dll"

mkdir -p "$park"
if [ -d "$plugins/CheatsProbe" ]; then mv "$plugins/CheatsProbe" "$park/CheatsProbe" && parked_probe=1 && echo "CheatsProbe parked in $park"; fi
if [ -d "$plugins/ToolkitSelfTest" ]; then mv "$plugins/ToolkitSelfTest" "$park/ToolkitSelfTest" && parked_tst=1 && echo "ToolkitSelfTest parked in $park"; fi

# The test plugin defaults to Auto = false (hands-on); turn it on for this run only.
if [ -f "$cfg" ]; then had_cfg=1; cp "$cfg" "$WORK/backups/cwan.cheatsselftest.cfg.bak-$ts"; sed -i 's/^Auto = false/Auto = true/' "$cfg"
else mkdir -p "$(dirname "$cfg")"; printf '[SelfTest]\nAuto = true\n' > "$cfg"; fi
set_key() { if grep -q "^$1 = " "$cfg"; then sed -i "s/^$1 = .*/$1 = $2/" "$cfg"; else sed -i "/^\[SelfTest\]/a $1 = $2" "$cfg"; fi; }
[ -n "${ST_SLOT:-}" ] && set_key SaveSlot "$ST_SLOT" && echo "test world: slot $ST_SLOT"
[ -n "${ST_SPACE:-}" ] && set_key Space true && echo "Space checks on"
[ -n "${ST_UNLOCK:-}" ] && set_key Unlock true && echo "unlock checks on"
[ -n "${ST_PRESENTS:-}" ] && set_key Presents true && echo "presents checks on"
[ -n "${ST_MINIGAMES:-}" ] && set_key Minigames true && echo "mini-game checks on"
[ -n "${ST_ARTIFACTS:-}" ] && set_key Artifacts true && echo "artifact checks on"
[ -n "${ST_FISH:-}" ] && set_key Fish true && echo "fish checks on"
did_st=1
mkdir -p "$plugins/CheatsSelfTest"
cp "$st_dll" "$plugins/CheatsSelfTest/"
cp "$kit_dll" "$plugins/CheatsSelfTest/"
if [ -d "$copy/CheatsSelfTest-shots" ]; then mv "$copy/CheatsSelfTest-shots" "$WORK/backups/CheatsSelfTest-shots.old-$ts"; fi
echo "deployed: toolkit $(sha256sum "$tk_dll" | cut -c1-16), CheatsMenu $(sha256sum "$mod_dll" | cut -c1-16), test plugin $(sha256sum "$st_dll" | cut -c1-16)"

# ---- 4. run ----
# The previous run's log must not count for this one (a launch that fails at once would otherwise read it as this run's result).
[ -f "$log" ] && mv "$log" "$out/LogOutput-before-run.log"
"$tk_repo/tools/launch-proton.sh" "$copy" "$exe" ${EXTRA_ARGS:-} > "$out/launch.log" 2>&1 &
launcher=$!; start=$(date +%s); result=""
limit=1200; [ -n "${ST_UNLOCK:-}" ] && limit=$((limit + 600)); [ -n "${ST_PRESENTS:-}" ] && limit=$((limit + 180))
[ -n "${ST_ARTIFACTS:-}" ] && limit=$((limit + 240)); [ -n "${ST_FISH:-}" ] && limit=$((limit + 120))
while kill -0 $launcher 2>/dev/null && [ $(( $(date +%s)-start )) -lt $limit ]; do
  sleep 5
  # Guard: no save redirect means the toolkit didn't load, and the game would write the real Steam saves.
  if [ $(( $(date +%s)-start )) -ge 90 ] && ! { [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ] && grep -q 'saves go to' "$log"; }; then
    echo "ABORT: no 'saves go to' line 90 s after launch (the toolkit didn't load?); closing the game before it saves" >&2
    for p in $(game_pids "$copy_name"); do kill "$p" 2>/dev/null; done
    result="ABORTED: no save redirect"; break
  fi
  if [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ] && grep -q '\[selftest\] RESULT' "$log"; then
    result="after $(( $(date +%s)-start ))s"; break
  fi
done
echo "self-test result: ${result:-none within $(( $(date +%s)-start ))s}"
# The test plugin quits the game itself; give it time, then close only the exe from this copy.
for i in $(seq 1 30); do kill -0 $launcher 2>/dev/null || break; sleep 2; done
if kill -0 $launcher 2>/dev/null; then
  echo "game still running; closing the copy's exe"
  for p in $(game_pids "$copy_name"); do kill "$p" 2>/dev/null; done
  for i in $(seq 1 30); do kill -0 $launcher 2>/dev/null || break; sleep 2; done
fi
wait $launcher 2>/dev/null; launcher=""

# ---- 5. collect ----
if [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ]; then cp "$log" "$out/LogOutput.log"
else echo "FAILED: the game wrote no log for this run (see $out/launch.log)"; : > "$out/LogOutput.log"; fi
cp -r "$copy/CheatsSelfTest-shots" "$out/shots" 2>/dev/null
cp "$ll/Wobbly Life/Player.log" "$out/Player.log" 2>/dev/null
hashes > "$out/steam-saves-after.sha256"
saves_ok=1
diff -q "$out/steam-saves-before.sha256" "$out/steam-saves-after.sha256" >/dev/null && echo "Steam saves: unchanged" || { echo "Steam saves: CHANGED"; saves_ok=0; }
grep -oE '\[selftest\] (PASS|FAIL|SKIP)' "$out/LogOutput.log" | sort | uniq -c
grep -E '\[selftest\] (FAIL|SKIP|RESULT)' "$out/LogOutput.log" | head -60
any_bad=$(grep -cE "MissingMethodException|TypeLoadException|MissingFieldException|MethodAccessException|FieldAccessException" "$out/LogOutput.log")
echo "load/access exceptions anywhere in the log: $any_bad"

# Exit 1 unless the self-test passed and the real Steam saves are unchanged.
rc=0
grep -q '\[selftest\] RESULT PASS' "$out/LogOutput.log" 2>/dev/null || { echo "FAILED: no RESULT PASS line"; rc=1; }
[ $saves_ok = 1 ] || { echo "FAILED: the real Steam saves changed (backup: $out)"; rc=1; }
exit $rc
