using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Easy fishing, on the machine of the player who fishes (the whole mechanic, including win and fail, runs there; the host only
    /// trusts the result). While the rule is on:
    /// - every fish gets an easy difficulty with speed 0: it never pulls, so holding the reel always wins (about 2.5 s from the
    ///   meter's start at 0.5, at 0.2 per second). The game's asset is never edited: one copy per original is made at runtime;
    /// - a bite waits until the player presses (vanilla: a missed bite after 3 s), and the wait for a bite is at most 2 s (vanilla 3 to 12);
    /// - the meter never drops under 0.1, so the fail RPC inside DriverUpdateCatching never fires;
    /// - the "press again" latch is set every frame, so the player only has to hold the reel button. The mod never reads input.
    /// - the "reel in" glyph is shown for the whole catch (the game only shows it when a fish sleeps, and these never pull).
    /// The child still casts, aims at the water, steers and reels. There is no instant catch.
    /// </summary>
    internal static class EasyFishing
    {
        private const float MaxWait = 2f, MeterFloor = 0.1f;
        // One easy copy per original difficulty asset, keyed on the original's instance id.
        private static readonly Dictionary<int, FishDifficultyScriptableObject> copies = new Dictionary<int, FishDifficultyScriptableObject>();
        private static bool loggedReady, loggedAwait, loggedCatch, loggedGlyph;

        internal static void Init(Harmony harmony)
        {
            var rod = typeof(FishingRod);
            Hook.Patch(harmony, AccessTools.Method(rod, "OnCatchableReady") ?? throw new MissingMethodException("FishingRod.OnCatchableReady"),
                postfix: new HarmonyMethod(typeof(EasyFishing), nameof(ReadyPostfix)));
            Hook.Patch(harmony, AccessTools.Method(rod, "DriverUpdateCatching") ?? throw new MissingMethodException("FishingRod.DriverUpdateCatching"),
                prefix: new HarmonyMethod(typeof(EasyFishing), nameof(CatchingPrefix)));
            Hook.Patch(harmony, AccessTools.Method(rod, "DriverUpdateCatching"), postfix: new HarmonyMethod(typeof(EasyFishing), nameof(CatchingPostfix)));
            Hook.Patch(harmony, AccessTools.Method(typeof(FishingSystem), "UpdateAwaitCatchable") ?? throw new MissingMethodException("FishingSystem.UpdateAwaitCatchable"),
                prefix: new HarmonyMethod(typeof(EasyFishing), nameof(AwaitPrefix)));
            // The private fields the patches use, plain C# in their own methods: a build without them fails here, not in the game's call.
            Touch(null);
            Plugin.L.LogInfo("Minigames: easy fishing patches applied (OnCatchableReady, DriverUpdateCatching, UpdateAwaitCatchable).");
        }

        /// <summary>The easy copy of <paramref name="original"/>: speed 0 and no reset in practice; every other value copied.</summary>
        internal static FishDifficultyScriptableObject EasyFor(FishDifficultyScriptableObject original)
        {
            int id = original.GetInstanceID();
            if (copies.TryGetValue(id, out var c) && c) return c;
            c = ScriptableObject.CreateInstance<FishDifficultyScriptableObject>();
            c.name = original.name + " (easy)";
            c.hideFlags = HideFlags.DontUnloadUnusedAsset;   // nothing in a scene refers to it: keep it through scene loads
            c.minSpeed = c.maxSpeed = 0f;
            c.minResetTime = c.maxResetTime = 1e6f;
            c.minSleepTime = original.minSleepTime;
            c.maxSleepTime = original.maxSleepTime;
            c.minPullSleepTime = original.minPullSleepTime;
            c.maxPullSleepTime = original.maxPullSleepTime;
            c.pullingSpeed = original.pullingSpeed;
            copies[id] = c;
            return c;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Touch(FishingRod r)
        {
            if (r == null) return;
            _ = r.readyCatchable_Difficulty; _ = r.actionInteract; _ = r.fishPullingValue; _ = r.bRealingInClicked;
            _ = r.fishTargetSpeed; _ = r.fishingJobUI; _ = r.bIsCatching;
        }

        private static void ReadyPostfix(FishingRod __instance)
        {
            try
            {
                if (Rules.On(Rule.EasyFishing)) Ready(__instance);
            }
            catch (Exception e)
            {
                if (!loggedReady) { loggedReady = true; Plugin.L.LogError($"Easy fishing: the OnCatchableReady postfix failed, vanilla fish: {e}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Ready(FishingRod rod)
        {
            var original = rod.readyCatchable_Difficulty;
            if (!original) return;
            rod.readyCatchable_Difficulty = EasyFor(original);
            var interact = rod.actionInteract;
            var pc = interact ? interact.GetDriverController() : null;
            if (pc && pc.IsLocal()) ClientMark.Note("Cheats Menu's easy fishing eased a bite");
            Easy.Kicked("fish", "easy fish for " + (ModdingToolkit.Net.PlayerFor(pc)?.Name ?? "the local player") + " (speed 0)");
        }

        private static void AwaitPrefix(float currentTime, FishingAwaitingCatchable catchable)
        {
            try
            {
                if (catchable == null || !Rules.On(Rule.EasyFishing)) return;
                if (catchable.bFoundCatchable) catchable.timeSinceEvent = currentTime;                 // the bite waits
                else if (catchable.secondsTillNextFind > MaxWait) catchable.secondsTillNextFind = MaxWait;   // and the next one comes soon
            }
            catch (Exception e)
            {
                if (!loggedAwait) { loggedAwait = true; Plugin.L.LogError($"Easy fishing: the bite timer prefix failed: {e}"); }
            }
        }

        private static void CatchingPrefix(FishingRod __instance)
        {
            try
            {
                if (!Rules.On(Rule.EasyFishing)) return;
                ClientMark.Note("Cheats Menu's easy fishing eased a catch");   // DriverUpdateCatching only runs for the player who fishes
                Catching(__instance);
            }
            catch (Exception e)
            {
                if (!loggedCatch) { loggedCatch = true; Plugin.L.LogError($"Easy fishing: the catching prefix failed: {e}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Catching(FishingRod rod)
        {
            if (rod.fishPullingValue < MeterFloor) rod.fishPullingValue = MeterFloor;
            rod.bRealingInClicked = true;   // the game's "pressed" latch; it still needs the button held to reel
            rod.fishTargetSpeed = 0f;       // left over from the last fish otherwise, until the first reset
        }

        /// <summary>
        /// With fish speed 0 the game never shows its "reel in" glyph (it only does when a fish sleeps after pulling), so it is shown here
        /// for the whole catch, with the same action name the game passes ("LeftArmGrab", FishingRod.cs, all four versions).
        /// The game hides it itself when a catch ends (StartCatching_Internal at the start; UIFishingJob.HideCatchingSlider, which
        /// both the success path and StopCatching_Internal call). A frame that ended the catch hides it here too: DriverUpdateCatching
        /// calls HideCatchingSlider and then returns, and nothing here may bring the glyph back.
        /// </summary>
        private static void CatchingPostfix(FishingRod __instance)
        {
            try
            {
                if (Rules.On(Rule.EasyFishing)) Glyph(__instance);
            }
            catch (Exception e)
            {
                if (!loggedGlyph) { loggedGlyph = true; Plugin.L.LogError($"Easy fishing: the reel glyph postfix failed: {e}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Glyph(FishingRod rod)
        {
            var ui = rod.fishingJobUI;
            if (!ui) return;
            float v = rod.fishPullingValue;
            if (rod.bIsCatching && v >= 0f && v < 1f) ui.ShowReadyToRealInGlyth("LeftArmGrab");
            else ui.HideReadyToRealInGlyth();
        }
    }
}
