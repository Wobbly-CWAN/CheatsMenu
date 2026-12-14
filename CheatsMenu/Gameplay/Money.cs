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
    /// that world too (D44, see ClientMark).
    /// </summary>
    internal static class Money
    {
        private const int Floor = 999999;
        private static bool loggedSkip, loggedFloor;
        private static bool warned;   // per session: the notice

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
            Net.SessionChanged += () => { warned = false; };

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
                // Marking writes files: not inside the purchase. ClientMark.Tick does it next frame, on an online client only.
                if (skip) ClientMark.Note("Cheats Menu's infinite money paid for a purchase");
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
