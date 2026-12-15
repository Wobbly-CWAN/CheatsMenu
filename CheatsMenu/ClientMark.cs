using System;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// An online client's own world (D44): when a cheat changes something that is saved in that world, the world is marked as cheated
    /// (achievements off for good, the toolkit backs the save up first). One mark per session, shared by every cheat that calls
    /// <see cref="Note"/>. The host's world is marked already: cheats are on there. Marking writes files, so <see cref="Note"/> only
    /// raises a flag and <see cref="Tick"/> (called every frame by the plugin) does the work.
    /// Also one combined notice per session when the host's rule arrives for the rules that call <see cref="Note"/>
    /// (Money has its own notice).
    /// </summary>
    internal static class ClientMark
    {
        private static bool wanted, done, warned;   // per session
        private static string reason;

        internal static void Init()
        {
            Rules.Changed += OnRuleChanged;
            Net.SessionChanged += () => { wanted = done = warned = false; reason = null; };
        }

        /// <summary>
        /// A cheat had a real effect for a local player. Cheap and safe from any patch. The caller makes sure the player is local.
        /// <paramref name="why"/> goes to the log and the toolkit, e.g. "Cheats Menu's infinite money paid for a purchase".
        /// </summary>
        internal static void Note(string why)
        {
            if (done || wanted || !Net.IsOnlineClient) return;
            wanted = true;
            reason = why;
        }

        private static bool WarnsOnRule(Rule r) =>
            r == Rule.EasyFishing || r == Rule.EasyArcade || r == Rule.PresentsOnMap || r == Rule.ArtifactsOnMap || r == Rule.FishOnMap || r == Rule.NoTimeLimits || r == Rule.EasyDisco;

        private static void OnRuleChanged(Rule r, bool on)
        {
            if (!on || warned || !WarnsOnRule(r) || !Net.IsOnlineClient) return;
            warned = true;
            foreach (var p in Net.LocalPlayers) Notice.Show(p, $"Cheats in this world mark your own world{ShopUnlocks.SlotText()} as cheated once you use them.");
        }

        internal static void Tick()
        {
            if (!wanted) return;
            wanted = false;
            if (done || !Net.IsOnlineClient) return;
            done = true;
            if (!Achievements.Available) { Plugin.L.LogWarning("Achievements can't be switched off on this game version, so your own world isn't marked."); return; }
            if (Achievements.SwitchOffInMyWorld(Plugin.Instance, reason))
                Plugin.L.LogInfo($"Client mark: {reason}; this machine's own world (slot {ModWorld.SaveSlot}) is marked as cheated");
            else
            {
                Plugin.L.LogWarning($"Client mark: {reason}, but this machine's own world couldn't be marked as cheated (see the toolkit's log line)");
                foreach (var p in Net.LocalPlayers) Notice.Show(p, "Your own world couldn't be marked as cheated (see the log).");
            }
        }
    }
}
