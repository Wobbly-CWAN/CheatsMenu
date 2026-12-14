using System;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// Infinite money, for the local players of every modded machine: spends are skipped and the shown balance has a floor.
    /// Payouts still apply, and the real balance (what is saved) is untouched. The money counter shows ∞ (see MoneyHud).
    /// What a player buys for free lands in their own save. On an online client that's the player's own world, which the host's
    /// mark doesn't cover, so a notice says so when the host's rule arrives, and the first free purchase of the session marks
    /// that world too (D44).
    /// </summary>
    internal static class Money
    {
        private const int Floor = 999999;
        private static bool loggedSkip, loggedFloor;
        private static bool markWanted, markDone, warned;   // per session: the client's own world, marked once

        internal static void Init(Harmony harmony)
        {
            var emp = typeof(PlayerControllerEmployment);
            harmony.Patch(AccessTools.Method(emp, "UpdateMoney", new[] { typeof(int) }) ?? throw new MissingMethodException("PlayerControllerEmployment.UpdateMoney(int)"),
                prefix: new HarmonyMethod(typeof(Money), nameof(UpdateMoneyPrefix)));
            harmony.Patch(AccessTools.Method(emp, "GetLocalMoney", Type.EmptyTypes) ?? throw new MissingMethodException("PlayerControllerEmployment.GetLocalMoney()"),
                postfix: new HarmonyMethod(typeof(Money), nameof(GetLocalMoneyPostfix)));

            // Space is optional: it overrides GetLocalMoney with its own balance.
            // A direct type reference (Space.dll loads on demand) instead of a name search, which depends on load order.
            Type space = null;
            try { space = SpaceEmploymentType(); } catch (Exception e) { Plugin.L.LogWarning("Money: Space.dll isn't loadable: " + e.Message); }
            var spaceGet = space == null ? null : AccessTools.DeclaredMethod(space, "GetLocalMoney", Type.EmptyTypes);
            if (spaceGet == null) Plugin.L.LogInfo("Money: SpacePlayerControllerEmployment.GetLocalMoney not found, Space keeps its own balance display.");
            else harmony.Patch(spaceGet, postfix: new HarmonyMethod(typeof(Money), nameof(GetLocalMoneyPostfix)));

            Rules.Changed += OnRuleChanged;
            Net.SessionChanged += () => { markWanted = markDone = warned = false; };

            // The ∞ on the money counter is cosmetic: if it can't start, infinite money still works.
            try { MoneyHud.Init(harmony); }
            catch (Exception e) { Plugin.L.LogWarning("Money: the counter keeps showing the balance (" + e.Message + ")."); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Type SpaceEmploymentType() => typeof(SpacePlayerControllerEmployment);

        private static bool UpdateMoneyPrefix(int amount, PlayerController ___playerController)
        {
            try
            {
                if (amount >= 0 || !Rules.On(Rule.InfiniteMoney)) return true;
                bool skip = ___playerController != null && ___playerController.IsLocal();
                // Marking writes files: not inside the purchase. Tick does it next frame, on an online client only.
                if (skip && !markDone) markWanted = true;
                return !skip;
            }
            catch (Exception e)
            {
                if (!loggedSkip) { loggedSkip = true; Plugin.L.LogError($"Money: UpdateMoney prefix failed: {e}"); }
                return true;
            }
        }

        /// <summary>On an online client, the host's rules arrived with infinite money on: say what a free purchase means here.</summary>
        private static void OnRuleChanged(Rule r, bool on)
        {
            if (r != Rule.InfiniteMoney || !on || warned || !Net.IsOnlineClient) return;
            warned = true;
            foreach (var p in Net.LocalPlayers) Notice.Show(p, $"Buying for free marks your own world{ShopUnlocks.SlotText()} as cheated.");
        }

        /// <summary>
        /// Called every frame by the plugin. After the first free purchase of the session on an online client, marks the player's
        /// own world (the toolkit backs it up first). The host's world is already marked: cheats are on there.
        /// </summary>
        internal static void Tick()
        {
            if (!markWanted) return;
            markWanted = false;
            if (markDone || !Net.IsOnlineClient) return;
            markDone = true;
            if (!Achievements.Available) { Plugin.L.LogWarning("Money: achievements can't be switched off on this game version, so your own world isn't marked."); return; }
            if (Achievements.SwitchOffInMyWorld(Plugin.Instance, "Cheats Menu's infinite money paid for a purchase"))
                Plugin.L.LogInfo($"Money: a free purchase marked this machine's own world (slot {ModWorld.SaveSlot}) as cheated");
            else
            {
                Plugin.L.LogWarning("Money: a free purchase couldn't mark this machine's own world as cheated (see the toolkit's log line)");
                foreach (var p in Net.LocalPlayers) Notice.Show(p, "Your own world couldn't be marked as cheated (see the log).");
            }
        }

        private static void GetLocalMoneyPostfix(ref int __result, PlayerController ___playerController)
        {
            try
            {
                if (__result >= Floor || !Rules.On(Rule.InfiniteMoney)) return;
                if (___playerController != null && ___playerController.IsLocal()) __result = Floor;
            }
            catch (Exception e)
            {
                if (!loggedFloor) { loggedFloor = true; Plugin.L.LogError($"Money: GetLocalMoney postfix failed: {e}"); }
            }
        }
    }
}
