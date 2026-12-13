// CheatsSelfTest: throwaway in-game self-test for the Cheats Menu (cwan.cheatsmenu).
// The mod is a black box: it is driven through its console commands (DebugLogConsole.ExecuteCommand) and the per-world
// activation switch; the assertions read the game's own state (money, ragdoll, drowning, noclip, speed, clock, weather,
// position, the mods menu rows). Game types are publicized, so private access compiles here.
// Auto mode: waits for the main menu, loads a save slot (solo, offline), runs the checks, logs PASS/FAIL/SKIP and RESULT, quits.
// Hands-on (Auto = false): F10 runs the checks where you stand. Never released.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using IngameDebugConsole;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CheatsSelfTest
{
    [BepInPlugin(Guid, "Cheats SelfTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [BepInDependency("cwan.cheatsmenu")]
    public class SelfTest : BaseUnityPlugin
    {
        internal const string Guid = "cwan.cheatsselftest";
        internal const string ModGuid = "cwan.cheatsmenu";
        internal static ManualLogSource L;

        private ConfigEntry<bool> _auto, _quit;
        private ConfigEntry<int> _slot;
        private ConfigEntry<bool> _space;
        private static int _pass, _fail, _skip, _shot;
        private static string _shotDir;
        private bool _started, _island;

        private static readonly string[] RuleNames = { "InfiniteMoney", "NoTimeLimits", "NoKnockout", "NoWaterDeath", "Spawning", "Noclip", "SpeedBoost", "JumpBoost", "TimeOfDay", "Weather", "ClearSpawned", "Teleport", "AddMoney", "Travel" };

        private BaseUnityPlugin _mod;
        private WorldConfigFile _wc;
        private Vector3 _home;

        private void Awake()
        {
            L = Logger;
            _auto = Config.Bind("SelfTest", "Auto", false, "Run every check by itself from the main menu, then quit. Loads a save slot and changes its per-world settings: use a copy.");
            _quit = Config.Bind("SelfTest", "QuitWhenDone", true, "Quit the game after the automatic run.");
            _slot = Config.Bind("SelfTest", "SaveSlot", 5, new ConfigDescription("Save slot the automatic run loads (1-5).", new AcceptableValueRange<int>(1, 5)));
            _space = Config.Bind("SelfTest", "Space", false, "Also travel to Space and back (needs a world with the astronaut training done). Travelling saves the world: run with FULL_RESTORE=1.");
            _shotDir = System.IO.Path.Combine(Paths.GameRootPath, "CheatsSelfTest-shots");
            Directory.CreateDirectory(_shotDir);
            SceneManager.sceneLoaded += OnSceneLoaded;
            L.LogInfo($"[selftest] ready. Auto={_auto.Value} slot={_slot.Value}. Hands-on: F10 runs the checks. Shots: {_shotDir}");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name.Contains("_") && scene.name.Contains(",")) return;   // map chunk scenes
            L.LogInfo($"[selftest] scene '{scene.name}' mode {mode} t={Time.realtimeSinceStartup:F1}");
            if (scene.name == "WobblyIsland") _island = true;
            if (scene.name == "MainMenu" && !_started && _auto.Value) { _started = true; StartCoroutine(AutoRun()); }
        }

        private void Update()
        {
            if (!_auto.Value && Input.GetKeyDown(KeyCode.F10)) StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            yield return Guard("cheats", AllChecks(), _space.Value ? 1800f : 900f);
            Finish();
        }

        private IEnumerator AutoRun()
        {
            yield return new WaitForSecondsRealtime(3f);
            float t0 = Time.realtimeSinceStartup;
            while (SaveGameManager.Instance == null || SaveGameManager.Instance.GetSaveInfoData() == null)
            {
                if (Time.realtimeSinceStartup - t0 > 60f) { Check("save info loads", false); Finish(); yield break; }
                yield return null;
            }
            L.LogInfo($"[selftest] loading save slot {_slot.Value}");
            SaveGameManager.Instance.SetActiveSlot(slot => UnitySingleton<GameInstance>.Instance.Play(false, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), _slot.Value);
            t0 = Time.realtimeSinceStartup;
            while (!_island || Pc() == null || Pc().GetPlayerCharacter() == null)
            {
                if (Time.realtimeSinceStartup - t0 > 180f) { Check("island and player load", false); Finish(); yield break; }
                yield return null;
            }
            L.LogInfo("[selftest] island and player loaded, waiting for chunks");
            yield return new WaitForSecondsRealtime(15f);
            yield return Run();
        }

        private void Finish()
        {
            try { if (_wc != null && _wc.IsLoaded) { RulesAllOff(); _wc.Activation.Value = false; } }
            catch (Exception e) { L.LogWarning("[selftest] final restore failed: " + e.Message); }
            L.LogInfo($"[selftest] RESULT {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed, {_skip} skipped");
            if (_quit.Value && _auto.Value) StartCoroutine(QuitSoon());
        }

        private IEnumerator QuitSoon() { yield return new WaitForSecondsRealtime(3f); Application.Quit(); }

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
            if (!Chainloader.PluginInfos.TryGetValue(ModGuid, out var pi) || pi.Instance == null) { Check("setup: the Cheats Menu plugin is loaded", false); yield break; }
            _mod = pi.Instance;
            _wc = WorldConfig.For(_mod);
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

            yield return Guard("activation off", ActivationOff(emp), 120f);
            _wc.Activation.Value = true;
            yield return Settle();
            Check("activation: turning it on sticks", _wc.Activation.Value && _wc.IsActivated);
            Check("achievements: off in this world once cheats are on", Achievements.Available && Achievements.OffInThisWorld
                  && Achievements.OffReason.IndexOf("cheats", StringComparison.OrdinalIgnoreCase) >= 0, $"available {Achievements.Available}, reason '{Achievements.OffReason}'");
            yield return Guard("infinite money", Money(emp), 120f);
            yield return Guard("add money", AddMoneyCheck(emp), 60f);
            yield return Guard("no knockout", Knockout(), 120f);
            yield return Guard("no drowning", Drowning(), 180f);
            yield return Guard("noclip, speed, jump", Sandbox(), 120f);
            yield return Guard("time", TimeCheck(), 60f);
            yield return Guard("weather", WeatherCheck(weathers), 60f);
            yield return Guard("spawn", SpawnCheck(), 90f);
            yield return Guard("teleport", TeleportCheck(), 120f);
            yield return Guard("menu", MenuCheck(), 120f);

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

            if (_space.Value) yield return Guard("space", SpaceChecks(), 900f);
        }

        // ---- Space (only with Space = true; travelling saves the world) ----

        private IEnumerator SpaceChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var tr = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            if (!tr) { Check("space: the island has its trip to Space", false); yield break; }
            if (!tr.IsRequirementsMet()) { Skip("space: travel, teleport and spawning in Space", $"slot {_slot.Value} hasn't done the astronaut training"); yield break; }
            Info($"space: slot {_slot.Value} has done the astronaut training");

            _wc.Activation.Value = true;
            yield return Settle();
            foreach (var r in new[] { "Travel", "Spawning", "ClearSpawned", "Teleport", "TimeOfDay", "Weather" }) Rule(r, true);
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

            // Teleport a few metres along the station floor (refused everywhere in Space before 0.1.3).
            var start = Feet();
            var target = start + new Vector3(6f, 0f, 6f);
            Cmd($"tp {target.x.ToString("0.0", CultureInfo.InvariantCulture)} {start.y.ToString("0.0", CultureInfo.InvariantCulture)} {target.z.ToString("0.0", CultureInfo.InvariantCulture)}");
            var wt = new W();
            yield return Until(() => Flat(Feet(), target) < 7.5f && Flat(Feet(), start) > 2f, 12f, wt);
            Check("space: `tp` near the arrival spot lands there", wt.ok, $"from {V(start)} to {V(Feet())}, target {V(target)}");

            // Every Space vehicle, one at a time (cleared in between, so the overlap vanish can't hide a failure).
            var sm = UnityEngine.Object.FindObjectOfType<SandboxManager>();
            var listField = typeof(SandboxManager).GetField("spawnedObjects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Func<int> count = () => sm && listField != null ? (listField.GetValue(sm) as ICollection)?.Count ?? -1 : -1;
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
            Cmd("travel");
            var wp = new W();
            yield return Until(() => PromptButtons().Count > 0, 10f, wp);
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
            _rows = Rows(CanvasFor(pc));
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

        // The top-right money counter of local player 1.
        private static string CounterText()
        {
            foreach (var h in Resources.FindObjectsOfTypeAll<UIPlayerBasedGameplayMoney>())
            {
                if (!h || !h.gameObject.scene.IsValid()) continue;
                var owner = HarmonyLib.Traverse.Create(h).Field("playerController").GetValue<PlayerController>();
                if (owner == null || !owner.IsLocal() || owner.GetLocalPlayerid() != 0) continue;
                var t = HarmonyLib.Traverse.Create(h).Field("moneyText").GetValue<TMPro.TextMeshProUGUI>();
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

        // ---- add money ----

        private IEnumerator AddMoneyCheck(PlayerControllerEmployment emp)
        {
            if (!emp) { Check("add money: PlayerControllerEmployment exists", false); yield break; }
            Rule("InfiniteMoney", false);
            Rule("AddMoney", true);
            yield return Settle();
            int b = emp.GetLocalMoney();
            if (b > int.MaxValue - 1000) { Skip("add money: money 1000 adds 1000", $"the balance is already {b}"); yield break; }
            Cmd("money 1000"); yield return null; yield return null;
            int after = emp.GetLocalMoney();
            Check("add money: with the rule on, money 1000 adds 1000 to the balance", after == b + 1000, $"{b} -> {after}");
            Rule("AddMoney", false);
            yield return Settle();
            Cmd("money 1000"); yield return null; yield return null;
            int off = emp.GetLocalMoney();
            Check("add money: with the rule off, money 1000 is refused", off == after, $"{after} -> {off}");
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
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Water water = null; float surf = 0f;
            foreach (var h in hits)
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
            var listField = typeof(SandboxManager).GetField("spawnedObjects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (!sm || listField == null) { Check("spawn: the scene's SandboxManager and its spawned list exist", false, $"manager {(bool)sm}, field {listField != null}"); yield break; }
            Func<int> count = () => (listField.GetValue(sm) as ICollection)?.Count ?? -1;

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
            Skip("teleport: `tp marker`", "a map marker can't be placed reliably without the map UI, and the probe already covers the marker capture");
            yield return EnsureAlive("teleport end", _home);
        }

        // ---- menu ----

        private static UIPlayerBasedSandBoxMenuCanvas CanvasFor(PlayerController pc)
            => FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>(true).FirstOrDefault(c => c && c.GetPlayerController() == pc && c.bOpen && c.gameObject.activeInHierarchy);

        private static List<string> Rows(UIPlayerBasedSandBoxMenuCanvas c)
            => c && c.textMenu ? c.textMenu.menuButtons.Select(b => b && b.titleText ? b.titleText.text : "").ToList() : new List<string>();

        // With one mod page the toolkit opens it directly, so the Cheats page's own "For everyone: ..." row counts too.
        private static bool HasCheats(UIPlayerBasedSandBoxMenuCanvas c) => Rows(c).Any(t => t.IndexOf("Cheats", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("For everyone", StringComparison.OrdinalIgnoreCase) >= 0);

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
            yield return WaitFor(() => HasCheats(c), 4f);
            Info("menu: root rows with activation on: " + string.Join(" | ", Rows(c)));
            Check("menu: with activation on, the root lists \"Cheats\"", HasCheats(c), string.Join(" | ", Rows(c)));
            yield return Shot("menu-activation-on");

            _wc.Activation.Value = false;
            yield return WaitFor(() => !HasCheats(c), 4f);
            yield return Frames(3);
            Info("menu: root rows with activation off: " + string.Join(" | ", Rows(c)));
            Check("menu: with activation off, the root doesn't list \"Cheats\"", !HasCheats(c), string.Join(" | ", Rows(c)));
            yield return Shot("menu-activation-off");

            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
            yield return WaitFor(() => gi.IsPlayerControllerInputEnabled(pc) == in0, 3f);
            Check("menu: closed again, gameplay input back", !ModMenu.IsOpen(player) && gi.IsPlayerControllerInputEnabled(pc) == in0);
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

        private static IEnumerator WaitFor(Func<bool> cond, float timeout) { yield return Until(cond, timeout, new W()); }

        private static IEnumerator Wait(float s)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < s) yield return null;
        }

        private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        internal IEnumerator Guard(string what, IEnumerator e, float limit = 120f)
        {
            L.LogInfo($"[selftest] --- {what} ---");
            float t0 = Time.realtimeSinceStartup;
            var stack = new Stack<IEnumerator>();
            stack.Push(e);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                bool more;
                try { more = top.MoveNext(); }
                catch (Exception ex) { Check($"{what}: runs without exceptions", false, ex.ToString()); yield break; }
                if (!more) { stack.Pop(); continue; }
                if (Time.realtimeSinceStartup - t0 > limit) { Check($"{what}: finishes within {limit:F0} s", false); yield break; }
                if (top.Current is IEnumerator nested) { stack.Push(nested); continue; }
                yield return top.Current;
            }
        }

        private static void Check(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            L.Log(ok ? LogLevel.Info : LogLevel.Error, $"[selftest] {(ok ? "PASS" : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        private static void Skip(string what, string why = "hands-on") { _skip++; L.LogWarning($"[selftest] SKIP ({why}) {what}"); }
        private static new void Info(string msg) => L.LogInfo("[selftest] " + msg);

        private static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var file = System.IO.Path.Combine(_shotDir, $"{++_shot:00}-{name}.png");
            ScreenCapture.CaptureScreenshot(file);
            yield return null; yield return null;
            Info("screenshot " + file);
        }
    }
}
