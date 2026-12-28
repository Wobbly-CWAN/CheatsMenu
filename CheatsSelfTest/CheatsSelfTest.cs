// CheatsSelfTest: throwaway in-game self-test for the Cheats Menu (cwan.cheatsmenu).
// The mod is a black box: it is driven through its console commands (DebugLogConsole.ExecuteCommand) and the per-world
// activation switch; the assertions read the game's own state (money, ragdoll, drowning, noclip, speed, clock, weather,
// position, the mods menu rows). Game types are publicized, so private access compiles here.
// It runs on the test kit's SelfTestPlugin (ModdingToolkit.Testing): auto mode waits for the main menu (on Game Pass, for the
// Xbox sign-in), loads a save slot (solo, offline), runs the checks, logs PASS/FAIL/SKIP and RESULT, quits.
// Hands-on (Auto = false): F10 runs the checks where you stand. Never released.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CheatsSelfTest
{
    [BepInPlugin(Guid, "Cheats SelfTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [BepInDependency("cwan.cheatsmenu")]
    public partial class SelfTest : SelfTestPlugin
    {
        internal const string Guid = "cwan.cheatsselftest";
        internal const string ModGuid = "cwan.cheatsmenu";

        private ConfigEntry<bool> _space;
        private ConfigEntry<bool> _unlock;
        private ConfigEntry<bool> _presents;
        private ConfigEntry<bool> _minigames;
        private ConfigEntry<bool> _artifacts, _fish;
        /// <summary>True on the Game Pass build (IL2CPP): checks of what can't work there yet are SKIPs with the reason.</summary>
        private static bool GamePass => GameInfo.Flavour == BuildFlavour.GamePass;

        private static readonly string[] RuleNames = { "InfiniteMoney", "NoTimeLimits", "NoKnockout", "NoWaterDeath", "Spawning", "Noclip", "SpeedBoost", "JumpBoost", "TimeOfDay", "Weather", "ClearSpawned", "Teleport", "AddMoney", "Travel", "UnlockShopItems", "PresentsOnMap", "ArtifactsOnMap", "FishOnMap", "EasyFishing", "EasyDisco", "EasyArcade" };

        private object _mod;
        private WorldConfigFile _wc;
        private Vector3 _home;

        // The constructor, not Awake: on Game Pass a plugin isn't a MonoBehaviour. The kit binds [SelfTest] Auto, QuitWhenDone and SaveSlot.
        public SelfTest()
        {
            _space = BindConfig("SelfTest", "Space", false, "Also travel to Space and back (needs a world with the astronaut training done). Travelling saves the world: run with FULL_RESTORE=1.");
            _unlock = BindConfig("SelfTest", "Unlock", false, "Also unlock the shop items (clothes, the island's vehicles, and with Space the Space ships). It rewrites PlayerData_N.sav: run with FULL_RESTORE=1.");
            _presents = BindConfig("SelfTest", "Presents", false, "Also check presents on the map (icon counts for player 1, one present marked collected in memory only, nothing saved). With Space it checks Space too.");
            _minigames = BindConfig("SelfTest", "Minigames", false, "Also check the easy mini-games (patches applied, easy fish, disco interval, Plumbers speed). Writes nothing to the save.");
            _artifacts = BindConfig("SelfTest", "Artifacts", false, "Also check museum artifacts on the map (icons against the table and the museum's found state; one artifact marked found in memory and put back, never saved). With Space it checks Space too.");
            _fish = BindConfig("SelfTest", "Fish", false, "Also check uncaught fish on the map (read only: icons against the caught fish, SampleArea at every icon point; nothing in Space).");
            ForceWindow();
            if (_unlock.Value || _presents.Value || _artifacts.Value)
            {
                // For the whole run: a Guard that times out drops its enumerator without running finally blocks.
                _log = new LogCapture();
                BepInEx.Logging.Logger.Listeners.Add(_log);
                Edition.OnPreSave(CountSave);
            }
            // The runner's load check reads BepInEx's header in this cfg, written only when a bind adds a key: save it here.
            Config.Save();
            L.LogInfo($"[selftest] ready. Auto={Auto.Value} slot={SaveSlot.Value}. Hands-on: F10 runs the checks.");
        }

        // The kit's limits: one section is 120 s unless it says otherwise; the whole world run as the old runner allowed.
        protected override float SectionLimit => 120f;
        protected override float WorldLimit => 900f + (_space.Value ? 900f : 0f) + (_unlock.Value ? 900f : 0f) + (_artifacts.Value ? 600f : 0f) + (_fish.Value ? 300f : 0f);

        protected override IEnumerator WorldChecks() => AllChecks();

        protected override void Restore()
        {
            RevertPendingFound();
            if (_wc != null && _wc.IsLoaded) { RulesAllOff(); _wc.Activation.Value = false; }
        }

        // ================================================================== helpers on the game

        private static PlayerController Pc()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var l = UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers();
            return l != null && l.Count > 0 ? l[0] : null;
        }
        private static PlayerCharacter Ch() { var pc = Pc(); return pc ? pc.GetPlayerCharacter() : null; }
        private static PlayerCharacterMovement Mv() { var c = Ch(); return c ? c.GetPlayerCharacterMovement() : null; }
        private static Vector3 Feet()
        {
            var m = Mv();
            if (m) { var f = m.GetCenterFeetPosition(); if (f != Vector3.zero) return f; }
            var c = Ch();
            return c ? c.transform.position : Vector3.zero;
        }
        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:F1}, {1:F1}, {2:F1})", v.x, v.y, v.z);
        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { L.LogError("[selftest] command '" + line + "' threw " + e); }
        }
        /// <summary>Runs a console command and returns what it printed.</summary>
        private static string CmdText(string line)
        {
            var lines = new List<string>();
            var grab = Edition.HookUnityLog(m => lines.Add(m));
            try { Cmd(line); }
            finally { Edition.UnhookUnityLog(grab); }
            var all = string.Join("\n", lines.ToArray());
            Info("  printed: " + all.Replace("\n", " / "));
            return all;
        }
        private static void Rule(string name, bool on) => Cmd($"config cwan.cheatsmenu Rules.{name} {(on ? "on" : "off")}");
        private static void RulesAllOff() { foreach (var r in RuleNames) Rule(r, false); }

        /// <summary>The mod computes its effective rules once a frame and the speed/noclip/time commands can go through an RPC: give it a moment.</summary>
        private static IEnumerator Settle() { yield return Frames(8); yield return new WaitForSecondsRealtime(0.3f); }

        private IEnumerator EnsureAlive(string tag, Vector3? at)
        {
            var w = new W();
            Func<bool> alive = () => { var c = Ch(); return c && !c.IsDead(); };
            if (!alive())
            {
                Info($"{tag}: player dead or missing, waiting for a respawn");
                yield return Until(alive, 20f, w);
                if (!w.ok)
                {
                    var pc = Pc();
                    if (pc) pc.ClientRequestRespawn(FreemodeGamemode.RESPAWN_OPTION_DEFAULT_SPAWN_POINT);
                    yield return Until(alive, 20f, w);
                }
                Info($"{tag}: respawn {(w.ok ? "done" : "NOT done")} after {w.t:F1} s");
                if (w.ok) yield return Wait(1.5f);
            }
            if (alive() && at.HasValue)
            {
                Ch().SetPlayerPositionAndRotation(at.Value, Quaternion.identity);
                yield return Wait(2f);
            }
        }

        // ================================================================== checks

        private IEnumerator AllChecks()
        {
            var pc = Pc();
            if (pc == null || !pc.GetPlayerCharacter()) { Check("setup: local player 1 and character exist", false); yield break; }
            _mod = PluginInstance(ModGuid);
            if (!(_mod is BaseUnityPlugin modPlugin)) { Check("setup: the Cheats Menu plugin is loaded", false); yield break; }
            _wc = WorldConfig.For(modPlugin);
            var w = new W();
            yield return Until(() => _wc.IsLoaded, 30f, w);
            Check("setup: the Cheats Menu's world config is loaded", w.ok && _wc.Activation != null, $"IsLoaded {_wc.IsLoaded}, Activation {(_wc.Activation != null)}");
            if (!_wc.IsLoaded || _wc.Activation == null) yield break;
            _home = Feet();
            Info($"start: home {V(_home)}, slot {_wc.Slot}, activation {_wc.Activation.Value}");

            // Clean start: every rule off (the commands need the activation on to be accepted, maybe), activation off.
            _wc.Activation.Value = true;
            yield return Settle();
            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();

            var ch = Ch(); var pcm = Mv();
            float speed0 = pcm.GetSpeedMultiplier(), jump0 = pcm.GetJumpMultiplier();
            bool noclip0 = pcm.IsNoClipEnabled();
            float time0 = DayNightCycle.InstanceExists ? DayNightCycle.Instance.GetTimeOfDay() : -1f;
            int day0 = DayNightCycle.InstanceExists ? DayNightCycle.Instance.GetDayNum() : -1;
            var emp = pc.GetPlayerControllerEmployment();
            int money0 = emp ? emp.GetLocalMoney() : 0;
            WeatherData[] weathers = UnitySingleton<WeatherSystem>.InstanceExists ? UnitySingleton<WeatherSystem>.Instance.GetAllWeatherData() : null;
            var weather0 = weathers != null ? UnitySingleton<WeatherSystem>.Instance.GetCurrentWeatherData() : null;

            // Another mod's mark from before (Game Pass keeps a world's mod settings between runs): Cheats adds none then.
            bool offBefore = Achievements.Available && Achievements.OffInThisWorld && Achievements.OffReason.IndexOf("cheats", StringComparison.OrdinalIgnoreCase) < 0;
            yield return Guard("activation off", ActivationOff(emp), 120f);
            // The run's world may carry an earlier run's mark (realcopy-1 slot 5 does). Clear it in memory so the first-time warning
            // shows; turning the switch on below marks it again (CheatsSwitch.SetOn), and the runner puts the copy's saves back.
            var mark = KitProbe.AchievementsMark();
            if (Achievements.Available && !string.IsNullOrEmpty(mark.Value))
            {
                Info($"switch: clearing this world's earlier achievements mark for the warn-once check: '{mark.Value}'");
                mark.Value = "";
                yield return Settle();
            }
            string ask0 = KitProbe.ActivationConfirmText(_wc);
            if (!Achievements.Available || Achievements.OffInThisWorld)
                Skip("switch: the Mods window warns once in a world that still earns achievements", "the world is marked already, or achievements can't be blocked");
            else Check("switch: the Mods window warns once in a world that still earns achievements", ask0 != null && ask0.Contains("for good") && !ask0.Contains("cheats confirm"), ask0 ?? "null");
            _wc.Activation.Value = true;
            yield return Settle();
            Check("activation: turning it on sticks", _wc.Activation.Value && _wc.IsActivated);
            Check("switch: in a marked world the Mods window asks nothing", KitProbe.ActivationConfirmText(_wc) == null, KitProbe.ActivationConfirmText(_wc) ?? "null");
            Check("achievements: off in this world once cheats are on", Achievements.Available && Achievements.OffInThisWorld
                  && (offBefore || Achievements.OffReason.IndexOf("cheats", StringComparison.OrdinalIgnoreCase) >= 0), $"available {Achievements.Available}, off before {offBefore}, reason '{Achievements.OffReason}'");
            yield return Guard("cheats switch", SwitchCheck(), 60f);
            yield return Guard("infinite money", Money(emp), 120f);
            yield return Guard("add money", AddMoneyCheck(emp), 60f);
            yield return Guard("no knockout", Knockout(), 120f);
            yield return Guard("no drowning", Drowning(), 180f);
            yield return Guard("noclip, speed, jump", Sandbox(), 120f);
            yield return Guard("time", TimeCheck(), 60f);
            yield return Guard("weather", WeatherCheck(weathers), 60f);
            yield return Guard("spawn", SpawnCheck(), 90f);
            yield return Guard("big spawns", BigSpawnCheck(), 420f);
            yield return Guard("teleport", TeleportCheck(), 120f);
            yield return Guard("travel button", TravelButtonCheck(), 60f);
            yield return Guard("menu", MenuCheck(), 120f);
            yield return Guard("menu icons", IconChecks(), 120f);
            yield return Guard("world page", WorldPageCheck(), 60f);

            // ---- restore ----
            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();
            yield return EnsureAlive("restore", _home);
            pcm = Mv();
            if (pcm)
            {
                if (pcm.IsNoClipEnabled() != noclip0) pcm.SetNoClipEnabled(noclip0);
                pcm.SetSpeedMultiplier(speed0);
                pcm.SetJumpMultiplier(jump0);
            }
            if (emp) { emp.UpdateMoney(money0 - emp.GetLocalMoney()); yield return null; }
            if (DayNightCycle.InstanceExists && time0 >= 0f)
            {   // the probe's way: SetTimeOfDay to an earlier time would trigger a next day
                var d = DayNightCycle.Instance; d.startTimeOfDay = time0; d.ApplyStartTimeOfDay();
                yield return Wait(0.8f);
            }
            Check("end: every rule off, activation off", !_wc.Activation.Value && !_wc.IsActivated);
            Check("end: balance, speed, jump, noclip, clock restored",
                emp && emp.GetLocalMoney() == money0 && pcm && pcm.GetSpeedMultiplier() == speed0 && pcm.GetJumpMultiplier() == jump0 && pcm.IsNoClipEnabled() == noclip0
                && (!DayNightCycle.InstanceExists || (Mathf.Abs(DayNightCycle.Instance.GetTimeOfDay() - time0) < 3f
                    // `time 12` may have started the next day (the time check counted it); putting the clock back past
                    // midnight (270 degrees) starts one more, the game's per-frame rule
                    && DayNightCycle.Instance.GetDayNum() == day0 + _timeDays + (time0 >= 270f ? 1 : 0))),
                $"money {(emp ? emp.GetLocalMoney() : -1)} (was {money0}), speed {(pcm ? pcm.GetSpeedMultiplier() : -1)}, jump {(pcm ? pcm.GetJumpMultiplier() : -1)}, noclip {(pcm ? pcm.IsNoClipEnabled() : false)}"
                + (DayNightCycle.InstanceExists ? $", time {DayNightCycle.Instance.GetTimeOfDay():0.0} deg (was {time0:0.0}), day {DayNightCycle.Instance.GetDayNum()} (was {day0})" : ""));

            if (_unlock.Value) yield return Guard("unlock", UnlockChecks(), 900f);
            if (_presents.Value) yield return Guard("presents", PresentsChecks(false), 300f);
            if (_space.Value) yield return Guard("space", SpaceChecks(), 900f);
            if (_minigames.Value) yield return Guard("minigames", MinigameChecks(), 300f);
            if (_artifacts.Value) yield return Guard("artifacts", ArtifactChecks(false), 300f);
            if (_fish.Value) yield return Guard("fish", FishChecks(false), 300f);
        }

        // ---- Space (only with Space = true; travelling saves the world) ----

        private IEnumerator SpaceChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var tr = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            if (!tr) { Check("space: the island has its trip to Space", false); yield break; }
            if (!tr.IsRequirementsMet()) { Skip("space: travel, teleport and spawning in Space", $"slot {SaveSlot.Value} hasn't done the astronaut training"); yield break; }
            Info($"space: slot {SaveSlot.Value} has done the astronaut training");

            _wc.Activation.Value = true;
            yield return Settle();
            foreach (var r in new[] { "Travel", "Spawning", "ClearSpawned", "Teleport", "TimeOfDay", "Weather" }) Rule(r, true);
            if (_unlock.Value) Rule("UnlockShopItems", true);
            yield return Settle();

            yield return MenuRowsNow();
            var rows = _rows;
            Info("space: island menu rows: " + string.Join(" | ", rows));
            Check("space: on the island the menu offers \"Go to space\", time and weather", rows.Any(t => t.StartsWith("Go to space")) && rows.Any(t => t.StartsWith("Time of day")) && rows.Any(t => t.StartsWith("Weather")), string.Join(" | ", rows));

            // There.
            yield return TravelAndWait("there", LoadScene.Space);
            if (gi.GetActiveLoadScene() != LoadScene.Space) yield break;
            float asked = Time.realtimeSinceStartup;
            yield return Shot("space-arrived");

            yield return MenuRowsNow();
            rows = _rows;
            Info("space: Space menu rows: " + string.Join(" | ", rows));
            Check("space: in Space the menu offers \"Back to the island\" and no time or weather", rows.Any(t => t.StartsWith("Back to the island")) && !rows.Any(t => t.StartsWith("Time of day")) && !rows.Any(t => t.StartsWith("Weather")), string.Join(" | ", rows));

            // The menu's Add money under Infinite money: the toolkit must read Space's real balance, not the floor.
            Rule("AddMoney", true);
            Rule("InfiniteMoney", true);
            yield return Settle();
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) Check("space: with Infinite money on, Add money +100 says it added 100", false, "no local player");
            else
            {
                var log = new LogCapture();
                BepInEx.Logging.Logger.Listeners.Add(log);
                ModMenu.Open(player);
                yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
                yield return new WaitForSecondsRealtime(1f);
                KitProbe.OpenEntry(player, "Cheats");
                yield return Frames(3);
                bool sub = KitProbe.Press(player, "Add money");
                yield return Frames(3);
                bool pressed = sub && KitProbe.Press(player, "+100");
                yield return Frames(3);
                ModMenu.Close(player);
                yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
                BepInEx.Logging.Logger.Listeners.Remove(log);
                var added = log.Since(0).Where(l => l.Contains("Added ")).ToList();
                Check("space: with Infinite money on, Add money +100 says it added 100", added.Any(l => l.Contains("Added 100 to ")), $"pressed {pressed}; {string.Join(" | ", added)}");
            }
            Rule("InfiniteMoney", false);
            yield return Settle();

            // Teleport a few metres along the station floor (refused everywhere in Space before 0.1.3).
            var start = Feet();
            var target = start + new Vector3(6f, 0f, 6f);
            Cmd($"tp {target.x.ToString("0.0", CultureInfo.InvariantCulture)} {start.y.ToString("0.0", CultureInfo.InvariantCulture)} {target.z.ToString("0.0", CultureInfo.InvariantCulture)}");
            var wt = new W();
            yield return Until(() => Flat(Feet(), target) < 7.5f && Flat(Feet(), start) > 2f, 12f, wt);
            Check("space: `tp` near the arrival spot lands there", wt.ok, $"from {V(start)} to {V(Feet())}, target {V(target)}");

            // Every Space vehicle, one at a time (cleared in between, so the overlap vanish can't hide a failure).
            var sm = UnityEngine.Object.FindObjectOfType<SandboxManager>();
            Func<int> count = () => sm ? SpawnedCount(sm) : -1;
            var keys = SpaceCatalogKeys();
            Check("space: the mod's catalog lists Space vehicles", keys.Count > 0, $"{keys.Count}: {string.Join(", ", keys)}");
            int ok = 0; var failed = new List<string>();
            foreach (var key in keys)
            {
                Cmd("clearspawned");
                yield return Until(() => count() == 0, 8f, new W());
                Cmd("spawn " + key);
                var ws = new W();
                yield return Until(() => count() > 0, 15f, ws);
                if (ws.ok) ok++; else failed.Add(key);
                yield return Wait(1.5f);
                if (key == keys[0]) yield return Shot("space-vehicle");
            }
            Check("space: every Space vehicle spawns in Space", failed.Count == 0, $"{ok}/{keys.Count} spawned; failed: {string.Join(", ", failed)}");
            Cmd("clearspawned");
            yield return Until(() => count() == 0, 8f, new W());

            if (_unlock.Value) yield return SpaceShipsUnlock();
            if (_presents.Value)
            {
                yield return Guard("presents (Space)", PresentsChecks(true), 300f);
                // PresentsChecks ends with every rule off; the trip back needs Travel again.
                Rule("Travel", true);
                yield return Settle();
            }
            if (_artifacts.Value || _fish.Value)
            {
                if (_artifacts.Value) yield return Guard("artifacts (Space)", ArtifactChecks(true), 300f);
                if (_fish.Value) yield return Guard("fish (Space)", FishChecks(true), 120f);
                Rule("Travel", true);   // the checks end with every rule off
                yield return Settle();
            }

            // Back (the mod's 30 s cooldown counts from the first request).
            float wait = 31f - (Time.realtimeSinceStartup - asked);
            if (wait > 0f) yield return Wait(wait);
            yield return TravelAndWait("back", LoadScene.WobblyIsland);

            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();
        }

        /// <summary>`travel`, then Yes on the game's own prompt, then wait for the scene and the player.</summary>
        private IEnumerator TravelAndWait(string tag, LoadScene to)
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var wp = new W();
            float tr = Time.realtimeSinceStartup;
            while (true)
            {
                Cmd("travel");
                yield return Until(() => PromptButtons().Count > 0, 10f, wp);
                if (wp.ok || Time.realtimeSinceStartup - tr >= 120f) break;
                yield return Wait(5f);
            }
            var buttons = PromptButtons();
            Check($"space: `travel` ({tag}) shows the game's own Yes/No prompt", buttons.Count >= 2, $"{buttons.Count} buttons");
            if (buttons.Count == 0) yield break;
            yield return Shot("travel-prompt-" + tag);
            buttons[0].onClick.Invoke();   // Yes comes first
            var wl = new W();
            yield return Until(() => gi.GetActiveLoadScene() == to && Pc() != null && Ch() != null, 180f, wl);
            Check($"space: travel {tag} arrives ({to})", wl.ok, $"scene {gi.GetActiveLoadScene()} after {wl.t:0} s");
            if (wl.ok) yield return Wait(15f);   // chunks and the arrival cutscene
        }

        private static List<UnityEngine.UI.Button> PromptButtons()
        {
            var list = new List<UnityEngine.UI.Button>();
            foreach (var p in UnityEngine.Object.FindObjectsOfType<UIPlayerBasedPromptBasicPrompt>())
                foreach (var b in p.GetComponentsInChildren<UnityEngine.UI.Button>())
                    if (b && b.isActiveAndEnabled && b.interactable) list.Add(b);
            return list;
        }

        private List<string> _rows = new List<string>();

        /// <summary>Opens player 1's mods menu, keeps its rows in _rows, closes it.</summary>
        private IEnumerator MenuRowsNow()
        {
            _rows = new List<string>();
            var player = Net.LocalPlayers.FirstOrDefault();
            var pc = Pc();
            if (player == null || pc == null) yield break;
            ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
            yield return new WaitForSecondsRealtime(1f);
            KitProbe.OpenEntry(player, "Cheats");   // the root lists every mod's entries; the rows are on the Cheats page
            yield return Frames(3);
            _rows = Rows(player);
            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
        }

        private static List<string> SpaceCatalogKeys()
        {
            var keys = new List<string>();
            try
            {
                var cat = Type.GetType("CheatsMenu.SpawnCatalog, CheatsMenu");
                var entries = cat?.GetMethod("Entries", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.Invoke(null, null) as IList;
                if (entries != null)
                    foreach (var e in entries)
                    {
                        var t = e.GetType(); const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                        string g = t.GetField("Group", F)?.GetValue(e) as string ?? "";
                        string k = t.GetField("Key", F)?.GetValue(e) as string;
                        if (!string.IsNullOrEmpty(k) && g.IndexOf("Space", StringComparison.OrdinalIgnoreCase) >= 0) keys.Add(k);
                    }
            }
            catch (Exception e) { Info("space: reading the catalog failed: " + e.Message); }
            return keys;
        }

        // ---- presents on the map (only with Presents = true; reads player 1's save in memory, marks one present collected there
        // and puts it back, never saves) ----

        private const System.Reflection.BindingFlags NonPublicStatic = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;

        /// <summary>The state word on the "Presents on the map" row ("ON"/"OFF"), or null when there's no such row.</summary>
        private IEnumerator PresentsChecks(bool inSpace)
        {
            string at = inSpace ? "presents (Space)" : "presents";
            var pc = Pc();
            var player = Net.LocalPlayers.FirstOrDefault();
            var mod = Type.GetType("CheatsMenu.Presents, CheatsMenu");
            var shownCount = mod?.GetMethod("ShownCount", NonPublicStatic);
            var collected = mod?.GetMethod("OnCollected", NonPublicStatic);
            Check($"{at}: player 1, and the mod's Presents class, are there", pc && player != null && shownCount != null && collected != null);
            if (!(pc && player != null && shownCount != null && collected != null)) yield break;
            Func<int> shown = () => (int)shownCount.Invoke(null, new object[] { player });

            var seenG = new HashSet<string>();
            var allList = new List<WizardPresent>();
            foreach (var d in UnityEngine.Object.FindObjectsOfType<WizardPresentData>())
                foreach (var wp in (d ? d.GetWizardPresents() : null) ?? new WizardPresent[0])
                    if (wp != null && seenG.Add(wp.presentGuidStr ?? "")) allList.Add(wp);
            var all = allList.ToArray();
            Check($"{at}: this world lists presents", all != null && all.Length > 0, $"{all?.Length ?? -1} (expected 120 on the island, 51 in Space)");
            if (all == null || all.Length == 0) yield break;
            var misc = pc.GetPlayerPersistentData()?.MiscData;
            Check($"{at}: player 1's save data is in memory", misc != null);
            if (misc == null) yield break;
            var guids = new List<System.Guid>();
            foreach (var wp in all) if (wp != null && wp.bShowOnMap && System.Guid.TryParse(wp.presentGuidStr, out var parsed)) guids.Add(parsed);
            Func<List<System.Guid>> uncollected = () => guids.Where(x => !misc.IsPresentUnlocked(x.ToGame())).ToList();
            int expected = uncollected().Count;
            Info($"{at}: {all.Length} presents, {guids.Count} show on the map, {expected} not collected by player 1");

            if (!inSpace) { _wc.Activation.Value = true; yield return Settle(); }
            RulesAllOff();
            yield return Settle();

            // A world setting now (owner, 2026-12-14): rule off, nothing shows and the Cheats page has no row for it.
            yield return Wait(2f);
            Check($"{at}: with the world setting off, no icons", shown() == 0, $"{shown()} icons");
            yield return MenuRowsNow();
            Check($"{at}: the in-game Cheats page has no \"Presents on the map\" row", !_rows.Any(t => t.StartsWith("Presents on the map")), string.Join(" | ", _rows));

            int n0 = _log.Count;
            Rule("PresentsOnMap", true);
            yield return Settle();
            yield return Wait(3f);   // Tick switches every local player on within a second
            var lines = _log.Since(n0);
            var spriteLine = lines.FirstOrDefault(l => l.Contains("present sprite:"));
            Info($"{at}: sprite case: {(spriteLine ?? "no sprite line logged (already logged earlier in this world)")}");
            bool missing = spriteLine != null && spriteLine.Contains("missing");
            if (missing)
            {
                Check($"{at}: sprite missing: no icons were added", shown() == 0, $"{shown()} icons");
                Skip($"{at}: icon counts", "the present sprite isn't available in this world (logged)");
            }
            else
            {
                int got = shown();
                Check($"{at}: with the world setting on, player 1 sees an icon for each uncollected present without switching anything", got == expected, $"{got} icons, {expected} expected");
                var countLine = lines.FirstOrDefault(l => l.Contains("Presents:") && l.Contains("shown for"));
                Check($"{at}: the mod logged \"Presents: N of M shown for <player>\"", countLine != null && countLine.Contains($"{expected} of {all.Length} shown"), countLine ?? "no line");

                // One present collected, in memory only: the save data and the mod's handler, then the save data put back.
                var todo = uncollected();
                if (todo.Count == 0) Skip($"{at}: one fewer after a present is collected", "player 1 has collected every present here");
                else
                {
                    var g = todo[0];
                    misc.UnlockPresent(g.ToGame());
                    try
                    {
                        collected.Invoke(null, new object[] { pc, g });
                        Check($"{at}: after one present is collected (in memory), one icon fewer", shown() == expected - 1, $"{shown()} icons, {expected - 1} expected");
                    }
                    finally { misc.LockPresent(g.ToGame()); }
                    Check($"{at}: that present is uncollected again in memory", !misc.IsPresentUnlocked(g.ToGame()));
                }

                Rule("PresentsOnMap", false);
                yield return Settle();
                yield return Wait(1f);
                Check($"{at}: turning the world setting off removes the icons", shown() == 0, $"{shown()} icons");
                Rule("PresentsOnMap", true);
                yield return Settle();
                yield return Wait(3f);
                Check($"{at}: turned on again, the icons are back", shown() == expected, $"{shown()} icons, {expected} expected");
                Rule("PresentsOnMap", false);
                yield return Settle();
            }
            RulesAllOff();
            yield return Settle();
            if (!inSpace) { _wc.Activation.Value = false; yield return Settle(); }
        }

        // ---- unlock shop items (only with Unlock = true; it rewrites PlayerData_N.sav, so the runner needs FULL_RESTORE=1) ----

        private sealed class ShopRow { public string Kind, Sub, Name; public Guid Guid; }

        /// <summary>The mod's shop list in use (internal; read by reflection, as the spawn catalog is).</summary>
        private static List<ShopRow> ModShopList(out string version)
        {
            var rows = new List<ShopRow>();
            version = null;
            const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var t = Type.GetType("CheatsMenu.ShopList, CheatsMenu");
            version = t?.GetProperty("ListVersion", S)?.GetValue(null) as string;
            if (t?.GetProperty("Items", S)?.GetValue(null) is IEnumerable items)
                foreach (var i in items)
                {
                    var it = i.GetType();
                    rows.Add(new ShopRow
                    {
                        Kind = it.GetField("Kind", F)?.GetValue(i)?.ToString(),
                        Sub = it.GetField("Sub", F)?.GetValue(i) as string,
                        Name = it.GetField("Name", F)?.GetValue(i) as string,
                        Guid = it.GetField("Guid", F)?.GetValue(i) is Guid g ? g : System.Guid.Empty,
                    });
                }
            return rows;
        }

        // The runtime lists, matched here on the game's catalogs without the mod's code: the clothes the game has, the vehicles of one list.
        private static List<ClothingAssetReference> ShopClothes(List<ShopRow> rows)
        {
            var cm = UnitySingleton<ClothingManager>.GetRawInstance();
            if (!cm) return new List<ClothingAssetReference>();
            cm.GetClothingReference(System.Guid.Empty.ToGame());   // bakes the catalog (0.9.6.5's per-type lookup throws before)
            var all = new Dictionary<Guid, ClothingAssetReference>();
            foreach (var type in new[] { ClothingSelectionType.Hat, ClothingSelectionType.Top, ClothingSelectionType.Bottom, ClothingSelectionType.Outfit })
                foreach (var r in Edition.Seq(cm.GetAllClothingReferences(type)))
                    if (r != null && !all.ContainsKey(r.clothingGuid.ToGuid())) all[r.clothingGuid.ToGuid()] = r;
            return rows.Where(r => r.Kind == "Clothes" && all.ContainsKey(r.Guid)).Select(r => all[r.Guid]).ToList();
        }

        private static List<VehicleAssetReference> ShopVehicles(List<ShopRow> rows, string list)
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            if (!vm) return new List<VehicleAssetReference>();
            return rows.Where(r => r.Kind == "Vehicles" && r.Sub == list).Select(r => vm.GetVehicleReference(r.Guid.ToGame())).Where(v => v != null).ToList();
        }

        private static int OwnedClothes(PlayerControllerUnlocker u, List<ClothingAssetReference> l) => l.Count(c => u.IsClothingUnlocked(c));
        private static int OwnedVehicles(PlayerControllerUnlocker u, List<VehicleAssetReference> l) => l.Count(v => u.IsVehicleUnlocked(v.vehicleGuid));

        /// <summary>Every log line, from every source, while the unlock checks run.</summary>
        private sealed class LogCapture : ILogListener
        {
            public readonly List<string> Lines = new List<string>();
            public void LogEvent(object sender, LogEventArgs e) { lock (Lines) Lines.Add(e.Data?.ToString() ?? ""); }
            // BepInEx 6 (Game Pass) asks a listener which levels it wants; BepInEx 5 ignores this.
            public LogLevel LogLevelFilter => LogLevel.All;
            public void Dispose() { }
            public List<string> Since(int n) { lock (Lines) return Lines.Skip(n).ToList(); }
            public int Count { get { lock (Lines) return Lines.Count; } }
        }

        private LogCapture _log;
        private int _saves;
        private void CountSave() => _saves++;

        // The game's own check that completes a mission once a local player owns all its rewards runs on onPersistentDataLoaded,
        // which an unlock doesn't fire. ClientSendPersistentData does on the host and offline (the RPC loops back), so missions
        // that would complete do so now. Only the loaded manager's missions: on the island, the island list.
        private static IEnumerator RunMissionChecks(PlayerController pc)
        {
            pc.ClientSendPersistentData();
            yield return Wait(3f);   // CompleteMission runs the frame after
        }

        private static HashSet<string> CompletedMissions(out int all)
        {
            var wm = UnitySingleton<WorldMissionManager>.GetRawInstance();
            var list = wm ? wm.GetAllMissions() : null;
            all = list?.Count ?? 0;
            return new HashSet<string>(list == null ? new string[0] : Edition.Seq(list).Where(m => m && m.IsCompleted()).Select(m => m.GetGuidStr() + " " + m.name));
        }

        private static Dictionary<string, string> MuseumCollections()
        {
            var d = new Dictionary<string, string>();
            var wm = UnitySingleton<WorldMissionManager>.GetRawInstance();
            if (!wm) return d;
            foreach (var mission in Edition.Seq(wm.GetAllMissions()))
            {
                var m = mission ? Edition.As<WorldMissionMuseum>(mission) : null;
                if (!m || m.collectionDatas == null) continue;
                foreach (var c in m.collectionDatas)
                    if (c) d[m.name + "/" + c.name] = $"{(c.IsUnlocked() ? "unlocked" : "locked")} {c.GetCollectedCount()}/{c.GetCount()}";
            }
            return d;
        }

        private static string Diff(HashSet<string> a, HashSet<string> b) =>
            string.Join(", ", b.Except(a).Select(x => "+" + x).Concat(a.Except(b).Select(x => "-" + x)));

        private static string Diff(Dictionary<string, string> a, Dictionary<string, string> b) =>
            string.Join(", ", a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out var x) || !b.TryGetValue(k, out var y) || x != y)
                .Select(k => $"{k}: {(a.TryGetValue(k, out var x) ? x : "none")} -> {(b.TryGetValue(k, out var y) ? y : "none")}"));

        /// <summary>`unlock &lt;kind&gt; confirm`, then wait for the mod's closing notice. Returns the log lines of the run in _runLines.</summary>
        private List<string> _runLines = new List<string>();
        private IEnumerator UnlockRun(string kind)
        {
            int n0 = _log.Count;
            Cmd($"unlock {kind} confirm");
            var w = new W();
            Func<string, bool> closing = l => l.Contains("[notice]") && !l.Contains("first.") && (l.Contains("Unlocked") || l.Contains("Stopped")
                || l.Contains("nothing was unlocked") || l.Contains("Nothing unlocked") || l.Contains("already own"));
            yield return Until(() => _log.Since(n0).Any(l => closing(l) || l.Contains("You already own")), 420f, w);
            _runLines = _log.Since(n0);
            Info($"unlock {kind}: finished {w.ok} after {w.t:0} s: {_runLines.LastOrDefault(closing) ?? "(no closing notice)"}");
            yield return Wait(1f);
        }

        private IEnumerator UnlockChecks()
        {
            var pc = Pc();
            var u = pc ? pc.GetPlayerControllerUnlocker() : null;
            if (!u) { Check("unlock: player 1's unlocker exists", false); yield break; }
            var rows = ModShopList(out var listVersion);
            Check("unlock: the mod has a shop list", rows.Count > 0, $"{rows.Count} rows, made for game {listVersion}");
            if (rows.Count == 0) yield break;
            var clothes = ShopClothes(rows);
            var island = ShopVehicles(rows, "Game");
            var ships = ShopVehicles(rows, "Space");
            Info($"unlock: list for {listVersion}: clothes {rows.Count(r => r.Kind == "Clothes")} listed, {clothes.Count} in the game, {OwnedClothes(u, clothes)} owned; "
                 + $"island vehicles {rows.Count(r => r.Kind == "Vehicles" && r.Sub == "Game")} listed, {island.Count} in the game, {OwnedVehicles(u, island)} owned; "
                 + $"Space ships {rows.Count(r => r.Kind == "Vehicles" && r.Sub == "Space")} listed, {ships.Count} in the game, {OwnedVehicles(u, ships)} owned");

            {
                _wc.Activation.Value = true;
                yield return Settle();
                RulesAllOff();
                yield return Settle();

                // Rule off: refused, nothing starts.
                int c0 = OwnedClothes(u, clothes), n0 = _log.Count;
                Cmd("unlock clothes confirm");
                yield return Wait(4f);
                Check("unlock: with the rule off, `unlock clothes confirm` is refused (nothing starts, nothing changes)",
                      OwnedClothes(u, clothes) == c0 && !_log.Since(n0).Any(l => l.Contains("starts unlocking")), $"owned {c0} -> {OwnedClothes(u, clothes)}");

                Rule("UnlockShopItems", true);
                yield return Settle();
                yield return MenuRowsNow();
                Check("unlock: with the rule on, the Cheats page has \"Unlock shop items\"", _rows.Any(t => t.StartsWith("Unlock shop items")), string.Join(" | ", _rows));

                n0 = _log.Count;
                Cmd("unlock");
                yield return Frames(3);
                var counts = _log.Since(n0).Where(l => l.Contains("listed") && l.Contains("found in the game")).ToList();
                foreach (var l in counts) Info("unlock: mod says: " + l);
                Check("unlock: `unlock` logs the catalog-match counts (listed, found in the game, owned, to unlock) for clothes and vehicles",
                      counts.Any(l => l.Contains("clothes pieces")) && counts.Any(l => l.Contains("vehicles")) && counts.All(l => l.Contains("to unlock")), string.Join(" / ", counts));

                yield return RunMissionChecks(pc);
                var missions0 = CompletedMissions(out int allMissions);
                var museum0 = MuseumCollections();
                Info($"unlock: before: {allMissions - missions0.Count} of {allMissions} world missions in this manager still open, "
                     + $"{museum0.Count(kv => kv.Value.StartsWith("locked"))} of {museum0.Count} museum collections still locked");

                // Clothes.
                int saves0 = _saves;
                yield return UnlockRun("clothes");
                var backupLine = _runLines.FirstOrDefault(l => l.Contains("backed up to "));
                string backup = backupLine == null ? null : backupLine.Substring(backupLine.IndexOf("backed up to ", StringComparison.Ordinal) + "backed up to ".Length).Trim();
                bool started = _runLines.Any(l => l.Contains("starts unlocking")), clothesStarted = started;
                int owned = OwnedClothes(u, clothes);
                Check("unlock: after `unlock clothes confirm`, every shop clothes piece the game has is owned", owned == clothes.Count, $"{owned} of {clothes.Count}");
                if (started)
                {
                    Check("unlock: the game saved before and after unlocking clothes", _saves - saves0 >= 2, $"{_saves - saves0} saves");
                    Check("unlock: the world was backed up first, and the backup folder exists",
                          backup != null && Directory.Exists(backup) && Directory.GetFiles(backup, "*", SearchOption.AllDirectories).Length > 0, backup ?? "no backup line");
                }
                else Skip("unlock: save and backup around the clothes unlock", "this character already owned every shop clothes piece");

                // Island vehicles (the island's list only; Space ships unlock in Space).
                int ships0 = OwnedVehicles(u, ships);
                saves0 = _saves;
                yield return UnlockRun("vehicles");
                started = _runLines.Any(l => l.Contains("starts unlocking"));
                owned = OwnedVehicles(u, island);
                Check("unlock: after `unlock vehicles confirm` on the island, every island shop vehicle is owned", owned == island.Count, $"{owned} of {island.Count}");
                Check("unlock: the island unlock leaves the Space ships alone", OwnedVehicles(u, ships) == ships0, $"{ships0} -> {OwnedVehicles(u, ships)} of {ships.Count}");
                if (started)
                {
                    Check("unlock: the game saved before and after unlocking vehicles", _saves - saves0 >= 2, $"{_saves - saves0} saves");
                    var lines = string.Join(" / ", _runLines.Where(l => l.Contains("backed up")));
                    if (clothesStarted) Check("unlock: one backup per slot per session (none for the second kind)", !_runLines.Any(l => l.Contains("backed up to ")), lines);
                    else Check("unlock: the world was backed up before unlocking vehicles", _runLines.Any(l => l.Contains("backed up to ")), lines);
                }

                yield return RunMissionChecks(pc);
                var missions1 = CompletedMissions(out _);
                var museum1 = MuseumCollections();
                Check("unlock: the completed world missions are the same before and after", missions0.SetEquals(missions1), Diff(missions0, missions1));
                Check("unlock: the museum collections are the same before and after", Diff(museum0, museum1).Length == 0, Diff(museum0, museum1));
                yield return Shot("unlocked");
            }
            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();
        }

        /// <summary>In Space (Space and Unlock both on): `unlock vehicles confirm` there unlocks the Space shop's ships and nothing else.</summary>
        private IEnumerator SpaceShipsUnlock()
        {
            var pc = Pc();
            var u = pc ? pc.GetPlayerControllerUnlocker() : null;
            if (!u) { Check("space unlock: player 1's unlocker exists", false); yield break; }
            var rows = ModShopList(out _);
            var island = ShopVehicles(rows, "Game");
            var ships = ShopVehicles(rows, "Space");
            if (ships.Count == 0) { Check("space unlock: the game has the Space shop's ships", false); yield break; }
            {
                int island0 = OwnedVehicles(u, island), saves0 = _saves;
                yield return RunMissionChecks(pc);
                var missions0 = CompletedMissions(out int all);
                Info($"space unlock: {OwnedVehicles(u, ships)} of {ships.Count} ships owned; {all - missions0.Count} of {all} Space-list missions still open");
                yield return UnlockRun("vehicles");
                Check("space unlock: in Space, `unlock vehicles confirm` unlocks every Space shop ship", OwnedVehicles(u, ships) == ships.Count, $"{OwnedVehicles(u, ships)} of {ships.Count}");
                Check("space unlock: it leaves the island vehicles alone", OwnedVehicles(u, island) == island0, $"{island0} -> {OwnedVehicles(u, island)}");
                if (_runLines.Any(l => l.Contains("starts unlocking"))) Check("space unlock: the game saved before and after", _saves - saves0 >= 2, $"{_saves - saves0} saves");
                yield return RunMissionChecks(pc);
                var missions1 = CompletedMissions(out _);
                Check("space unlock: the completed Space-list missions are the same before and after", missions0.SetEquals(missions1), Diff(missions0, missions1));
            }
        }

        // ---- 1. activation off ----

        private IEnumerator ActivationOff(PlayerControllerEmployment emp)
        {
            Check("activation off: the switch reads off", !_wc.Activation.Value && !_wc.IsActivated);
            if (!emp) { Check("activation off: PlayerControllerEmployment exists", false); yield break; }
            if (emp.GetLocalMoney() < 300) { emp.UpdateMoney(500); yield return null; }
            Rule("InfiniteMoney", true);
            yield return Settle();
            int b = emp.GetLocalMoney();
            emp.UpdateMoney(-100); yield return null;
            int after = emp.GetLocalMoney();
            Check("activation off: with InfiniteMoney on, a spend of 100 still lowers the balance (the cheat doesn't apply)", after == b - 100 && after < 999999, $"{b} -> {after}");
            Rule("InfiniteMoney", false);
            yield return Settle();
        }

        /// <summary>The manager's private spawned list's length, -1 without one (plain C#: game fields are properties on Game Pass).</summary>
        private static int SpawnedCount(SandboxManager sm) => sm.spawnedObjects?.Count ?? -1;

        // The top-right money counter of local player 1.
        private static string CounterText()
        {
            foreach (var h in Resources.FindObjectsOfTypeAll<UIPlayerBasedGameplayMoney>())
            {
                if (!h || !h.gameObject.scene.IsValid()) continue;
                var owner = h.playerController;
                if (owner == null || !owner.IsLocal() || owner.GetLocalPlayerid() != 0) continue;
                var t = h.moneyText;
                return t ? t.text : null;
            }
            return null;
        }

        private static void CounterShot()
        {
            try
            {
                var dir = System.IO.Path.Combine(Paths.GameRootPath, "CheatsSelfTest-shots");
                System.IO.Directory.CreateDirectory(dir);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, "money-counter-infinite.png"));
            }
            catch (Exception e) { Info("counter shot failed: " + e.Message); }
        }

        // ---- the toolkit's cheats switch ----

        /// <summary>"Cheats on in this world" and the toolkit's switch are one: each way of writing it, and the carry-over at a world load.</summary>
        private IEnumerator SwitchCheck()
        {
            _wc.Activation.Value = true;
            yield return Settle();
            Check("switch: turning the mod's setting on turns cheats on", ModCheats.On && _wc.IsActivated, $"On {ModCheats.On}, IsActivated {_wc.IsActivated}");
            Cmd("cheats off"); yield return Settle();
            Check("switch: `cheats off` turns the mod's setting off", !_wc.Activation.Value && !_wc.IsActivated && !ModCheats.On,
                $"setting {_wc.Activation.Value}, IsActivated {_wc.IsActivated}, On {ModCheats.On}");
            Cmd("cheats on"); yield return Settle();
            Check("switch: `cheats on` (the world is marked) turns the mod's setting on", _wc.Activation.Value && ModCheats.On,
                $"setting {_wc.Activation.Value}, On {ModCheats.On}");

            // Carry-over: the mod's setting on, the toolkit's switch off, as in a world from before the switch.
            var log = new LogCapture();
            BepInEx.Logging.Logger.Listeners.Add(log);
            _wc.Activation.Value = true;
            KitProbe.CheatsSetRaw(false);
            Check("switch: (setup) the raw write leaves the mod's setting on", !ModCheats.On && _wc.Activation.Value);
            KitProbe.CheatsCarryOverNow();
            yield return Frames(2);
            BepInEx.Logging.Logger.Listeners.Remove(log);
            Check("switch: a world with the mod's setting on gets cheats on (carry-over)", ModCheats.On, $"On {ModCheats.On}");
            Check("switch: the log says it was carried over", log.Lines.Any(l => l.Contains("carried over")));
        }

        // ---- the world settings page (pause > Mods > This world) ----

        private IEnumerator WorldPageCheck()
        {
            var pc = Pc();
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            var w = UnityEngine.Object.FindObjectsOfType<UICanvas>(true).FirstOrDefault(c => c && c.name == "Mods window (ModdingToolkit)");
            if (!pc || !pm || !w) { Check("page: the pause menu and the Mods window exist", false); yield break; }
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => pm.IsShowing(), 3f);
            yield return Frames(4);
            var mods = pm.GetComponentsInChildren<Button>(false).FirstOrDefault(b =>
            {
                var t = b.GetComponentInChildren<TMP_Text>(true);
                return t && string.Equals(t.text.Trim(), "Mods", StringComparison.OrdinalIgnoreCase);
            });
            if (mods) mods.onClick.Invoke();
            yield return WaitFor(() => w.gameObject.activeSelf, 3f);
            yield return Frames(3);
            var entry = w.GetComponentsInChildren<Button>(false).FirstOrDefault(b => b.name == "Mod: Cheats Menu");
            if (entry) entry.onClick.Invoke();
            yield return Frames(3);
            var rows = w.GetComponentsInChildren<UIOptionsMenuSettingBase>(false).Select(r => r.name).ToList();
            var headers = w.GetComponentsInChildren<TMP_Text>(false).Where(t => t.name.StartsWith("Header: ")).Select(t => t.name.Substring(8)).ToList();
            Check("page: the first row is \"Cheats on in this world\"", rows.FirstOrDefault() == "Row: Cheats on in this world", string.Join(" | ", rows));
            Check("page: the allow rules are under \"Allowed for players\"", headers.Contains("Allowed for players"), string.Join(" | ", headers));
            Check("page: there is an \"Allow changing money\" row", rows.Contains("Row: Allow changing money"), string.Join(" | ", rows));
            yield return Shot("cheats-world-page");
            var discard = w.GetComponentsInChildren<Button>(false).FirstOrDefault(b => b.name == "Discard Button");
            if (discard) discard.onClick.Invoke();
            yield return WaitFor(() => !w.gameObject.activeSelf, 3f);
            yield return Frames(3);
            if (pm.IsShowingPauseMenu()) pm.TogglePauseMenu(pc);
            yield return Frames(3);
        }

        // ---- add money ----

        private IEnumerator AddMoneyCheck(PlayerControllerEmployment emp)
        {
            if (!emp) { Check("add money: PlayerControllerEmployment exists", false); yield break; }
            Rule("InfiniteMoney", false);
            Rule("AddMoney", true);
            yield return Settle();
            int b = emp.GetLocalMoney();
            if (b > int.MaxValue - 1000) { Skip("add money: money +1000 adds 1000", $"the balance is already {b}"); yield break; }
            var help = CmdText("help money").Split('\n').FirstOrDefault(l => l.StartsWith("  money ")) ?? "";
            Check("add money: the money command is the toolkit's", help.TrimEnd().EndsWith("[ModdingToolkit]"), help);
            Cmd("money +1000"); yield return null; yield return null;
            int after = emp.GetLocalMoney();
            Check("add money: with the rule on, money +1000 adds 1000 to the balance", after == b + 1000, $"{b} -> {after}");
            Rule("AddMoney", false);
            yield return Settle();
            var refused = CmdText("money +1000"); yield return null; yield return null;
            int off = emp.GetLocalMoney();
            Check("add money: with the rule off, money +1000 is refused with the reason",
                off == after && refused.Contains("Changing money isn't allowed in this world."), $"{after} -> {off}: {refused}");
            Rule("AddMoney", true);
            yield return Settle();

            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) { Check("add money: a local player exists", false); yield break; }
            // ModPlayer.Money reads the real balance; GetLocalMoney shows Infinite money's floor.
            Rule("InfiniteMoney", true);
            yield return Settle();
            int? held = player.Money;
            var take = CmdText("money -100"); yield return null; yield return null;
            Check("add money: with InfiniteMoney on, money -100 is refused with the reason and the balance is unchanged",
                player.Money == held && take.Contains("Infinite money is on in this world, so money can't go down."), $"{held} -> {player.Money}: {take}");
            Rule("InfiniteMoney", false);
            yield return Settle();

            // The menu's Add money.
            int m0 = emp.GetLocalMoney();
            ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
            yield return new WaitForSecondsRealtime(1f);
            KitProbe.OpenEntry(player, "Cheats");
            yield return Frames(3);
            bool sub = KitProbe.Press(player, "Add money");
            Check("add money: with cheats on, the Cheats page has \"Add money\"", sub, string.Join(" | ", KitProbe.Labels(player)));
            yield return Frames(3);
            bool pressed = sub && KitProbe.Press(player, "+100");
            yield return Frames(3);
            Check("add money: the menu's +100 adds 100", pressed && emp.GetLocalMoney() == m0 + 100, $"pressed {pressed}, {m0} -> {emp.GetLocalMoney()}");
            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
        }

        // ---- infinite money ----

        private IEnumerator Money(PlayerControllerEmployment emp)
        {
            if (!emp) { Check("money: PlayerControllerEmployment exists", false); yield break; }
            if (emp.GetLocalMoney() < 300 && emp.GetLocalMoney() < 999999) { emp.UpdateMoney(500); yield return null; }
            Rule("InfiniteMoney", true);
            yield return Settle();
            int b = emp.GetLocalMoney();
            emp.UpdateMoney(-100); yield return null; yield return null;
            int after = emp.GetLocalMoney();
            Check("money: with InfiniteMoney on, a spend leaves the balance unchanged", after == b, $"{b} -> {after}");
            Check("money: GetLocalMoney reports at least 999999", after >= 999999, after.ToString());
            string shown = CounterText();
            Check("money: with InfiniteMoney on, the money counter shows ∞ (or the sideways 8)", shown != null && (shown.Contains("\u221E") || shown == "<rotate=90>8</rotate>"), shown ?? "no counter");
            CounterShot();
            yield return Wait(1.5f);
            Rule("InfiniteMoney", false);
            yield return Settle();
            int c = emp.GetLocalMoney();
            string back = CounterText();
            Check("money: with InfiniteMoney off again, the money counter shows the balance", back == c.ToString(), $"'{back}' vs {c}");
            if (c >= 999999) { Skip("money: rule off, a spend lowers the balance", $"the real balance is already {c}"); yield break; }
            emp.UpdateMoney(-100); yield return null; yield return null;
            int d = emp.GetLocalMoney();
            Check("money: with InfiniteMoney off, a spend lowers the balance by 100", d == c - 100, $"{c} -> {d}");
        }

        // ---- no knockout ----

        private IEnumerator Knockout()
        {
            yield return EnsureAlive("knockout", _home);
            var ch = Ch();
            var rc = ch ? ch.GetRagdollController() : null;
            if (!ch || ch.IsDead() || !rc) { Check("knockout: living player with a RagdollController", false); yield break; }
            if (rc.IsKnockedout()) yield return Recover();

            Rule("NoKnockout", true);
            yield return Settle();
            rc = Ch().GetRagdollController();
            rc.Knockout();
            yield return Wait(1.2f);
            rc = Ch().GetRagdollController();
            Check("knockout: with NoKnockout on, Knockout() leaves the player up", rc && !rc.IsKnockedout(), $"knocked out {(rc ? rc.IsKnockedout() : false)}");
            if (rc && rc.IsKnockedout()) yield return Recover();

            Rule("NoKnockout", false);
            yield return Settle();
            rc = Ch().GetRagdollController();
            rc.Knockout();
            yield return Wait(1.2f);
            rc = Ch().GetRagdollController();
            Check("knockout: with NoKnockout off, Knockout() knocks the player out", rc && rc.IsKnockedout(), $"knocked out {(rc ? rc.IsKnockedout() : false)}");
            yield return Recover();
        }

        private static IEnumerator Recover()
        {
            var w = new W();
            var rc = Ch()?.GetRagdollController();
            if (rc && rc.IsKnockedout())
            {
                yield return Wait(2.2f);   // Wakeup needs 2 s since the knockout
                rc.Wakeup(true);
                yield return Until(() => { var r = Ch()?.GetRagdollController(); return r && !r.IsKnockedout(); }, 5f, w);
                Info($"knockout: recovered {w.ok} (forced Wakeup after 2 s)");
            }
            yield return Wait(1.5f);
        }

        // ---- no drowning ----

        private struct Spot { public float x, z, surfaceY, seabedY; public Water water; public float Depth => surfaceY - seabedY; }

        private static bool TrySpot(float x, float z, float refY, out Spot s)
        {
            s = default;
            if (Mathf.Abs(x) > 1400f || Mathf.Abs(z) > 1400f) return false;
            var hits = Physics.RaycastAll(new Vector3(x, refY + 60f, z), Vector3.down, 500f, ~0, QueryTriggerInteraction.Collide);
            Water water = null; float surf = 0f;
            foreach (var h in hits.OrderBy(a => a.distance))
            {
                if (water == null)
                {
                    var w = h.collider.GetComponentInParent<Water>();
                    if (w != null && w.IsDeep() && h.collider.isTrigger) { water = w; surf = h.point.y; continue; }
                }
                if (h.collider.isTrigger) continue;
                if (h.collider.attachedRigidbody != null || h.collider.GetComponentInParent<PlayerCharacter>() != null) continue;
                if (water == null) return false;   // solid ground before any water: land
                s = new Spot { x = x, z = z, surfaceY = surf, seabedY = h.point.y, water = water };
                return s.Depth >= 4f;
            }
            return false;
        }

        private static float HeadDepth(PlayerCharacterMovement m, Water w)
        {
            if (!m || !m.head || !w) return float.NaN;
            var a = w.GetWaterAnchorTransform();
            return a ? a.position.y - m.head.transform.position.y : float.NaN;
        }

        private static void PlaceUnderwater(PlayerCharacter ch, Spot s, float headDepth)
        {
            var m = ch.GetPlayerCharacterMovement();
            float off = m.head ? m.head.transform.position.y - Feet().y : 1.6f;
            ch.SetPlayerPositionAndRotation(new Vector3(s.x, s.surfaceY - headDepth - off, s.z), ch.transform.rotation);
        }

        private IEnumerator Drowning()
        {
            yield return EnsureAlive("drowning", _home);
            var ch = Ch();
            if (!ch || ch.IsDead()) { Skip("drowning: needs a living player", "player not alive"); yield break; }
            // The sea at (-600, -600): the chunks there may not be loaded, so move a little closer first and look from above.
            Spot spot = default; bool found = false;
            Vector3 target = new Vector3(-600f, _home.y + 30f, -600f);
            ch.SetPlayerPositionAndRotation(target, Quaternion.identity);
            for (int i = 0; i < 6 && !found; i++)
            {
                yield return Wait(1f);
                ch = Ch();
                if (ch && ch.IsDead()) break;
                foreach (var dxz in new[] { Vector2.zero, new Vector2(20, 0), new Vector2(-20, 0), new Vector2(0, 20), new Vector2(0, -20), new Vector2(40, 40) })
                    if (TrySpot(-600f + dxz.x, -600f + dxz.y, Feet().y, out spot)) { found = true; break; }
                if (ch && !ch.IsDead()) ch.SetPlayerPositionAndRotation(target, Quaternion.identity);   // hold it up while the sea loads
            }
            if (!found)
            {
                Skip("drowning: no deep water found at (-600, -600)", $"raycasts from above found no deep Water trigger over a seabed 4 m or more below; player at {V(Feet())}");
                yield return EnsureAlive("drowning end", _home);
                yield break;
            }
            Info($"drowning: deep water at ({spot.x:F0}, {spot.z:F0}) surface {spot.surfaceY:F1} seabed {spot.seabedY:F1} depth {spot.Depth:F1} m");
            Rule("NoWaterDeath", true);
            yield return Settle();
            ch = Ch();
            if (!ch || ch.IsDead()) { Check("drowning: player alive before going under", false); yield break; }
            var mv = ch.GetPlayerCharacterMovement();
            PlaceUnderwater(ch, spot, 3f);
            float t0 = Time.realtimeSinceStartup, minD = 999f, maxD = -999f; bool died = false, ever = false;
            while (Time.realtimeSinceStartup - t0 < 8f)
            {
                ch = Ch(); mv = Mv();
                if (!ch || !mv) { died = true; break; }
                float hd = HeadDepth(mv, spot.water);
                if (!float.IsNaN(hd)) { minD = Mathf.Min(minD, hd); maxD = Mathf.Max(maxD, hd); }
                if (mv.bDrowning) ever = true;
                if (ch.IsDead()) { died = true; break; }
                // hold the head at 3 m so a float to the surface can't make this pass for free
                if (Time.frameCount % 12 == 0 && !float.IsNaN(hd) && Mathf.Abs(hd - 3f) > 0.3f) PlaceUnderwater(ch, spot, 3f);
                yield return null;
            }
            ch = Ch();
            bool alive = ch && !ch.IsDead() && !died;
            if (alive) yield return Shot("drowning-underwater");
            if (alive && maxD < 1f) Skip("drowning: alive after 8 s with NoWaterDeath on", $"the head was never under water (head depth min {minD:F2}, max {maxD:F2}), so this proves nothing");
            else Check("drowning: with NoWaterDeath on, alive after 8 s with the head under water", alive, $"{(alive ? "alive" : "dead")}, head depth min {minD:F2} max {maxD:F2}, bDrowning seen {ever}");
            Skip("drowning: rule off drowns the player", "the probe already proved vanilla drowns");
            Rule("NoWaterDeath", false);
            yield return Settle();
            yield return EnsureAlive("drowning end", _home);
        }

        // ---- noclip, speed, jump ----

        private IEnumerator Sandbox()
        {
            yield return EnsureAlive("sandbox", null);
            var pcm = Mv();
            if (!pcm) { Check("sandbox: player character exists", false); yield break; }
            var w = new W();

            Rule("Noclip", true);
            yield return Settle();
            bool before = pcm.IsNoClipEnabled();
            Cmd("noclip");
            yield return Until(() => Mv().IsNoClipEnabled() != before, 4f, w);
            Check("noclip: with the rule on, `noclip` turns noclip on", w.ok && Mv().IsNoClipEnabled(), $"IsNoClipEnabled {before} -> {Mv().IsNoClipEnabled()} after {w.t:F1} s");
            Rule("Noclip", false);
            yield return Until(() => !Mv().IsNoClipEnabled(), 4f, w);
            Check("noclip: turning the Noclip rule off turns noclip off", w.ok && !Mv().IsNoClipEnabled(), $"IsNoClipEnabled {Mv().IsNoClipEnabled()} after {w.t:F1} s");

            Rule("SpeedBoost", true);
            yield return Settle();
            Cmd("speed 2");
            yield return Until(() => Mathf.Abs(Mv().GetSpeedMultiplier() - 2f) < 0.01f, 4f, w);
            Check("speed: `speed 2` gives a multiplier of 2", w.ok, $"GetSpeedMultiplier {Mv().GetSpeedMultiplier()}");
            Cmd("speed 50");
            yield return Wait(1f);
            float s50 = Mv().GetSpeedMultiplier();
            Check("speed: `speed 50` is clamped to at most 3 (and went up)", s50 <= 3.001f && s50 > 2.01f, $"GetSpeedMultiplier {s50}");
            Rule("SpeedBoost", false);
            yield return Until(() => Mathf.Abs(Mv().GetSpeedMultiplier() - 1f) < 0.01f, 4f, w);
            Check("speed: turning SpeedBoost off resets the multiplier to 1", w.ok, $"GetSpeedMultiplier {Mv().GetSpeedMultiplier()}");

            Rule("JumpBoost", true);
            yield return Settle();
            Cmd("jump 2");
            yield return Until(() => Mathf.Abs(Mv().GetJumpMultiplier() - 2f) < 0.01f, 4f, w);
            Check("jump: `jump 2` gives a multiplier of 2", w.ok, $"GetJumpMultiplier {Mv().GetJumpMultiplier()}");
            Rule("JumpBoost", false);
            yield return Until(() => Mathf.Abs(Mv().GetJumpMultiplier() - 1f) < 0.01f, 4f, w);
            Check("jump: turning JumpBoost off resets the multiplier to 1", w.ok, $"GetJumpMultiplier {Mv().GetJumpMultiplier()}");
        }

        // ---- time ----

        private int _timeDays;   // days the `time 12` step moved the clock on (0 or 1)

        private IEnumerator TimeCheck()
        {
            if (!DayNightCycle.InstanceExists) { Check("time: DayNightCycle exists", false); yield break; }
            var d = DayNightCycle.Instance;
            float t0 = d.GetTimeOfDay();
            Rule("TimeOfDay", true);
            yield return Settle();
            int dayBefore = d.GetDayNum();
            float tBefore = d.GetTimeOfDay();
            Cmd("time 12");
            yield return Wait(1.5f);
            float t1 = d.GetTimeOfDay();
            // The game's rule (DayNightCycle.SetTimeOfDay): going back to an earlier time before midnight (270 degrees)
            // starts the next day, like sleeping. After midnight the day has already moved on, so noon doesn't again.
            _timeDays = d.GetDayNum() - dayBefore;
            Check("time: `time 12` gives noon (90 degrees)", Mathf.Abs(t1 - 90f) < 3f, $"{t0:F1} -> {t1:F1} deg, '{d.GetTimeString()}'");
            Check("time: the day moves on only when noon was earlier than the clock and it was before midnight",
                  _timeDays == (tBefore > 90f && tBefore < 270f ? 1 : 0) || Mathf.Abs(tBefore - 90f) < 0.5f,
                  $"{tBefore:F1} deg before, day {dayBefore} -> {d.GetDayNum()}");
            Rule("TimeOfDay", false);
            yield return Settle();
            // restored at the end of the run, the probe's way (ApplyStartTimeOfDay: no next-day trigger)
        }

        // ---- weather ----

        private IEnumerator WeatherCheck(WeatherData[] all)
        {
            if (GamePass)
            {
                // The game's weather call takes a float? (Il2CppInterop #240: Nullable arguments can't be passed yet), so the mod
                // marks the rule unavailable there and the test can't put the weather back either.
                Skip("weather: `weather <n>` changes the weather", "Game Pass: Il2CppInterop can't pass the Nullable argument of ServerSetWeatherByIndex (#240)");
                yield break;
            }
            if (!UnitySingleton<WeatherSystem>.InstanceExists || all == null) { Check("weather: WeatherSystem exists", false); yield break; }
            var ws = UnitySingleton<WeatherSystem>.Instance;
            var orig = ws.GetCurrentWeatherData();
            int origIdx = Array.IndexOf(all, orig);
            int want = 1;
            if (want == origIdx || want >= all.Length || all[want] == null || all[want].data == null) want = Enumerable.Range(0, all.Length).FirstOrDefault(i => i != origIdx && all[i] != null && all[i].data != null);
            Rule("Weather", true);
            yield return Settle();
            if (want == 1) Cmd("weather 1"); else Cmd("weather " + want);
            yield return Wait(1.5f);
            var cur = ws.GetCurrentWeatherData();
            int curIdx = Array.IndexOf(all, cur);
            Check($"weather: `weather {want}` changes the weather index", curIdx == want && curIdx != origIdx, $"{origIdx} -> {curIdx} (asked {want}{(want == 1 ? "" : ", 1 was the current one")})");
            Rule("Weather", false);
            yield return Settle();
            if (origIdx >= 0) { ws.ServerSetWeatherByIndex(origIdx, true); yield return Wait(1f); }
            Info($"weather: restored to {origIdx}, now {Array.IndexOf(all, ws.GetCurrentWeatherData())}");
        }

        // ---- spawning (the host's SandboxManager, through the mod's catalog and the gated vanilla RPC) ----

        private IEnumerator SpawnCheck()
        {
            yield return EnsureAlive("spawn", _home);
            var sm = UnityEngine.Object.FindObjectOfType<SandboxManager>();
            if (!sm) { Check("spawn: the scene's SandboxManager and its spawned list exist", false, "no manager"); yield break; }
            Func<int> count = () => SpawnedCount(sm);

            // A prop from the mod's own catalog (internal), so the check works whatever the game version calls things.
            string key = null, name = null, group = null; int total = 0;
            try
            {
                var cat = Type.GetType("CheatsMenu.SpawnCatalog, CheatsMenu");
                var entries = cat?.GetMethod("Entries", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.Invoke(null, null) as IList;
                total = entries?.Count ?? 0;
                if (entries != null)
                    foreach (var e in entries)
                    {
                        var t = e.GetType(); const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                        string g = t.GetField("Group", F)?.GetValue(e) as string;
                        if (key != null && !string.Equals(g, "Props", StringComparison.OrdinalIgnoreCase)) continue;
                        key = t.GetField("Key", F)?.GetValue(e) as string; name = t.GetField("Name", F)?.GetValue(e) as string; group = g;
                        if (string.Equals(g, "Props", StringComparison.OrdinalIgnoreCase)) break;
                    }
            }
            catch (Exception e) { Info("spawn: reading the catalog failed: " + e.Message); }
            Check("spawn: the mod's catalog lists things to spawn", total > 0 && !string.IsNullOrEmpty(key), $"{total} entries, picked '{name}' ({group}, key {key})");
            if (string.IsNullOrEmpty(key)) yield break;

            Rule("Spawning", false);
            yield return Settle();
            int c0 = count();
            Cmd("spawn " + key);
            yield return Wait(3f);
            Check("spawn: with the Spawning rule off, `spawn` spawns nothing", count() == c0, $"spawned {c0} -> {count()}");

            Rule("Spawning", true);
            yield return Settle();
            Cmd("spawn " + key);
            var w = new W();
            yield return Until(() => count() > c0, 15f, w);
            Check($"spawn: with the rule on, `spawn {key}` spawns it", w.ok, $"spawned {c0} -> {count()} after {w.t:0.0} s");
            yield return Shot("spawned");

            Rule("ClearSpawned", true);
            yield return Settle();
            Cmd("clearspawned");
            var w2 = new W();
            yield return Until(() => count() == 0, 10f, w2);
            Check("spawn: `clearspawned` removes what was spawned", w2.ok, $"spawned {count()} after {w2.t:0.0} s");
            Rule("ClearSpawned", false);
            Rule("Spawning", false);
            yield return Settle();
        }

        /// <summary>The boats and the longest vehicles, spawned facing four ways on the flat and uphill on a slope: clear of the player, not in the ground.</summary>
        private IEnumerator BigSpawnCheck()
        {
            if (GamePass) { Skip("big spawns: boats and long vehicles land clear of the player", "the spawn hook is off on Game Pass, so the game's own placement stays"); yield break; }
            yield return EnsureAlive("big spawns", _home);
            var sm = UnityEngine.Object.FindObjectOfType<SandboxManager>();
            var entries = Type.GetType("CheatsMenu.SpawnCatalog, CheatsMenu")?.GetMethod("Entries", NonPublicStatic)?.Invoke(null, null) as IList;
            var keys = new List<string>();
            if (entries != null)
                foreach (var e in entries)
                {
                    const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var t = e.GetType();
                    string k = t.GetField("Key", F)?.GetValue(e) as string, g = t.GetField("Group", F)?.GetValue(e) as string;
                    if (string.IsNullOrEmpty(k) || !string.Equals(g, "Vehicles", StringComparison.OrdinalIgnoreCase)) continue;
                    if (new[] { "boat", "yacht", "ferry", "ship", "bus", "harvester" }.Any(k.Contains) && !keys.Contains(k)) keys.Add(k);
                }
            Info("big spawns: " + string.Join(", ", keys));
            Check("big spawns: the catalog has boats", sm && keys.Any(k => k.Contains("boat")), $"{keys.Count} picked");
            if (!sm || keys.Count == 0) yield break;
            // The longest first, whatever this game version has of them.
            string[] first = { "yacht", "transportboat", "tugboat", "fishingboat", "motorboat", "bus" };
            keys = keys.OrderBy(k => { int i = Array.IndexOf(first, k); return i < 0 ? first.Length : i; }).Take(6).ToList();

            Rule("Spawning", true); Rule("ClearSpawned", true);
            yield return Settle();
            var spots = new List<KeyValuePair<Vector3, Quaternion>>();
            for (int i = 0; i < 4; i++) spots.Add(new KeyValuePair<Vector3, Quaternion>(_home, Quaternion.Euler(0f, i * 90f, 0f)));
            if (Slope(_home, out var foot, out var uphill)) spots.Add(new KeyValuePair<Vector3, Quaternion>(foot, uphill));
            else Info("big spawns: no open slope within 150 m of home, so the uphill case isn't checked");

            int done = 0; var bad = new List<string>();
            foreach (var spot in spots)
                foreach (var key in keys)
                {
                    Cmd("clearspawned");
                    yield return Until(() => SpawnedCount(sm) == 0, 8f, new W());
                    if (!Ch()) yield return EnsureAlive("big spawns", _home);
                    Ch().SetPlayerPositionAndRotation(spot.Key, spot.Value);
                    if (Out()) Ch().GetRagdollController().Wakeup();
                    yield return Until(() => !Out(), 5f, new W());
                    yield return Wait(0.7f);
                    bool outBefore = Out();
                    string at = $"{key} facing {spot.Value.eulerAngles.y:0} at {V(spot.Key)}";
                    Cmd("spawn " + key);
                    var w = new W();
                    yield return Until(() => SpawnedCount(sm) > 0, 15f, w);
                    var v = w.ok ? UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().OrderBy(x => Flat(x.transform.position, Feet())).FirstOrDefault(x => sm.spawnedObjects.Contains(x)) : null;
                    if (!v) { bad.Add(at + ": not spawned"); continue; }
                    float near = Nearest(v, Feet());
                    var start = v.transform.position;
                    // It may tip or roll: how near it ever comes, and whether the player is knocked out (traffic can do that too).
                    float closest = near, outAt = -1f, t0 = Time.realtimeSinceStartup;
                    while (v && Ch() && Time.realtimeSinceStartup - t0 < 4f)
                    {
                        float n = Nearest(v, Feet());
                        if (n < closest) closest = n;
                        if (!outBefore && outAt < 0f && Out())
                        {
                            outAt = Time.realtimeSinceStartup - t0;
                            var by = UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().OrderBy(x => Nearest(x, Feet())).FirstOrDefault();
                            Info($"big spawns: {at}: knocked out after {outAt:0.0} s, the spawned one {n:0.0} m away; nearest vehicle {(by ? by.name : "none")} at {(by ? Nearest(by, Feet()) : -1f):0.0} m");
                            if (n < 2f || by == v) bad.Add($"{at}: it knocked the player out");
                        }
                        yield return null;
                    }
                    if (!v) { bad.Add($"{at}: gone after 4 s"); continue; }
                    float ground = float.NegativeInfinity;
                    var ter = Terrain.activeTerrains.FirstOrDefault(x => x && x.terrainData.bounds.Contains(new Vector3(v.transform.position.x - x.transform.position.x, x.terrainData.bounds.center.y, v.transform.position.z - x.transform.position.z)));
                    if (ter) ground = ter.SampleHeight(v.transform.position) + ter.transform.position.y;
                    float top = v.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger).Select(c => c.bounds.max.y).DefaultIfEmpty(float.NegativeInfinity).Max();
                    var m = Mv();
                    Info($"big spawns: {at}: {near:0.0} m from the player (closest {closest:0.0}), dropped {start.y - v.transform.position.y:0.0} m, top {top - ground:0.0} m over the terrain");
                    if (near < 1.5f) bad.Add($"{at}: {near:0.0} m from the player");
                    if (top < ground + 0.3f) bad.Add($"{at}: under the ground");
                    if (!Ch() || !m) bad.Add($"{at}: the player died");
                    done++;
                    if (key == keys[0]) yield return Shot("big-spawn-" + spots.IndexOf(spot));
                }
            Check("big spawns: boats and long vehicles land clear of the player and above the ground", done > 0 && bad.Count == 0, $"{done} of {spots.Count * keys.Count} measured; {string.Join("; ", bad)}");
            Cmd("clearspawned");
            yield return Until(() => SpawnedCount(sm) == 0, 10f, new W());
            Rule("ClearSpawned", false); Rule("Spawning", false);
            yield return Settle();
            yield return EnsureAlive("big spawns", _home);
            if (Out()) Ch().GetRagdollController().Wakeup();
            yield return Until(() => !Out(), 5f, new W());
            yield return Wait(1f);
        }

        private static bool Out() { var c = Ch(); var r = c ? c.GetRagdollController() : null; return r && r.IsKnockedout(); }

        private static float Nearest(PlayerVehicle v, Vector3 feet)
        {
            float best = float.PositiveInfinity;
            foreach (var c in v.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger) continue;
                bool exact = !(c is MeshCollider mc) || mc.convex;
                var p = exact && !(c is WheelCollider) ? c.ClosestPoint(feet + Vector3.up) : c.bounds.ClosestPoint(feet + Vector3.up);
                best = Mathf.Min(best, Vector3.Distance(p, feet + Vector3.up));
            }
            return best;
        }

        /// <summary>An open terrain slope (about 20 to 35 degrees) near a point, and the way up it.</summary>
        private static bool Slope(Vector3 near, out Vector3 foot, out Quaternion uphill)
        {
            foot = near; uphill = Quaternion.identity;
            for (float r = 20f; r <= 150f; r += 10f)
                for (int k = 0; k < 16; k++)
                {
                    float a = k * Mathf.PI / 8f;
                    var from = new Vector3(near.x + Mathf.Cos(a) * r, near.y + 120f, near.z + Mathf.Sin(a) * r);
                    if (!Physics.Raycast(from, Vector3.down, out var h, 240f, ~0, QueryTriggerInteraction.Collide)) continue;
                    if (!(h.collider is TerrainCollider) || h.normal.y > 0.94f || h.normal.y < 0.82f) continue;
                    var up = -Vector3.ProjectOnPlane(h.normal, Vector3.up).normalized;
                    // Still climbing 8 m on, so a vehicle at the old height would start inside the hill.
                    if (!Physics.Raycast(h.point + up * 8f + Vector3.up * 60f, Vector3.down, out var h2, 120f, ~0, QueryTriggerInteraction.Collide) || !(h2.collider is TerrainCollider) || h2.point.y < h.point.y + 2.5f) continue;
                    foot = h.point + Vector3.up * 0.2f; uphill = Quaternion.LookRotation(up);
                    return true;
                }
            return false;
        }

        // ---- teleport ----

        private IEnumerator TeleportCheck()
        {
            yield return EnsureAlive("teleport", _home);
            Rule("Teleport", true);
            yield return Settle();
            var start = Feet();
            Cmd("tp 100 0 100");
            var w = new W();
            yield return Until(() => Flat(Feet(), new Vector3(100f, 0f, 100f)) < 7.5f, 10f, w);   // a flat spot up to 6 m away is preferred
            yield return Wait(2f);
            var p1 = Feet();
            yield return Wait(1f);
            var p2 = Feet();
            var ch = Ch();
            Check("teleport: `tp 100 0 100` moves the player to within a few metres of x 100, z 100", Flat(p2, new Vector3(100f, 0f, 100f)) < 7.5f && Flat(start, p2) > 50f, $"{V(start)} -> {V(p2)}");
            Check("teleport: the player is on a surface (y stable over 1 s, alive, not falling)", ch && !ch.IsDead() && Mathf.Abs(p2.y - p1.y) < 0.5f && p2.y > -50f, $"y {p1.y:F2} -> {p2.y:F2}, grounded {(Mv() ? Mv().IsGrounded() : false)}");
            yield return Shot("teleported");

            // In noclip a joint drags the hip back to the noclip body, so the mod switches noclip off for the move and on after.
            Rule("Noclip", true);
            yield return Settle();
            if (!Mv().IsNoClipEnabled()) { Cmd("noclip"); yield return Until(() => Mv().IsNoClipEnabled(), 4f, new W()); }
            bool ncOn = Mv().IsNoClipEnabled();
            var ncStart = Feet();
            Cmd("tp 160 0 100");
            yield return Until(() => Flat(Feet(), new Vector3(160f, 0f, 100f)) < 7.5f, 10f, new W());
            yield return Wait(2f);
            var ncEnd = Feet();
            Check("teleport: in noclip, the player stays at the target (no snap back) and noclip is still on",
                  ncOn && Flat(ncEnd, new Vector3(160f, 0f, 100f)) < 7.5f && Flat(ncStart, ncEnd) > 40f && Mv().IsNoClipEnabled(),
                  $"noclip before {ncOn}, {V(ncStart)} -> {V(ncEnd)}, noclip after {Mv().IsNoClipEnabled()}");
            if (Mv().IsNoClipEnabled()) { Cmd("noclip"); yield return Until(() => !Mv().IsNoClipEnabled(), 4f, new W()); }
            Rule("Noclip", false);
            yield return Settle();

            Rule("Teleport", false);
            yield return Settle();
            var before = Feet();
            Cmd("tp 100 0 200");
            yield return Wait(3f);
            var after = Feet();
            // Not "didn't move at all": just out of noclip on a slope the player can slide a few metres (0.9.6.5 did, 9 m).
            // A teleport would put them within metres of the target, over 100 m away.
            var target = new Vector3(100f, 0f, 200f);
            Check("teleport: with the Teleport rule off, `tp 100 0 200` doesn't take the player there",
                  Flat(after, target) > Flat(before, target) - 15f && Flat(after, target) > 30f,
                  $"{V(before)} -> {V(after)}, {Flat(before, target):0} m -> {Flat(after, target):0} m from the target");
            // The console refuses in the console. A request from elsewhere (the menu, the map marker) is refused by the host
            // as a notice: the feed in the player's view and the log line. The Cheats page doesn't repeat it (0.5.1).
            const string refusal = "Teleporting isn't allowed in this world.";
            var request = HarmonyLib.AccessTools.TypeByName("CheatsMenu.Teleport")?.GetMethod("RequestCoords", NonPublicStatic);
            var me = Net.LocalPlayers.FirstOrDefault();
            if (request != null && me != null) request.Invoke(null, new object[] { me, new Vector3(100f, 0f, 200f) });
            yield return Wait(1f);
            var feed = FeedShown(Pc());
            Check("notice: a refusal shows in the player's feed, at the left above the minimap", feed.Any(t => t.Contains(refusal)), $"feed [{string.Join(" | ", feed)}]");
            yield return MenuRowsNow();
            Check("notice: the Cheats page doesn't repeat the message", _rows.Count > 0 && !_rows.Any(t => t.Contains(refusal)), string.Join(" | ", _rows));
            Skip("teleport: `tp marker`", "a map marker can't be placed reliably without the map UI, and the probe already covers the marker capture");
            yield return EnsureAlive("teleport end", _home);
        }

        // ---- the player's feed (ModNotify), read as the toolkit's own test does ----

        private static new Transform NotifyView(PlayerController pc)
        {
            var ext = pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas();
            return ext ? ext.transform.Find($"ModNotify P{pc.GetLocalPlayerid() + 1} (ModdingToolkit)") : null;
        }

        /// <summary>The lines this player's feed shows now, newest first.</summary>
        private static List<string> FeedShown(PlayerController pc)
        {
            var v = pc ? NotifyView(pc) : null;
            if (!v) return new List<string>();
            return Enumerable.Range(0, ModNotify.FeedLines).Select(i => v.Find("Feed " + i)).Where(t => t && t.gameObject.activeSelf)
                .Select(t => t.GetComponent<TMP_Text>()).Where(t => t && t.color.a > 0.01f).Select(t => t.text).ToList();
        }

        // ---- travel (the toolkit's trip; the trip itself runs under Space = true) ----

        private IEnumerator TravelButtonCheck()
        {
            var type = HarmonyLib.AccessTools.TypeByName("WobblySceneTransition");
            if (type == null) { Skip("travel: the island offers \"Go to space\"", "this game version has no Space"); yield break; }
            var player = Net.LocalPlayers.FirstOrDefault();
            Check("travel: the toolkit says the island can travel to Space, and not to itself", player != null && ModWorld.CanTravel(player, WorldKind.Space) && !ModWorld.CanTravel(player, WorldKind.Island),
                  $"Space {(player != null && ModWorld.CanTravel(player, WorldKind.Space))}, island {(player != null && ModWorld.CanTravel(player, WorldKind.Island))}");
            Rule("Travel", true);
            yield return Settle();
            yield return MenuRowsNow();
            Check("travel: with the rule on, the island's Cheats page has \"Go to space\"", _rows.Any(t => t.StartsWith("Go to space")), string.Join(" | ", _rows));
            Rule("Travel", false);
            yield return Settle();
            yield return MenuRowsNow();
            Check("travel: with the rule off, no \"Go to space\" row", !_rows.Any(t => t.StartsWith("Go to space")), string.Join(" | ", _rows));
        }

        // ---- menu ----

        private static UIPlayerBasedSandBoxMenuCanvas CanvasFor(PlayerController pc)
            => UnityEngine.Object.FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>(true).FirstOrDefault(c => c && c.GetPlayerController() == pc && c.bOpen && c.gameObject.activeInHierarchy);

        // The menu's rows as drawn, one per text-area line and one per row (the toolkit's KitProbe; kit pages make no game buttons).
        private static List<string> Rows(ModPlayer p) => p == null ? new List<string>() : KitProbe.Rows(p).Where(r => r.Kind != "back").Select(r => r.Label).ToList();

        // The root lists "Cheats"; on the Cheats page itself its own "For everyone: ..." line counts too.
        private static bool HasCheats(ModPlayer p) => Rows(p).Any(t => t.IndexOf("Cheats", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("For everyone", StringComparison.OrdinalIgnoreCase) >= 0);

        private IEnumerator MenuCheck()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var player = Net.LocalPlayers.FirstOrDefault();
            var pc = Pc();
            if (player == null || pc == null) { Check("menu: a local player exists", false); yield break; }
            bool in0 = gi.IsPlayerControllerInputEnabled(pc);
            _wc.Activation.Value = true;
            yield return Settle();
            ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
            yield return new WaitForSecondsRealtime(0.8f);
            var c = CanvasFor(pc);
            Check("menu: the mods menu opens for player 1", ModMenu.IsOpen(player) && c != null);
            if (c == null) { ModMenu.Close(player); yield break; }
            yield return WaitFor(() => HasCheats(player), 4f);
            Info("menu: root rows with activation on: " + string.Join(" | ", Rows(player)));
            Check("menu: with activation on, the root lists \"Cheats\"", HasCheats(player), string.Join(" | ", Rows(player)));
            yield return Shot("menu-activation-on");

            _wc.Activation.Value = false;
            yield return WaitFor(() => !HasCheats(player), 4f);
            yield return Frames(3);
            Info("menu: root rows with activation off: " + string.Join(" | ", Rows(player)));
            Check("menu: with activation off, the root doesn't list \"Cheats\"", !HasCheats(player), string.Join(" | ", Rows(player)));
            yield return Shot("menu-activation-off");

            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
            yield return WaitFor(() => gi.IsPlayerControllerInputEnabled(pc) == in0, 3f);
            Check("menu: closed again, gameplay input back", !ModMenu.IsOpen(player) && gi.IsPlayerControllerInputEnabled(pc) == in0);
        }

        // ---- icons on the Cheats pages (0.5.1): every action row draws its icon, and the text area holds only the "For everyone" line ----

        private static readonly string[] MenuRules = { "InfiniteMoney", "NoTimeLimits", "NoKnockout", "NoWaterDeath", "Teleport", "Travel", "AddMoney", "UnlockShopItems", "Spawning", "Noclip", "SpeedBoost", "JumpBoost", "ClearSpawned", "TimeOfDay", "Weather" };
        private static readonly HashSet<string> ActionKinds = new HashSet<string> { "button", "submenu", "gamepage", "toggle", "choice", "stepper" };

        /// <summary>True when the row's icon slot shows a loaded picture (a sprite that didn't load leaves the slot empty).</summary>
        private static bool IconShown(KitProbeRow r)
            => r.HasIcon && r.Object && r.Object.GetComponentsInChildren<Image>(true).Any(i => i && i.name == "Icon" && i.gameObject.activeInHierarchy && i.sprite);

        private static string RowList(IEnumerable<KitProbeRow> rows) => string.Join(" | ", rows.Select(r => $"{r.Kind} '{r.Label}'{(r.HasIcon ? (IconShown(r) ? " [icon]" : " [EMPTY icon]") : "")}"));

        /// <summary>Checks one open page's action rows for icons. <paramref name="what"/> names the page in the check lines.</summary>
        private static void PageIcons(ModPlayer player, string what, int atLeast)
        {
            var rows = KitProbe.Rows(player);
            Info($"icons: {what} rows: {RowList(rows)}");
            var actions = rows.Where(r => ActionKinds.Contains(r.Kind)).ToList();
            if (atLeast > 0) Check($"icons: {what} has at least {atLeast} action rows", actions.Count >= atLeast, RowList(rows));
            var bare = actions.Where(r => !IconShown(r)).Select(r => r.Label).ToList();
            Check($"icons: every action row on {what} shows its icon", bare.Count == 0, "without one: " + string.Join(", ", bare));
        }

        private IEnumerator IconChecks()
        {
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) { Check("icons: a local player exists", false); yield break; }
            _wc.Activation.Value = true;
            yield return Settle();
            foreach (var r in MenuRules) Rule(r, true);
            yield return Settle();
            ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
            yield return new WaitForSecondsRealtime(1f);
            Check("icons: the root lists \"Cheats\"", KitProbe.OpenEntry(player, "Cheats"), string.Join(" | ", KitProbe.Labels(player)));
            yield return Frames(3);
            yield return new WaitForSecondsRealtime(0.5f);

            PageIcons(player, "the Cheats page", 9);
            var info = KitProbe.Rows(player).Where(r => r.Kind == "info").Select(r => r.Label).ToList();
            Check("text area: the Cheats page's text area is the \"For everyone\" line alone", info.Count == 1 && info[0].StartsWith("For everyone: "), string.Join(" | ", info));
            yield return Shot("cheats-page-icons");

            // Submenus with icons on their rows.
            // Weather lists two or more weathers wherever its row shows; the unlock page can be all text when everything's owned.
            foreach (var sub in new[] { "Weather", "Unlock shop items" })
            {
                // Game Pass: weather is unavailable (#240, the Nullable argument), so its row isn't there.
                if (sub == "Weather" && GamePass) { Check("icons: Game Pass: no \"Weather\" row (weather is unavailable there)", !KitProbe.Labels(player).Contains("Weather"), string.Join(" | ", KitProbe.Labels(player))); continue; }
                if (!KitProbe.Press(player, sub)) { Check($"icons: the Cheats page opens \"{sub}\"", false, string.Join(" | ", KitProbe.Labels(player))); continue; }
                yield return Frames(3);
                yield return new WaitForSecondsRealtime(0.5f);
                PageIcons(player, $"the \"{sub}\" page", sub == "Weather" ? 2 : 0);
                yield return Shot("cheats-" + sub.ToLowerInvariant().Replace(' ', '-'));
                KitProbe.Back(player);
                yield return Frames(3);
            }

            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
            RulesAllOff();
            yield return Settle();
        }

        // ================================================================== harness

        private class W { public bool ok; public float t; }

        private static IEnumerator Until(Func<bool> cond, float timeout, W w)
        {
            float t0 = Time.realtimeSinceStartup;
            while (true)
            {
                bool done;
                try { done = cond(); } catch { done = false; }
                if (done) { w.ok = true; break; }
                if (Time.realtimeSinceStartup - t0 > timeout) { w.ok = false; break; }
                yield return null;
            }
            w.t = Time.realtimeSinceStartup - t0;
        }

    }
}
