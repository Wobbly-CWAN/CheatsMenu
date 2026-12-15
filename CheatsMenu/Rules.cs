using System;
using System.Collections.Generic;
using BepInEx;
using ModdingToolkit;

namespace CheatsMenu
{
    internal enum Rule { InfiniteMoney, NoTimeLimits, NoKnockout, NoWaterDeath, Spawning, Noclip, SpeedBoost, JumpBoost, TimeOfDay, Weather, ClearSpawned, Teleport, AddMoney, Travel, UnlockShopItems, PresentsOnMap, ArtifactsOnMap, FishOnMap, EasyFishing, EasyDisco, EasyArcade }

    /// <summary>
    /// The cheat rules, stored per world (SaveSlot_N/Mods/cwan.cheatsmenu.cfg) and edited by player 1 on the host in
    /// pause > Mods > This world. On a modded client the toolkit delivers the host's values, read-only.
    /// Two kinds: <see cref="ForEveryone"/> change the game for every player (off by default); <see cref="Allowed"/> decide which
    /// actions players may use from the in-game mods menu (on by default, so turning cheats on makes the menu useful at once).
    /// </summary>
    internal static class Rules
    {
        internal static readonly Rule[] All = (Rule[])Enum.GetValues(typeof(Rule));

        /// <summary>Rules that apply to every player while on; page order.</summary>
        internal static readonly Rule[] ForEveryone = { Rule.InfiniteMoney, Rule.NoTimeLimits, Rule.NoKnockout, Rule.NoWaterDeath, Rule.EasyFishing, Rule.EasyDisco, Rule.EasyArcade, Rule.PresentsOnMap, Rule.ArtifactsOnMap, Rule.FishOnMap };

        /// <summary>Rules that let players use an action from the mods menu; page order.</summary>
        internal static readonly Rule[] Allowed = { Rule.Teleport, Rule.Travel, Rule.AddMoney, Rule.Spawning, Rule.ClearSpawned, Rule.Noclip, Rule.SpeedBoost, Rule.JumpBoost, Rule.TimeOfDay, Rule.Weather, Rule.UnlockShopItems };

        internal static bool IsAllowRule(Rule r) => Array.IndexOf(Allowed, r) >= 0;

        private static readonly Dictionary<Rule, WorldSetting<bool>> settings = new Dictionary<Rule, WorldSetting<bool>>();
        private static readonly Dictionary<Rule, string> unavailable = new Dictionary<Rule, string>();
        private static readonly bool[] effective = new bool[All.Length];
        private static bool markTried;

        internal static WorldConfigFile File { get; private set; }

        /// <summary>A rule's effective state changed (see <see cref="On"/>). Fires on the host and on clients, from Update.</summary>
        internal static event Action<Rule, bool> Changed;

        /// <summary>The row label on the settings page. Allow rules say "Allow ...", so nobody reads them as "turn noclip on".</summary>
        internal static string Label(Rule r) => IsAllowRule(r) ? "Allow " + Name(r).ToLowerInvariant() : Name(r);

        /// <summary>A short name for messages and logs.</summary>
        internal static string Name(Rule r)
        {
            switch (r)
            {
                case Rule.InfiniteMoney: return "Infinite money";
                case Rule.NoTimeLimits: return "No job time limits";
                case Rule.NoKnockout: return "No knockouts";
                case Rule.NoWaterDeath: return "No drowning";
                case Rule.Spawning: return "Spawning things";
                case Rule.Noclip: return "Noclip";
                case Rule.SpeedBoost: return "Speed boost";
                case Rule.JumpBoost: return "Jump boost";
                case Rule.TimeOfDay: return "Changing the time";
                case Rule.Weather: return "Changing the weather";
                case Rule.ClearSpawned: return "Clearing spawned things";
                case Rule.Teleport: return "Teleporting to the map marker";
                case Rule.AddMoney: return "Adding money";
                case Rule.Travel: return "Travelling to space";
                case Rule.UnlockShopItems: return "Unlocking shop items";
                case Rule.PresentsOnMap: return "Presents on the map";
                case Rule.ArtifactsOnMap: return "Museum artifacts on the map";
                case Rule.FishOnMap: return "Uncaught fish on the map";
                case Rule.EasyFishing: return "Easy fishing";
                case Rule.EasyDisco: return "Easy disco job";
                case Rule.EasyArcade: return "Easy arcade games";
                default: return r.ToString();
            }
        }

        private static string Description(Rule r)
        {
            switch (r)
            {
                case Rule.InfiniteMoney: return "Purchases are free and the balance never goes down (modded players only).";
                case Rule.NoTimeLimits: return "Jobs never fail because the time ran out.";
                case Rule.NoKnockout: return "Hits, falls and explosions don't knock players out.";
                case Rule.NoWaterDeath: return "Players don't drown in deep water.";
                case Rule.Spawning: return "Players may spawn props and vehicles from the mods menu.";
                case Rule.Noclip: return "Players may switch noclip on for themselves from the mods menu.";
                case Rule.SpeedBoost: return "Players may make themselves faster from the mods menu.";
                case Rule.JumpBoost: return "Players may make themselves jump higher from the mods menu.";
                case Rule.TimeOfDay: return "Players may set the time of day from the mods menu.";
                case Rule.Weather: return "Players may set the weather from the mods menu.";
                case Rule.ClearSpawned: return "Players may remove everything spawned from the mods menu.";
                case Rule.Teleport: return "Players may teleport to the marker they put on the map, from the mods menu.";
                case Rule.AddMoney: return "Players may add a fixed amount of money to their own balance from the mods menu.";
                case Rule.Travel: return "Players may start the trip to Space, or back to the island, from the mods menu. Everyone still votes, as with the NPC. This only hides the button; the NPC trip is always there.";
                case Rule.UnlockShopItems: return "Players may unlock every clothes piece and vehicle the shops sell, for their own character, from the mods menu. Mission and museum rewards stay to be earned. It can't be undone; the world is backed up first.";
                case Rule.PresentsOnMap: return "Every player sees the presents they haven't collected yet on their own map and minimap. Players need Cheats Menu to see them.";
                case Rule.ArtifactsOnMap: return "Every player sees where the museum artifacts this world hasn't found yet can be had, on their own map and minimap: spots, cave and lab entrances, sewer grates, fishing waters and the treasure map vendors. Where an artifact comes from isn't spelled out. The island and Space. Players need Cheats Menu to see them.";
                case Rule.FishOnMap: return "Every player sees the fishing waters of the island that still hold a fish this world hasn't caught, with the fish listed (rare first) when they tap the icon. Not in Space. Players need Cheats Menu to see them.";
                case Rule.EasyFishing: return "Fishing is easy: a bite waits for you, fish don't pull, and holding the reel brings every fish in within a few seconds. Takes effect on the player who fishes.";
                case Rule.EasyDisco: return "Wrong steps on the disco job cost half as much.";
                case Rule.EasyArcade: return "The arcade games are gentler: Speedway forgives two hits and speeds up slowly, Worm Boppers gives you five lives and stays slow, the Plumbers cabinet's water rises at half speed.";
                default: return r.ToString();
            }
        }

        internal static void Bind(BaseUnityPlugin mod)
        {
            File = WorldConfig.For(mod);
            File.UseActivation("Cheats on in this world", Plugin.AchievementsWarning);
            foreach (var r in All) settings[r] = File.Bind("Rules", r.ToString(), IsAllowRule(r), Description(r));
        }

        internal static WorldSetting<bool> Setting(Rule r) => settings.TryGetValue(r, out var s) ? s : null;

        /// <summary>
        /// True when the rule applies right now: this world's values are loaded (on a client, the host's have arrived),
        /// cheats are on in this world, the rule is on, this is a free-roam world (not arcade, not the main menu),
        /// and the rule's feature started. Cached once a frame, so it's cheap to call from patches.
        /// </summary>
        internal static bool On(Rule r) => effective[(int)r];

        /// <summary>This world's values are here (host: read from the save; client: received from the host).</summary>
        internal static bool Loaded => File != null && File.IsLoaded;

        /// <summary>Cheats are switched on in this world.</summary>
        internal static bool Activated => File != null && File.IsActivated;

        /// <summary>Free roam: the island, Space, interiors and missions, not the menu or arcade (the toolkit's ModWorld.IsFreeRoam).</summary>
        internal static bool InFreeRoam => ModWorld.IsFreeRoam;

        /// <summary>A feature that failed to start (a game update renamed something) marks its rules unavailable.</summary>
        internal static void MarkUnavailable(Rule r, string why) => unavailable[r] = why;

        internal static string Unavailable(Rule r) => unavailable.TryGetValue(r, out var why) ? why : null;

        /// <summary>
        /// Once cheats are on in a world (on the host, or offline), that world never earns Steam achievements again (D44). The toolkit
        /// backs the save up the first time and tells modded clients. Tried once per world load; the toolkit ignores repeats.
        /// </summary>
        private static void MarkAchievements()
        {
            if (!Loaded) { markTried = false; return; }
            if (markTried || !Activated || !Net.IsAuthority) return;
            markTried = true;
            try
            {
                if (!Achievements.Available) { Plugin.L.LogWarning("Achievements can't be switched off on this game version; cheats are on anyway."); return; }
                if (!Achievements.OffInThisWorld) Achievements.SwitchOffInThisWorld(Plugin.Instance, "cheats were turned on");
            }
            catch (Exception e) { Plugin.L.LogError($"Switching achievements off failed: {e}"); }
        }

        /// <summary>Called every frame by the plugin: recomputes <see cref="On"/> and fires <see cref="Changed"/>.</summary>
        internal static void Tick()
        {
            MarkAchievements();
            // ActiveHere: this world's values are loaded and activated, and it's free roam (false during a loading screen).
            bool world = File != null && File.ActiveHere;
            foreach (var r in All)
            {
                var s = Setting(r);
                bool now = world && s != null && !unavailable.ContainsKey(r) && s.Value;
                if (now == effective[(int)r]) continue;
                effective[(int)r] = now;
                Plugin.L.LogInfo($"{Name(r)}: {(now ? "on" : "off")}");
                var h = Changed;
                if (h == null) continue;
                foreach (Action<Rule, bool> d in h.GetInvocationList())
                {
                    try { d(r, now); }
                    catch (Exception e) { Plugin.L.LogError($"A handler for {Name(r)} failed: {e}"); }
                }
            }
        }
    }
}
