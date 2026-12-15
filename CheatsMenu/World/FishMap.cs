using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Uncaught fish on the map": a world setting (the "For everyone" rules, off by default, D63). While it's on, every local player sees
    /// an icon on each fishing water of the island that still has fish this world hasn't caught. Tapping it lists them, rare ones first.
    /// Island only: the game doesn't record Space's fish.
    /// <list type="bullet">
    /// <item>The icon points are a table (Data/fish-areas.tsv, from tools/mapdata/gen.py): one per area, more for areas in several places.
    /// The species are read live: <c>FishingSystem.GetAllFishingArea</c> (the same area can appear twice, so it's deduplicated),
    /// <c>GetAllCatchables</c>, <c>IsAFish</c> (not junk or artifacts) and <c>WorldMissionFishing.HasCaughtFish</c>, which is per world slot.</item>
    /// <item>Same shape as <see cref="Artifacts"/>: polled once a second, <c>ShowTo = null</c>, mission and fishing system looked up again
    /// on each sync (null means no icons yet: logged once, retried, never cached), an icon whose list changed is replaced, a water with
    /// nothing left loses its icon, and the first icon on an online client marks the client's own world (D44).</item>
    /// </list>
    /// </summary>
    internal static class FishMap
    {
        private sealed class Point { internal string Id, Area, Hint; internal Vector3 Pos; }
        private sealed class Shown { internal ModMapIcon Icon; internal string Key; internal int Uncaught; }

        private const string SpriteName = "Minimap Icons_Fishing Job";

        private static bool ready;
        private static List<Point> table;
        private static string tableProblem;
        private static readonly Dictionary<string, Shown> icons = new Dictionary<string, Shown>();
        private static bool built;
        private static Sprite sprite;
        private static float nextSync, retryAt;
        private static readonly HashSet<string> whyLogged = new HashSet<string>();
        private static bool countLogged;

        internal static void Init(PatchGroup g)
        {
            g.MethodNoArgs(typeof(FishingSystem), "GetAllFishingArea");
            g.MethodNoArgs(typeof(FishAreaScriptableObject), "GetAllCatchables");
            g.MethodNoArgs(typeof(FishCatchableScriptableObject), "IsAFish");
            g.MethodNoArgs(typeof(FishCatchableScriptableObject), "GetFishTitle");
            g.MethodNoArgs(typeof(FishCatchableScriptableObject), "GetRarity");
            g.MethodNoArgs(typeof(FishCatchableScriptableObject), "GetAssetid");
            g.Method(typeof(WorldMissionFishing), "HasCaughtFish", typeof(string));
            g.Need(typeof(WorldMissionManager).GetMethod("GetFirstMissionByType"), "WorldMissionManager.GetFirstMissionByType<T>()");
            if (!ModMap.Available) throw new InvalidOperationException("the toolkit has no map icons on this game version");
            if (!ModMap.EntriesAvailable) throw new InvalidOperationException("the toolkit can't list the map's icons on this game version");
            Load();
            if (table.Count == 0) throw new InvalidOperationException(tableProblem ?? "the fish table is empty");

            ModConsole.Add(Plugin.Instance, "fish", "fish: how many uncaught-fish icons this world shows (they're a world setting)", Command);
            ModWorld.Unloading += _ => Clear(true);
            Rules.Changed += (r, now) => { if (r != Rule.FishOnMap) return; if (!now) Clear(false); nextSync = 0f; retryAt = 0f; };
            ready = true;
        }

        private static void Load()
        {
            var list = new List<Point>();
            var rows = MapTables.Read("fish-areas.tsv", "place", 7, out tableProblem);
            if (rows != null)
                foreach (var c in rows)
                {
                    if (c[1] != "Island") continue;
                    if (!MapTables.TryPoint(c[2], c[3], c[4], out var pos)) { tableProblem = "fish-areas.tsv: a bad row: " + c[0]; list.Clear(); break; }
                    list.Add(new Point { Id = c[0], Pos = pos, Area = c[5], Hint = c[6] });
                }
            table = list;
        }

        internal static void Tick()
        {
            if (!ready || Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 1f;
            try { Sync(); }
            catch (Exception e) { Plugin.L.LogOnce("fish:sync", "Fish map: keeping the icons up to date failed: " + e, BepInEx.Logging.LogLevel.Error); }
        }

        private static void Sync()
        {
            if (!Rules.On(Rule.FishOnMap)) { if (icons.Count > 0 || built) Clear(false); return; }
            if (ModWorld.Kind != WorldKind.Island) { if (icons.Count > 0 || built) Clear(false); return; }   // nothing in Space
            built = true;
            if (Time.unscaledTime < retryAt) return;
            string why = Update();
            if (why == null) return;
            if (whyLogged.Add(why)) Plugin.L.LogInfo("Fish map: no icons yet: " + why);
            retryAt = Time.unscaledTime + 3f;
        }

        private static string Update()
        {
            if (!sprite)
            {
                sprite = MapTables.FindSprite(SpriteName);
                if (!sprite) return $"the game's \"{SpriteName}\" icon isn't on the map yet";
            }
            var mgr = UnitySingleton<WorldMissionManager>.GetRawInstance();
            var mission = mgr ? mgr.GetFirstMissionByType<WorldMissionFishing>() : null;
            if (!mission) return "this world has no fishing mission yet";
            var system = UnitySingleton<FishingSystem>.GetRawInstance();
            var all = system ? system.GetAllFishingArea() : null;
            if (all == null || all.Length == 0) return "the fishing areas aren't loaded yet";

            var areas = new Dictionary<string, FishAreaScriptableObject>();
            foreach (var a in all) if (a && !areas.ContainsKey(a.name)) areas[a.name] = a;

            int made = 0;
            foreach (var p in table)
            {
                icons.TryGetValue(p.Id, out var have);
                var fish = areas.TryGetValue(p.Area, out var area) ? Uncaught(area, mission) : new List<FishCatchableScriptableObject>();
                if (fish.Count == 0)
                {
                    if (have != null) { Dispose(have); icons.Remove(p.Id); }
                    continue;
                }
                string key = string.Join(",", fish.Select(f => f.GetAssetid() ?? f.name).ToArray());   // asset ids: no localised title is read unless the list changed
                if (have != null && have.Key == key && have.Icon.Active) continue;
                if (have != null) { Dispose(have); icons.Remove(p.Id); }
                string title = "Uncaught fish: " + fish.Count;
                string text = p.Hint + ". " + string.Join(", ", fish.Select(f => f.GetFishTitle()).ToArray()) + ".";
                var icon = ModMap.Add(Plugin.Instance, "Fish " + p.Id, p.Pos, sprite, new ModMapIconOptions { Title = title, Description = text, ShowTo = null });
                if (icon.Error != null)
                {
                    Plugin.L.LogOnce("fish:add:" + p.Id, "Fish map: the icon for " + p.Id + " couldn't be added: " + icon.Error, BepInEx.Logging.LogLevel.Warning);
                    continue;
                }
                icons[p.Id] = new Shown { Icon = icon, Key = key, Uncaught = fish.Count };
                made++;
            }
            if (made > 0) ClientMark.Note("Cheats Menu's uncaught fish on the map showed icons");
            if (!countLogged)
            {
                countLogged = true;
                Plugin.L.LogInfo($"Fish map: {icons.Count} icons, {icons.Values.Sum(s => s.Uncaught)} uncaught fish counted");
            }
            return null;
        }

        /// <summary>The fish (not junk, not artifacts) of one area this world hasn't caught, rare ones first, each species once.</summary>
        private static List<FishCatchableScriptableObject> Uncaught(FishAreaScriptableObject area, WorldMissionFishing mission)
        {
            var seen = new HashSet<string>();
            var list = new List<FishCatchableScriptableObject>();
            var all = area.GetAllCatchables();
            if (all == null) return list;
            foreach (var c in all)
            {
                if (!c || !c.IsAFish()) continue;
                string id = c.GetAssetid() ?? c.name;
                if (!seen.Add(id) || mission.HasCaughtFish(id)) continue;
                list.Add(c);
            }
            return list.OrderByDescending(c => (int)c.GetRarity()).ToList();    // OrderBy is stable: the game's order within a rarity
        }

        private static void Dispose(Shown s) { try { s.Icon.Dispose(); } catch { } }

        private static void Clear(bool newWorld)
        {
            foreach (var s in icons.Values) Dispose(s);
            icons.Clear();
            built = false;
            if (newWorld) { sprite = null; whyLogged.Clear(); countLogged = false; retryAt = 0f; }
        }

        // ================================================================== state (the console, the self-test)

        internal static int IconCount => icons.Count;

        internal static int UncaughtCount => icons.Values.Sum(s => s.Uncaught);

        internal static string[] IconPlaces => icons.Keys.ToArray();

        private static void Command(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("Not in a world."); return; }
            if (!Rules.On(Rule.FishOnMap))
            {
                call.Reply("Uncaught fish on the map is off in this world. Turn it on in Pause > Mods > This world > Cheats Menu, or with the config command.");
                return;
            }
            if (ModWorld.Kind != WorldKind.Island) { call.Reply("Uncaught fish on the map shows on the island only."); return; }
            call.Reply(icons.Count == 0
                ? "Uncaught fish on the map: on, but there are no icons yet (see the log)."
                : $"Uncaught fish on the map: {icons.Count} icons, {UncaughtCount} fish not caught yet in the listed waters (a species can be in several).");
        }
    }
}
