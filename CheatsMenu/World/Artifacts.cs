using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Museum artifacts on the map": a world setting (the "For everyone" rules, off by default, D63). While it's on, every local player sees
    /// a map and minimap icon for each place where a museum artifact this world hasn't found yet can be had. The places are a table that
    /// ships with the mod (Data/artifacts.tsv, written by tools/mapdata/gen.py), because the game has no artifact positions: a spot, a cave
    /// or lab entrance, a sewer grate, fishing waters, or a treasure map vendor. Several artifacts at one place share one icon.
    /// <list type="bullet">
    /// <item>Found state is per world slot and shared by every local player (<c>WorldMissionMuseum.HasFound</c>), so the icons are shown to
    /// every local player at once (<c>ShowTo = null</c>) and there is no per-player switch-on. It is polled once a second: the game's found
    /// callback only fires for finds made on this machine.</item>
    /// <item>The mission is looked up again on every sync (<c>UnitySingleton.GetRawInstance</c>, never <c>.Instance</c>, which can create an
    /// empty manager). No mission yet means no icons yet: logged once, tried again, never cached.</item>
    /// <item>An icon's text can't change after it's added, so when a place's text changes (one artifact of several found) the icon is
    /// disposed and added again. A place with nothing left to find loses its icon. Artifacts this build's museum doesn't know
    /// (<c>GetCollectionDataFromArtifact</c>) are left out.</item>
    /// <item>On an online client the client's own record counts (mission data goes to the client's own slot), so the first icon shown marks
    /// the client's own world (D44).</item>
    /// <item>The sprite is the game's own museum icon (island or Space), taken by exact name from the toolkit's list of the map's icons.</item>
    /// </list>
    /// Every game member used is public and exists on all four supported builds (0.9.6.5 to 1.2).
    /// </summary>
    internal static class Artifacts
    {
        private sealed class Place
        {
            internal string Id, World, Kind, Hint;
            internal Vector3 Pos;
            internal Version Since;
            internal Guid[] Guids;
            internal string[] Names, Collections;
        }

        private sealed class Shown { internal ModMapIcon Icon; internal string Key; internal List<Guid> Missing; }

        private const string IslandSprite = "Minimap Icons_Museum";
        private const string SpaceSprite = "Space Minimap Icons_Museum";

        private static bool ready;
        private static List<Place> table;                 // null until read; empty when it couldn't be
        private static string tableProblem;
        private static readonly Dictionary<string, Shown> icons = new Dictionary<string, Shown>();
        private static WorldKind builtFor = WorldKind.None;
        private static Sprite sprite;                      // looked up again for each new world
        private static WorldMissionMuseum knownFor;        // the mission instance the known set belongs to
        private static readonly Dictionary<Guid, bool> known = new Dictionary<Guid, bool>();
        private static int missingTotal;                   // artifacts still to find at the places that have an icon
        private static float nextSync, retryAt;
        private static readonly HashSet<string> whyLogged = new HashSet<string>();   // once per world
        private static bool countLogged;

        internal static void Init(PatchGroup g)
        {
            g.Method(typeof(WorldMissionMuseum), "HasFound", typeof(GameGuid));
            g.Method(typeof(WorldMissionMuseum), "GetCollectionDataFromArtifact", typeof(GameGuid));
            g.Need(typeof(WorldMissionManager).GetMethod("GetFirstMissionByType"), "WorldMissionManager.GetFirstMissionByType<T>()");
            if (!ModMap.Available) throw new InvalidOperationException("the toolkit has no map icons on this game version");
            if (!ModMap.EntriesAvailable) throw new InvalidOperationException("the toolkit can't list the map's icons on this game version");
            LoadTable();
            if (table == null || table.Count == 0) throw new InvalidOperationException(tableProblem ?? "the artifact table is empty");

            ModConsole.Add(Plugin.Instance, "artifacts", "artifacts: how many museum artifact icons this world shows (they're a world setting)", Command);
            ModWorld.Unloading += _ => Clear(true);
            Rules.Changed += (r, now) => { if (r != Rule.ArtifactsOnMap) return; if (!now) Clear(false); nextSync = 0f; retryAt = 0f; };
            ready = true;
        }

        private static void LoadTable()
        {
            if (table != null) return;
            var rows = MapTables.Read("artifacts.tsv", "place", 12, out tableProblem);
            var list = new List<Place>();
            if (rows != null)
            {
                foreach (var c in rows)
                {
                    var guids = c[7].Split(';');
                    var names = c[8].Split(';');
                    var colls = c[9].Split(';');
                    var parsed = new List<Guid>();
                    foreach (var s in guids) if (Guid.TryParse(s, out var gd)) parsed.Add(gd);
                    if (!MapTables.TryPoint(c[2], c[3], c[4], out var pos) || parsed.Count != guids.Length || names.Length != guids.Length || colls.Length != guids.Length)
                    {
                        tableProblem = "artifacts.tsv: a bad row: " + c[0];
                        list.Clear();
                        break;
                    }
                    list.Add(new Place { Id = c[0], World = c[1], Pos = pos, Kind = c[5], Hint = c[6], Since = c[11] == "-" ? null : Version.Parse(c[11]), Guids = parsed.ToArray(), Names = names, Collections = colls });
                }
            }
            table = list;
        }

        // ================================================================== sync

        /// <summary>Called every frame by the plugin; works once a second.</summary>
        internal static void Tick()
        {
            if (!ready || Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 1f;
            try { Sync(); }
            catch (Exception e) { Plugin.L.LogOnce("artifacts:sync", "Artifacts: keeping the icons up to date failed: " + e, BepInEx.Logging.LogLevel.Error); }
        }

        private static void Sync()
        {
            if (!Rules.On(Rule.ArtifactsOnMap)) { if (icons.Count > 0 || builtFor != WorldKind.None) Clear(false); return; }
            var kind = ModWorld.Kind;
            if (kind != WorldKind.Island && kind != WorldKind.Space) { if (icons.Count > 0 || builtFor != WorldKind.None) Clear(false); return; }
            if (builtFor != kind) { Clear(false); builtFor = kind; sprite = null; }
            if (Time.unscaledTime < retryAt) return;

            string why = Update(kind);
            if (why == null) return;
            if (whyLogged.Add(why)) Plugin.L.LogInfo("Artifacts: no icons yet: " + why);
            retryAt = Time.unscaledTime + 3f;
        }

        /// <summary>One pass: makes, replaces and removes icons to match what this world has found. Returns why it can't yet, or null.</summary>
        private static string Update(WorldKind kind)
        {
            string world = kind == WorldKind.Space ? "Space" : "Island";
            if (!sprite)
            {
                string name = kind == WorldKind.Space ? SpaceSprite : IslandSprite;
                sprite = MapTables.FindSprite(name);
                if (!sprite) return $"the game's \"{name}\" icon isn't on the map yet";
            }
            var mgr = UnitySingleton<WorldMissionManager>.GetRawInstance();
            var museum = mgr ? mgr.GetFirstMissionByType<WorldMissionMuseum>() : null;
            if (!museum) return "this world has no museum mission yet";
            if (museum != knownFor) { knownFor = museum; known.Clear(); }

            var gameVersion = GameInfo.Version;
            int missing = 0, made = 0;
            foreach (var p in table)
            {
                if (p.World != world) continue;
                if (p.Since != null && gameVersion != null && gameVersion < p.Since) continue;   // not in this older build's scenes
                var names = new List<string>();
                var left = new List<Guid>();
                var colls = new List<string>();
                for (int i = 0; i < p.Guids.Length; i++)
                {
                    var gd = p.Guids[i];
                    if (!known.TryGetValue(gd, out var isKnown)) known[gd] = isKnown = museum.GetCollectionDataFromArtifact(gd.ToGame()) != null;
                    if (!isKnown || museum.HasFound(gd.ToGame())) continue;
                    names.Add(p.Names[i]);
                    left.Add(gd);
                    if (!colls.Contains(p.Collections[i])) colls.Add(p.Collections[i]);
                }
                missing += names.Count;
                icons.TryGetValue(p.Id, out var have);
                if (names.Count == 0)
                {
                    if (have != null) { Dispose(have); icons.Remove(p.Id); }
                    continue;
                }
                string title, text;
                Describe(p, names, colls, out title, out text);
                string key = title + "\n" + text;
                if (have != null && have.Key == key && have.Icon.Active) continue;   // an icon that has ended (its world went) is made again
                if (have != null) { Dispose(have); icons.Remove(p.Id); }
                var icon = ModMap.Add(Plugin.Instance, p.Id, p.Pos, sprite, new ModMapIconOptions { Title = title, Description = text, ShowTo = null });
                if (icon.Error != null)
                {
                    Plugin.L.LogOnce("artifacts:add:" + p.Id, "Artifacts: the icon for " + p.Id + " couldn't be added: " + icon.Error, BepInEx.Logging.LogLevel.Warning);
                    continue;
                }
                icons[p.Id] = new Shown { Icon = icon, Key = key, Missing = left };
                made++;
            }
            missingTotal = icons.Values.SelectMany(s => s.Missing).Distinct().Count();   // Coral has two places
            if (made > 0) ClientMark.Note("Cheats Menu's museum artifacts on the map showed icons");   // the icons come from this machine's own record
            if (!countLogged)
            {
                countLogged = true;
                Plugin.L.LogInfo($"Artifacts: {icons.Count} icons for {missingTotal} artifacts not found yet ({world})");
            }
            return null;
        }

        /// <summary>The icon's title and the text under it. Few artifacts: their names. Many: the count, with the names listed below.</summary>
        private static void Describe(Place p, List<string> names, List<string> colls, out string title, out string text)
        {
            int n = names.Count;
            string coll = "Collection: " + string.Join(", ", colls.ToArray()) + ".";
            if (p.Kind == "vendor")
            {
                title = $"{p.Hint}: {n} artifact{(n == 1 ? "" : "s")} left";
                text = $"Treasure maps: {n} left. {coll} Missing: {string.Join(", ", names.ToArray())}.";
                return;
            }
            string hint = p.Hint + ".";
            if (n <= 3) { title = string.Join(", ", names.ToArray()); text = $"{coll} {hint}"; }
            else { title = n + " artifacts"; text = $"{coll} {hint} Missing: {string.Join(", ", names.ToArray())}."; }
        }

        private static void Dispose(Shown s) { try { s.Icon.Dispose(); } catch { } }

        /// <summary>Removes every icon. <paramref name="newWorld"/>: also forget what was logged for this world and the sprite.</summary>
        private static void Clear(bool newWorld)
        {
            foreach (var s in icons.Values) Dispose(s);
            icons.Clear();
            missingTotal = 0;
            builtFor = WorldKind.None;
            if (newWorld) { sprite = null; knownFor = null; known.Clear(); whyLogged.Clear(); countLogged = false; retryAt = 0f; }
        }

        // ================================================================== state (the console, the self-test)

        /// <summary>How many icons exist now.</summary>
        internal static int IconCount => icons.Count;

        /// <summary>The place ids that have an icon now.</summary>
        internal static string[] IconPlaces => icons.Keys.ToArray();

        /// <summary>How many artifacts the icons stand for.</summary>
        internal static int MissingCount => missingTotal;

        /// <summary>The title an icon was added with, or null.</summary>
        internal static string TitleOf(string placeId) => icons.TryGetValue(placeId, out var s) ? s.Key.Split('\n')[0] : null;

        private static void Command(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("Not in a world."); return; }
            if (!Rules.On(Rule.ArtifactsOnMap))
            {
                call.Reply("Museum artifacts on the map is off in this world. Turn it on in Pause > Mods > This world > Cheats Menu, or with the config command.");
                return;
            }
            call.Reply(icons.Count == 0
                ? "Museum artifacts on the map: on, but there are no icons yet (see the log)."
                : $"Museum artifacts on the map: {icons.Count} icons for {missingTotal} artifacts this world hasn't found.");
        }
    }
}
