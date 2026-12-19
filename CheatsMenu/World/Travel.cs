using System;
using System.Collections.Generic;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Go to space" / "Back to the island": the game's own trip, started by the toolkit's <see cref="ModWorld.Travel"/> (the one the
    /// NPC by the rocket, and the one by the ship home, start). Every player gets the game's Yes/No vote, then the cutscene, and the
    /// game saves on the way. The astronaut-training requirement stays: the game checks it and shows its own reason. The rule only
    /// hides the button: the trip goes through the game's normal messages, so the host can't block it (and the NPC is always there).
    /// Game 1.0 and later: 0.9.6.5 has no Space, so there the toolkit says NotAvailable and the rule is marked unavailable.
    /// </summary>
    internal static class Travel
    {
        private const float Cooldown = 30f;
        private static readonly Dictionary<uint, float> lastAsked = new Dictionary<uint, float>();
        private static bool available;

        internal static void Init(Harmony harmony)
        {
            // Looked up by name in the game's assembly: 0.9.6.5 has no WobblySceneTransition, so naming the type here would not
            // load. (Not AccessTools.TypeByName, which on Game Pass scans every interop assembly and logs each one it can't read.)
            if (typeof(PlayerController).Assembly.GetType("WobblySceneTransition", false) == null)
            {
                Rules.MarkUnavailable(Rule.Travel, "not available on this game version");
                Plugin.L.LogInfo("Travel: this game has no Space (before 1.0), so the travel button stays off.");
                return;
            }
            available = true;
            ModConsole.Add(Plugin.Instance, "travel", "travel: go to Space, or back to the island (everyone votes, as with the NPC)", TravelCommand);
        }

        private static WorldKind Target() => Where.InSpace() ? WorldKind.Island : WorldKind.Space;

        internal static void AddMenuItems(MenuPage menu)
        {
            var player = menu.Player;
            if (!available || player == null || !player.IsLocal || !Rules.On(Rule.Travel)) return;
            bool here;
            try { here = ModWorld.CanTravel(player, Target()); } catch { here = false; }
            if (!here) return;
            bool inSpace = Where.InSpace();
            menu.AddButton(inSpace ? "Back to the island" : "Go to space", inSpace ? Icons.SpaceRocket : Icons.Rocket, () =>
            {
                string why = Request(player, out _);
                if (why != null) Notice.Show(player, why);
            });
        }

        /// <summary>
        /// Starts the trip for a local player. Returns why it didn't start, or null. <paramref name="asked"/> is true when the game's
        /// prompt is up; false with a null result means the game showed its own reason (the astronaut training is missing).
        /// </summary>
        internal static string Request(ModPlayer player, out bool asked)
        {
            asked = false;
            if (!available) return "Travelling isn't possible in this game version.";
            if (player == null || !player.IsLocal) return "You can't travel right now.";
            if (!Rules.On(Rule.Travel))
                return Rules.Loaded ? "Travelling from the mods menu isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?).";

            float now = Time.unscaledTime;
            if (lastAsked.TryGetValue(player.NetworkId, out float t) && now - t < Cooldown)
                return $"Wait {Mathf.CeilToInt(Cooldown - (now - t))} s before asking everyone again.";

            var to = Target();
            var result = ModWorld.Travel(player, to);
            switch (result)
            {
                case ModTravelResult.Started:
                    asked = true;
                    lastAsked[player.NetworkId] = now;
                    Plugin.L.LogInfo($"Travel: {player} asked to go to {(to == WorldKind.Island ? "the island" : "Space")}.");
                    return null;
                case ModTravelResult.RequirementsNotMet:
                    Plugin.L.LogInfo($"Travel: {player} can't go yet; the game showed what's missing.");
                    return null;   // the game's own message is on screen
                case ModTravelResult.QuitJobFirst: return "Quit your job first, then press it again.";
                case ModTravelResult.WaitForEveryone: return "Wait until everyone is in the world.";
                case ModTravelResult.PromptOpen: return "Answer the prompt that is open first, then try again.";
                case ModTravelResult.NoRoute: return "There's no way to travel from here.";
                case ModTravelResult.NotAvailable: return "Travelling isn't possible in this game version.";
                case ModTravelResult.NotNow: return NotNowReason(player);
                case ModTravelResult.NotLocal: return "You can't travel right now.";
                default:
                    Plugin.L.LogError($"Travel: ModWorld.Travel gave {result} for {player}");
                    return "That didn't work.";
            }
        }

        /// <summary>The toolkit says "not now" for several states; name the ones the player can understand.</summary>
        private static string NotNowReason(ModPlayer player)
        {
            if (player.IsDead == true) return "You can't travel while you are dead.";
            if (player.IsKnockedOut == true) return "You can't travel while you are knocked out.";
            if (player.InCutscene == true) return "You can't travel during a cutscene.";
            return "You can't travel right now.";
        }

        private static void TravelCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player."); return; }
            string why = Request(call.Player, out bool asked);
            if (why != null) call.Error(why);
            else call.Reply(asked ? "Asked everyone. The game's prompt is up." : "The game shows what you still need first.");
        }
    }
}
