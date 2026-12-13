using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using ModdingToolkit;

namespace CheatsMenu
{
    // Cheat rules for free-roam worlds. Player 1 on the host turns them on per world (pause > Mods > This world);
    // everyone uses the allowed ones from the in-game mods menu. The host enforces every rule.
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency("cwan.moddingtoolkit", "0.3.0")]
    [ModNetwork(NetworkSide.Host)]
    [TestedGameVersions("0.9.6.5", "1.0.0.3", "1.1.0.0", "1.2.0.0")]
    public class Plugin : ToolkitMod
    {
        internal static Plugin Instance;
        internal static ManualLogSource L;

        // Each feature patches on its own (StartFeature), so a game update that breaks one leaves the others working.
        protected override bool AutoPatch => false;

        private void Awake()
        {
            Instance = this;
            L = Log;
            Rules.Bind(this);
            Rules.Changed += (r, on) => refreshMenus = true;
            ModSettings.AddWorldPage(this, "Cheats Menu", page =>
            {
                page.Note(AchievementsNote);
                page.Header("For everyone");
                foreach (var r in Rules.ForEveryone) page.Toggle(Rules.Label(r), Rules.Setting(r));
                page.Header("Allowed in the mods menu");
                foreach (var r in Rules.Allowed) page.Toggle(Rules.Label(r), Rules.Setting(r));
            });
            Channel.Init(this);
            Notice.Init();

            StartFeature("Money", Money.Init, Rule.InfiniteMoney);
            StartFeature("AddMoney", AddMoney.Init, Rule.AddMoney);
            StartFeature("Timers", Timers.Init, Rule.NoTimeLimits);
            StartFeature("Knockout", Knockout.Init, Rule.NoKnockout);
            StartFeature("Water", Water.Init, Rule.NoWaterDeath);
            StartFeature("Sandbox", SandboxCheats.Init, Rule.Spawning, Rule.Noclip, Rule.SpeedBoost, Rule.JumpBoost, Rule.ClearSpawned);
            StartFeature("TimeWeather", TimeWeather.Init, Rule.TimeOfDay, Rule.Weather);
            StartFeature("Teleport", Teleport.Init, Rule.Teleport);
            StartFeature("Travel", Travel.Init, Rule.Travel);

            ModMenu.Add(this, "Cheats", BuildMenu);
            DebugScreen.AddSection(this, "Cheats Menu", DebugLines);
        }

        // Any rule change (the host's edit arriving, cheats switched off, a scene change) refreshes open mods menus once a frame:
        // rows come and go, and the "For everyone" line changes.
        private static bool refreshMenus;

        private void Update()
        {
            Rules.Tick();
            if (!refreshMenus) return;
            refreshMenus = false;
            try { ModMenu.Refresh(); } catch (Exception e) { L.LogError("Refreshing the mods menu failed: " + e); }
        }

        internal const string AchievementsWarning =
            "Turning cheats on switches Steam achievements off in this world for good, even if you turn cheats off later. "
            + "Your save is backed up first.";

        // The page's note: the warning before cheats are first on, a plain statement after.
        private static string AchievementsNote
        {
            get
            {
                try
                {
                    if (!Achievements.Available) return "This game version's achievements can't be blocked, so cheats leave them alone.";
                    if (Achievements.OffInThisWorld) return "Steam achievements are off in this world for good (" + Achievements.OffReason + ").";
                }
                catch { }
                return AchievementsWarning;
            }
        }

        /// <summary>Starts one feature with its own Harmony instance. If it throws, its patches are removed and its rules marked unavailable.</summary>
        private static void StartFeature(string name, Action<Harmony> init, params Rule[] rules)
        {
            var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + "." + name.ToLowerInvariant());
            try { init(harmony); }
            catch (Exception e)
            {
                L.LogError($"{name} couldn't start on this game version; its cheats stay off. {e}");
                try { harmony.UnpatchSelf(); } catch { }
                foreach (var r in rules) Rules.MarkUnavailable(r, "not available on this game version");
            }
        }

        private static void BuildMenu(MenuPage menu)
        {
            Notice.AddRows(menu);
            menu.Text(ForEveryoneLine());
            Teleport.AddMenuItems(menu);
            Travel.AddMenuItems(menu);
            AddMoney.AddMenuItems(menu);
            SandboxCheats.AddMenuItems(menu);
            TimeWeather.AddMenuItems(menu);
        }

        /// <summary>One read-only line: which for-everyone rules the host has on. The settings themselves are in pause > Mods > This world.</summary>
        private static string ForEveryoneLine()
        {
            if (!Rules.Loaded) return "This world's rules aren't loaded yet.";
            var on = Rules.ForEveryone.Where(Rules.On).Select(Rules.Name).ToList();
            return "For everyone: " + (on.Count == 0 ? "no rules on" : string.Join(", ", on));
        }

        private static IEnumerable<string> DebugLines()
        {
            yield return $"loaded {Rules.Loaded}, activated {Rules.Activated}, free roam {Rules.InFreeRoam}";
            var on = Rules.All.Where(Rules.On).Select(r => r.ToString()).ToList();
            yield return "on: " + (on.Count == 0 ? "none" : string.Join(", ", on));
        }
    }
}
