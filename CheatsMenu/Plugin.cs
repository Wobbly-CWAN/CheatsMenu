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
    [BepInDependency(ModdingToolkitPlugin.PluginGuid, MyPluginInfo.TOOLKIT_MIN)]
    [ModNetwork(NetworkSide.Host)]
    [TestedGameVersions("0.9.6.5", "1.0.0.3", "1.1.0.0", "1.2.0.0")]
    public class Plugin : ToolkitMod
    {
        internal static Plugin Instance;
        internal static ManualLogSource L;

        // Each feature is its own patch group (StartFeature), so a game update that breaks one leaves the others working.
        protected override bool AutoPatch => false;

        private void Awake()
        {
            Instance = this;
            L = Log;
            Rules.Bind(this);
            Policy.Init();
            Rules.Changed += (r, on) => refreshMenus = true;
            ModPermissions.Changed += () => refreshMenus = true;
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
            ClientMark.Init();

            // The names are what players see when a group is off ("Teleport isn't available on this game version").
            StartFeature("Infinite money", g => Money.Init(g.Harmony), Rule.InfiniteMoney);
            StartFeature("Add money", g => AddMoney.Init(g.Harmony), Rule.AddMoney);
            StartFeature("No time limits", g => Timers.Init(g.Harmony), Rule.NoTimeLimits);
            StartFeature("No knockout", g => Knockout.Init(g.Harmony), Rule.NoKnockout);
            StartFeature("No water death", g => Water.Init(g.Harmony), Rule.NoWaterDeath);
            StartFeature("Sandbox", SandboxCheats.Init, Rule.Spawning, Rule.Noclip, Rule.SpeedBoost, Rule.JumpBoost, Rule.ClearSpawned);
            StartFeature("Time and weather", g => TimeWeather.Init(g.Harmony), Rule.TimeOfDay, Rule.Weather);
            StartFeature("Teleport", g => Teleport.Init(g.Harmony), Rule.Teleport);
            StartFeature("Travel", g => Travel.Init(g.Harmony), Rule.Travel);
            StartFeature("Unlock shop items", ShopUnlocks.Init, Rule.UnlockShopItems);
            StartFeature("Presents on the map", Presents.Init, Rule.PresentsOnMap);
            StartFeature("Museum artifacts on the map", Artifacts.Init, Rule.ArtifactsOnMap);
            StartFeature("Uncaught fish on the map", FishMap.Init, Rule.FishOnMap);
            StartFeature("Easy fishing", g => EasyFishing.Init(g.Harmony), Rule.EasyFishing);
            StartFeature("Easy disco job", g => EasyDisco.Init(g.Harmony), Rule.EasyDisco);
            StartFeature("Easy arcade games", g => EasyArcade.Init(g.Harmony), Rule.EasyArcade);

            ModMenu.Add(this, "Cheats", Icons.Root, BuildMenu);
            DebugScreen.AddSection(this, "Cheats Menu", DebugLines);
        }

        // Any rule change (the host's edit arriving, cheats switched off, a scene change) refreshes open mods menus once a frame:
        // rows come and go, and the "For everyone" line changes.
        private static bool refreshMenus;

        private void Update()
        {
            Rules.Tick();
            Presents.Tick();
            Artifacts.Tick();
            FishMap.Tick();
            try { ClientMark.Tick(); } catch (Exception e) { L.LogOnce("client mark tick", "Client mark: the per-frame step failed: " + e); }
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

        /// <summary>
        /// Starts one feature as its own patch group. If it throws, the toolkit removes its patches, logs why and shows it as off;
        /// its rules are marked unavailable here.
        /// </summary>
        private void StartFeature(string name, Action<PatchGroup> init, params Rule[] rules)
        {
            var g = ModPatches.Group(this, name, init);
            if (g.Active) return;
            foreach (var r in rules) Rules.MarkUnavailable(r, "not available on this game version");
        }

        private static void BuildMenu(MenuPage menu)
        {
            menu.Info(ForEveryoneLine());
            Teleport.AddMenuItems(menu);
            Travel.AddMenuItems(menu);
            AddMoney.AddMenuItems(menu);
            ShopUnlocks.AddMenuItems(menu);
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
