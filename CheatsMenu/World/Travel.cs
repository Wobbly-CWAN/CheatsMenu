using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Go to space" / "Back to the island": starts the game's own trip, the one the NPC by the rocket (and the one by the ship home)
    /// starts. Every player gets the game's Yes/No vote, then the cutscene, and the game saves on the way. The astronaut-training
    /// requirement stays: the game checks it and shows its own reason. The rule only hides the button: the trip goes through the
    /// game's normal messages, so the host can't block it (and the NPC is always there).
    /// Game 1.0 and later: 0.9.6.5 has no WobblySceneTransition, so every reference to it sits in <see cref="GameTravel"/>.
    /// </summary>
    internal static class Travel
    {
        private const float Cooldown = 30f;
        private static readonly Dictionary<uint, float> lastAsked = new Dictionary<uint, float>();
        private static bool available;

        internal static void Init(Harmony harmony)
        {
            try { GameTravel.Check(); }
            catch (TypeLoadException)
            {   // 0.9.6.5: no Space, no WobblySceneTransition. Expected there, so no error.
                Rules.MarkUnavailable(Rule.Travel, "not available on this game version");
                Plugin.L.LogInfo("Travel: this game has no Space (before 1.0), so the travel button stays off.");
                return;
            }
            available = true;
            ModConsole.Add(Plugin.Instance, "travel", "travel: go to Space, or back to the island (everyone votes, as with the NPC)", TravelCommand);
        }

        internal static void AddMenuItems(MenuPage menu)
        {
            var player = menu.Player;
            if (!available || player == null || !player.IsLocal || !Rules.On(Rule.Travel)) return;
            bool here;
            try { here = GameTravel.Exists(); } catch { here = false; }
            if (!here) return;
            menu.Button(Where.InSpace() ? "Back to the island" : "Go to space", () =>
            {
                string why = Request(player);
                if (why != null) Notice.Show(player, why);
            });
        }

        /// <summary>Starts the trip for a local player. Returns why it didn't start, or null when the game's prompt is up.</summary>
        internal static string Request(ModPlayer player)
        {
            if (!available) return "Travelling isn't possible in this game version.";
            if (player == null || !player.IsLocal) return "You can't travel right now.";
            if (!Rules.On(Rule.Travel))
                return Rules.Loaded ? "Travelling from the mods menu isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?).";
            var pc = player.GameController as PlayerController;
            if (pc == null) return "You can't travel right now.";

            float now = Time.unscaledTime;
            if (lastAsked.TryGetValue(player.NetworkId, out float t) && now - t < Cooldown)
                return $"Wait {Mathf.CeilToInt(Cooldown - (now - t))} s before asking everyone again.";

            string why = Blocked(pc);
            if (why != null) return why;

            // Like the NPC: on a job, the game asks whether to quit it, and the player presses again to travel. Both prompts at once
            // can't work (the game shows one basic prompt at a time).
            var emp = pc.GetPlayerControllerEmployment();
            if (emp != null && !emp.CanWork())
            {
                if (emp.IsAlreadyOnAJob())
                {
                    ModMenu.Close(player);
                    emp.RequestQuitJob();
                    return "Quit your job first, then press it again.";
                }
                return "You can't travel right now.";
            }

            try
            {
                ModMenu.Close(player);
                // TOOLKIT-GAP: ModWorld.Travel
                if (!GameTravel.Request(pc)) return "There's no way to travel from here.";
                lastAsked[player.NetworkId] = now;
                Plugin.L.LogInfo($"Travel: {player} asked to go to {(Where.InSpace() ? "the island" : "Space")}.");
                return null;
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Travel failed: " + e);
                return "That didn't work.";
            }
        }

        /// <summary>The same states the teleport refuses, a mission cutscene, and anyone without a character (the game's vote
        /// throws on that and leaves the trip stuck, WobblySceneTransition.cs:271-283).</summary>
        private static string Blocked(PlayerController pc)
        {
            var ch = pc.GetPlayerCharacter();
            if (ch == null || ch.IsDead()) return "You can't travel while you are dead.";
            var rag = ch.GetRagdollController();
            if (rag != null && rag.IsKnockedout()) return "You can't travel while you are knocked out.";
            if (Teleport.InCutscene(ch) || !pc.IsAllowedToRespawn()) return "You can't travel right now.";
            var missions = UnitySingleton<WorldMissionManager>.GetRawInstance();
            if (missions && missions.IsPlayingCutscene(pc)) return "You can't travel during a cutscene.";
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (gi)
                foreach (var other in gi.GetPlayerControllers())
                    if (other && !other.GetPlayerCharacter()) return "Wait until everyone is in the world.";
            return null;
        }

        private static void TravelCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player."); return; }
            string why = Request(call.Player);
            if (why != null) call.Error(why); else call.Reply("Asked everyone. The game's prompt is up.");
        }
    }

    /// <summary>The game calls, kept apart: methods here only JIT where WobblySceneTransition exists (1.0 and later).</summary>
    internal static class GameTravel
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Check()
        {
            var t = typeof(WobblySceneTransition);
            if (AccessTools.Method(t, "ClientRequestTransition", new[] { typeof(PlayerController) }) == null)
                throw new MissingMethodException("WobblySceneTransition.ClientRequestTransition(PlayerController)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Exists() => UnityEngine.Object.FindObjectOfType<WobblySceneTransition>() != null;

        /// <summary>One transition per main scene (island: to Space; Space: to the island). The game checks the requirement,
        /// shows the player's Yes/No, then the server runs everyone's vote.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Request(PlayerController pc)
        {
            var t = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            if (t == null) return false;
            t.ClientRequestTransition(pc);
            return true;
        }
    }
}
