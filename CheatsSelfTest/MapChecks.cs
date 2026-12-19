// Museum artifacts and uncaught fish on the map (ST_ARTIFACTS=1 -> config key Artifacts, ST_FISH=1 -> Fish). The expected icons are worked
// out here from the mod's own tables and the game's live state (found artifacts, caught fish), by code of its own, and compared with the
// icons that really are on the map (the toolkit's ModMap.Entries, not the mod's own bookkeeping). The only thing written is one museum
// "found" flag, set in memory and put back (never saved by this test); fish are read only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ModdingToolkit;
using UnityEngine;

namespace CheatsSelfTest
{
    public partial class SelfTest
    {
        // The tables' sizes (tools/mapdata/gen.py prints them). Update with the table, on purpose.
        private const int ArtifactPlacesIsland = 36;
        private const int ArtifactPlacesSpace = 12;
        private const int FishPoints = 12;

        private const int ResW = 1280, ResH = 720;

        /// <summary>Harmony postfix on SaveGraphicsData.PostLoad (the game's only Screen.SetResolution): the run is a 1280x720 window
        /// whatever the copy's Graphics.sav says. The save itself isn't changed.</summary>
        private static void ResolutionPostfix() => Screen.SetResolution(ResW, ResH, FullScreenMode.Windowed);

        private void ForceWindow()
        {
            // Game Pass: a window size change crashes the game natively later on (the toolkit's self-test found it), so the run
            // keeps the copy's own size there.
            if (GamePass) { L.LogInfo("[selftest] Game Pass: the window size isn't forced"); return; }
            try
            {
                var post = HarmonyLib.AccessTools.Method(typeof(SaveGraphicsData), nameof(SaveGraphicsData.PostLoad));
                if (post == null) { L.LogWarning("[selftest] SaveGraphicsData.PostLoad not found; the window size isn't forced"); return; }
                new HarmonyLib.Harmony(Guid).Patch(post, postfix: new HarmonyLib.HarmonyMethod(typeof(SelfTest), nameof(ResolutionPostfix)));
                ResolutionPostfix();
            }
            catch (Exception e) { L.LogWarning("[selftest] forcing the window size failed: " + e.Message); }
        }

        private sealed class MapRow { public string Id, World, Area, Since; public float X, Z; public Guid[] Guids = new Guid[0]; }

        /// <summary>A table the mod embeds, read from its assembly: the rows after the header, split on tabs.</summary>
        private static List<string[]> ModTable(string file)
        {
            var asm = Type.GetType("CheatsMenu.Artifacts, CheatsMenu")?.Assembly;
            var res = asm?.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(file, StringComparison.Ordinal));
            var rows = new List<string[]>();
            if (res == null) return rows;
            using (var r = new StreamReader(asm.GetManifestResourceStream(res), Encoding.UTF8))
            {
                string line; bool header = false;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    if (!header) { header = true; continue; }
                    rows.Add(line.TrimEnd('\r').Split('\t'));
                }
            }
            return rows;
        }

        private static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        private static List<MapRow> ArtifactRows() =>
            ModTable("artifacts.tsv").Select(c => new MapRow { Id = c[0], World = c[1], X = Num(c[2]), Z = Num(c[4]), Guids = c[7].Split(';').Select(System.Guid.Parse).ToArray(), Area = c[10] == "none" || c[10] == "-" ? null : c[10], Since = c[11] == "-" ? null : c[11] }).ToList();

        private static List<MapRow> FishRows() =>
            ModTable("fish-areas.tsv").Select(c => new MapRow { Id = c[0], World = c[1], X = Num(c[2]), Z = Num(c[4]), Area = c[5] }).ToList();

        /// <summary>The icons Cheats Menu has on the map now: place id (fish: the id after "Fish ") to the icon's title.</summary>
        private static Dictionary<string, string> ModIcons(bool fish)
        {
            var d = new Dictionary<string, string>();
            foreach (var e in ModMap.Entries)
            {
                var ic = e?.ModIcon;
                if (ic == null || !e.Active || ic.Mod == null || ic.Mod.Info.Metadata.GUID != ModGuid) continue;
                if (ic.Name.StartsWith("Fish ") != fish) continue;
                d[fish ? ic.Name.Substring(5) : ic.Name] = e.Title ?? "";
            }
            return d;
        }

        private static string Ids(IEnumerable<string> ids) => string.Join(", ", ids.OrderBy(x => x).ToArray());

        private static WorldMissionMuseum Museum() { var m = UnitySingleton<WorldMissionManager>.GetRawInstance(); return m ? m.GetFirstMissionByType<WorldMissionMuseum>() : null; }

        /// <summary>The places of this world that should have an icon: at least one artifact this museum knows and hasn't found.</summary>
        private static List<string> ExpectedArtifactPlaces(WorldMissionMuseum museum, List<MapRow> rows) =>
            rows.Where(r => r.Guids.Any(g => museum.GetCollectionDataFromArtifact(g.ToGame()) != null && !museum.HasFound(g.ToGame()))).Select(r => r.Id).ToList();

        // A found flag set in memory by the check and not yet put back. Finish() puts it back too: a Guard that times out skips finally blocks.
        private WorldMissionMuseum _pendingMuseum;
        private Guid _pendingGuid;

        private void RevertPendingFound()
        {
            var m = _pendingMuseum;
            _pendingMuseum = null;
            if (m) { try { m.SetFound(null, false, _pendingGuid.ToGame()); L.LogInfo("[selftest] put the pending found flag back"); } catch (Exception e) { L.LogError("[selftest] putting the found flag back failed: " + e.Message); } }
        }

        /// <summary>Game 0.9.6.5 has no Lab and Temple 04 artifacts; every later build has all of them.</summary>
        private static bool OldGame()
        {
            var v = GameInfo.Version;
            if (v != null) return v < new Version(1, 0);
            return Application.version.StartsWith("0.");
        }

        private IEnumerator ArtifactChecks(bool inSpace)
        {
            string at = inSpace ? "artifacts (Space)" : "artifacts";
            string world = inSpace ? "Space" : "Island";
            var museum = Museum();
            Check($"{at}: this world has its museum mission", museum, "no WorldMissionMuseum");
            if (!museum) yield break;
            var all = ArtifactRows();
            var rows = all.Where(r => r.World == world).ToList();
            int fixedCount = inSpace ? ArtifactPlacesSpace : ArtifactPlacesIsland;
            Check($"{at}: the table has {fixedCount} {world} places", all.Count(r => r.World == world) == fixedCount, $"{all.Count(r => r.World == world)}");
            Check($"{at}: no place is listed twice", rows.Select(r => r.Id).Distinct().Count() == rows.Count);

            // Rows newer than the running game (the Lab and Temple 04, game 1.0) get no icon on 0.9.6.5: its scenes don't have those artifacts.
            if (OldGame()) rows = rows.Where(r => r.Since == null).ToList();
            if (OldGame() && !inSpace) Check("artifacts: on 0.9.6.5 the island has 34 places that apply", rows.Count == ArtifactPlacesIsland - 2, $"{rows.Count}");
            // Not circular: the table's own artifacts, for the rows that apply, are all known to this world's museum.
            var unknown = rows.SelectMany(r => r.Guids).Distinct().Where(g => museum.GetCollectionDataFromArtifact(g.ToGame()) == null).ToList();
            Check($"{at}: every table artifact that applies to this game is known to this world's museum", unknown.Count == 0, string.Join(", ", unknown.Select(g => g.ToString()).ToArray()));

            // Fishing places: SampleArea at the point returns the fishing area the table names.
            var fishSystem = UnitySingleton<FishingSystem>.GetRawInstance();
            if (!fishSystem) fishSystem = UnityEngine.Object.FindObjectOfType<FishingSystem>(true);   // Space's may sit in a chunk that only loads near the ponds
            var fishRows = rows.Where(r => r.Area != null).ToList();
            if (fishSystem && fishRows.Count > 0)
            {
                var badArea = new List<string>();
                foreach (var r in fishRows)
                {
                    var a = fishSystem.SampleArea(new Vector3(r.X, 0f, r.Z), out _);
                    if (!a || a.name != r.Area) badArea.Add($"{r.Id} ({r.X}, {r.Z}) -> {(a ? a.name : "null")}, expected {r.Area}");
                }
                Check($"{at}: SampleArea at every fishing artifact point returns its area ({fishRows.Count} points)", badArea.Count == 0, string.Join("; ", badArea.ToArray()));
            }
            else if (fishRows.Count > 0) Skip($"{at}: SampleArea at the fishing artifact points", "no FishingSystem is loaded here (singleton or scene search); in Space it may live in a chunk near the ponds");

            var snapshot = rows.SelectMany(r => r.Guids).Distinct().ToDictionary(g => g, g => museum.HasFound(g.ToGame()));
            var expected = ExpectedArtifactPlaces(museum, rows);
            Info($"{at}: {rows.Count} places, {expected.Count} expected to show ({rows.Sum(r => r.Guids.Count(g => museum.GetCollectionDataFromArtifact(g.ToGame()) != null && !museum.HasFound(g.ToGame())))} artifacts not found)");

            if (!inSpace) { _wc.Activation.Value = true; yield return Settle(); }
            RulesAllOff();
            yield return Settle();
            yield return Wait(2f);
            Check($"{at}: with the world setting off, no icons", ModIcons(false).Count == 0, Ids(ModIcons(false).Keys));

            Rule("ArtifactsOnMap", true);
            yield return Settle();
            var w = new W();
            yield return Until(() => ModIcons(false).Count == expected.Count && !expected.Except(ModIcons(false).Keys).Any(), 12f, w);
            var got = ModIcons(false);
            Check($"{at}: with the setting on, exactly the places with something to find have an icon ({expected.Count})", got.Count == expected.Count && !expected.Except(got.Keys).Any(),
                $"{got.Count} icons; missing: {Ids(expected.Except(got.Keys))}; extra: {Ids(got.Keys.Except(expected))}");
            if (inSpace) Check("artifacts (Space): no island place has an icon", !got.Keys.Any(k => all.Any(r => r.World == "Island" && r.Id == k)), Ids(got.Keys));
            else Check("artifacts: no Space place has an icon", !got.Keys.Any(k => all.Any(r => r.World == "Space" && r.Id == k)), Ids(got.Keys));

            // One artifact that completes no collection: found in memory, its icon goes (or its text shrinks), then put back.
            Func<Guid, bool> safe = g =>
            {
                var c = museum.GetCollectionDataFromArtifact(g.ToGame());
                return c != null && !museum.HasFound(g.ToGame()) && c.GetCollectedCount() + 1 < c.GetCount() && all.Count(r => r.Guids.Contains(g)) == 1;   // never Coral (two places)
            };
            // SetFound starts the museum mission if it hasn't started (a "mission started" prompt, and a save that SetFound(false) can't undo):
            // only check the flag round trip when the mission is already going.
            bool started = museum.HasMissionStarted();
            if (!started) Info($"{at}: the museum mission hasn't started in this world, so no found flag is set");
            int saves0 = _saves;
            var single = !started ? null : rows.FirstOrDefault(r => expected.Contains(r.Id) && r.Guids.Count(g => museum.GetCollectionDataFromArtifact(g.ToGame()) != null && !museum.HasFound(g.ToGame())) == 1 && r.Guids.Any(safe));
            if (!started) Skip($"{at}: found one artifact, its icon goes", "the museum mission hasn't started (setting a flag would start it)");
            else if (single == null) Skip($"{at}: found one artifact, its icon goes", "no place with one artifact left that completes no collection");
            else
            {
                var g = single.Guids.First(safe);
                bool set = false;
                try
                {
                    set = museum.SetFound(null, true, g.ToGame());
                    if (set) { _pendingMuseum = museum; _pendingGuid = g; }
                    Check($"{at}: SetFound(true) took ({single.Id})", set);
                    var w2 = new W();
                    yield return Until(() => !ModIcons(false).ContainsKey(single.Id), 8f, w2);
                    Check($"{at}: the found artifact's icon is gone ({single.Id})", w2.ok, $"{ModIcons(false).Count} icons");
                    Check($"{at}: the other icons stay", ModIcons(false).Count == expected.Count - 1, $"{ModIcons(false).Count} icons, {expected.Count - 1} expected");
                }
                finally { if (set) RevertPendingFound(); }
                var w3 = new W();
                yield return Until(() => ModIcons(false).ContainsKey(single.Id), 8f, w3);
                Check($"{at}: put back, the icon returns ({single.Id})", w3.ok && !museum.HasFound(g.ToGame()), $"{ModIcons(false).Count} icons");
            }

            // A place with several artifacts: one found changes the icon's text, the count of icons stays.
            var multi = !started ? null : rows.FirstOrDefault(r => expected.Contains(r.Id) && r.Guids.Count(g => museum.GetCollectionDataFromArtifact(g.ToGame()) != null && !museum.HasFound(g.ToGame())) >= 2 && r.Guids.Any(safe));
            if (!started) Skip($"{at}: found one of several, the text changes", "the museum mission hasn't started");
            else if (multi == null) Skip($"{at}: found one of several, the text changes", "no place with several artifacts left that completes no collection");
            else
            {
                var g = multi.Guids.First(safe);
                string before = ModIcons(false).TryGetValue(multi.Id, out var t0) ? t0 : null;
                bool set = false;
                try
                {
                    set = museum.SetFound(null, true, g.ToGame());
                    if (set) { _pendingMuseum = museum; _pendingGuid = g; }
                    var w4 = new W();
                    yield return Until(() => ModIcons(false).TryGetValue(multi.Id, out var t) && t != before, 8f, w4);
                    Check($"{at}: one of several found, the icon is replaced with a shorter text ({multi.Id})", w4.ok && ModIcons(false).Count == expected.Count, $"'{before}' -> '{(ModIcons(false).TryGetValue(multi.Id, out var t1) ? t1 : "(none)")}', {ModIcons(false).Count} icons");
                }
                finally { if (set) RevertPendingFound(); }
                var w5 = new W();
                yield return Until(() => ModIcons(false).TryGetValue(multi.Id, out var t) && t == before, 8f, w5);
                Check($"{at}: put back, the text is as before ({multi.Id})", w5.ok, $"{(ModIcons(false).TryGetValue(multi.Id, out var t2) ? t2 : "(none)")}");
            }

            Check($"{at}: no save was written between setting and putting back the found flags", _saves == saves0, $"{_saves - saves0} saves");
            var after = rows.SelectMany(r => r.Guids).Distinct().Where(g => museum.HasFound(g.ToGame()) != snapshot[g]).ToList();
            Check($"{at}: every artifact's found state is as before the check", after.Count == 0, string.Join(", ", after.Select(g => g.ToString()).ToArray()));

            Rule("ArtifactsOnMap", false);
            yield return Settle();
            yield return Wait(1.5f);
            Check($"{at}: turning the setting off removes the icons", ModIcons(false).Count == 0, Ids(ModIcons(false).Keys));
            Rule("ArtifactsOnMap", true);
            yield return Settle();
            var w6 = new W();
            yield return Until(() => ModIcons(false).Count == expected.Count, 12f, w6);
            Check($"{at}: turned on again, the icons are back", ModIcons(false).Count == expected.Count, $"{ModIcons(false).Count} icons, {expected.Count} expected");
            Rule("ArtifactsOnMap", false);
            yield return Settle();
            RulesAllOff();
            yield return Settle();
            if (!inSpace) { _wc.Activation.Value = false; yield return Settle(); }
        }

        private IEnumerator FishChecks(bool inSpace)
        {
            string at = inSpace ? "fish (Space)" : "fish";
            if (!inSpace) { _wc.Activation.Value = true; yield return Settle(); }
            RulesAllOff();
            yield return Settle();
            var rows = FishRows();

            if (inSpace)
            {
                Rule("FishOnMap", true);
                yield return Settle();
                yield return Wait(4f);
                Check("fish (Space): nothing shows in Space with the setting on", ModIcons(true).Count == 0, Ids(ModIcons(true).Keys));
                Rule("FishOnMap", false);
                yield return Settle();
                RulesAllOff();
                yield return Settle();
                yield break;
            }

            var system = UnitySingleton<FishingSystem>.GetRawInstance();
            var mgr = UnitySingleton<WorldMissionManager>.GetRawInstance();
            var mission = mgr ? mgr.GetFirstMissionByType<WorldMissionFishing>() : null;
            Check($"{at}: the island has its fishing system and mission", system && mission, $"system {(bool)system}, mission {(bool)mission}");
            if (!(system && mission)) yield break;
            Check($"{at}: the table has {FishPoints} points", rows.Count == FishPoints, $"{rows.Count}");

            // SampleArea at each icon point returns the area the table says (this also covers builds the texture scan didn't see).
            var bad = new List<string>();
            foreach (var r in rows)
            {
                var a = system.SampleArea(new Vector3(r.X, 0f, r.Z), out _);
                if (!a || a.name != r.Area) bad.Add($"{r.Id} ({r.X}, {r.Z}) -> {(a ? a.name : "null")}, expected {r.Area}");
            }
            Check($"{at}: SampleArea at every icon point returns the area it's for", bad.Count == 0, string.Join("; ", bad.ToArray()));

            var areas = new Dictionary<string, FishAreaScriptableObject>();
            foreach (var a in system.GetAllFishingArea() ?? new FishAreaScriptableObject[0]) if (a && !areas.ContainsKey(a.name)) areas[a.name] = a;
            var noArea = rows.Where(r => !areas.ContainsKey(r.Area)).Select(r => r.Id).ToList();
            Check($"{at}: every table area is in the game's list of fishing areas", noArea.Count == 0, Ids(noArea));
            Func<FishAreaScriptableObject, int> uncaught = a =>
                a.GetAllCatchables().Where(c => c && c.IsAFish()).GroupBy(c => c.GetAssetid()).Count(gp => !mission.HasCaughtFish(gp.Key));
            var expected = new Dictionary<string, string>();
            foreach (var r in rows)
            {
                int n = areas.TryGetValue(r.Area, out var a) ? uncaught(a) : 0;
                if (n > 0) expected[r.Id] = "Uncaught fish: " + n;
            }
            Info($"{at}: {rows.Count} points, {expected.Count} expected to show: {string.Join(", ", expected.Select(kv => kv.Key + "=" + kv.Value).ToArray())}");

            yield return Wait(2f);
            Check($"{at}: with the setting off, no icons", ModIcons(true).Count == 0, Ids(ModIcons(true).Keys));
            Rule("FishOnMap", true);
            yield return Settle();
            Func<bool> same = () => { var g = ModIcons(true); return g.Count == expected.Count && expected.All(kv => g.TryGetValue(kv.Key, out var t) && t == kv.Value); };
            var w = new W();
            yield return Until(same, 12f, w);
            var got = ModIcons(true);
            Check($"{at}: with the setting on, each water with uncaught fish has an icon titled with the count ({expected.Count})", same(),
                $"got {string.Join(", ", got.Select(kv => kv.Key + "=" + kv.Value).ToArray())}");
            Check($"{at}: no artifact icon appears with only the fish setting on", ModIcons(false).Count == 0, Ids(ModIcons(false).Keys));

            Rule("FishOnMap", false);
            yield return Settle();
            yield return Wait(1.5f);
            Check($"{at}: turning the setting off removes the icons", ModIcons(true).Count == 0, Ids(ModIcons(true).Keys));
            Rule("FishOnMap", true);
            yield return Settle();
            var w2 = new W();
            yield return Until(same, 12f, w2);
            Check($"{at}: turned on again, the icons are back", same(), $"{ModIcons(true).Count} icons, {expected.Count} expected");
            Rule("FishOnMap", false);
            yield return Settle();
            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();
        }
    }
}
