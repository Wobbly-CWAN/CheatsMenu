using System;
using System.Globalization;
using HarmonyLib;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// "Add money": a player adds a fixed amount to their own balance from the mods menu. The console's money command is the
    /// toolkit's. The money itself goes through the toolkit (ModPlayer.AddMoney), on the player's own machine, which keeps the
    /// balance within the game's cap; the host decides whether it's allowed (the toolkit's permissions, see <see cref="Policy"/>).
    /// </summary>
    internal static class AddMoney
    {
        /// <summary>
        /// The menu's amounts, from the game's 1.2 prices: clothes cost 10-600, a pet or vehicle 200-2,000, a house 500-11,000.
        /// So 100 is a few clothes, 1,000 any pet or vehicle, 10,000 nearly any house, 100,000 a shopping spree.
        /// </summary>
        internal static readonly int[] Amounts = { 100, 1000, 10000, 100000 };

        private const string Capability = "moddingtoolkit.money";

        internal static void Init(Harmony harmony)
        {
            // Nothing to patch; fail here (not in a menu callback) if a game update renamed the method.
            if (AccessTools.Method(typeof(PlayerControllerEmployment), "UpdateMoney", new[] { typeof(int) }) == null)
                throw new MissingMethodException("PlayerControllerEmployment.UpdateMoney(int)");
        }

        internal static void AddMenuItems(MenuPage menu)
        {
            var player = menu.Player;
            if (player == null || !player.IsLocal || !Rules.On(Rule.AddMoney)
                || ModPermissions.Can(player, Capability).State != ModPermissionState.Yes) return;
            menu.AddSubMenu("Add money", Icons.Here(Icons.Money, Icons.SpaceMoney), page =>
            {
                page.Info("Adds to your own balance. It stays after cheats are off.");
                if (Net.IsOnlineClient && Achievements.Available) page.Info($"Your own world{ShopUnlocks.SlotText()} will be marked as cheated the first time: no achievements there. It's backed up first.");
                foreach (int amount in Amounts)
                {
                    int a = amount;
                    page.Button("+" + Format(a), () => Notice.Show(player, Give(player, a)));
                }
            });
        }

        internal static string Format(int amount) => amount.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>Adds the amount to a local player's balance. Returns the message for the player.</summary>
        internal static string Give(ModPlayer player, int amount)
        {
            if (player == null || !player.IsLocal) return "You can only add money to your own balance.";
            if (!Rules.On(Rule.AddMoney))
                return Rules.Loaded ? "Adding money isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?).";
            if (amount <= 0) return "Pick an amount above 0.";
            var can = ModPermissions.Can(player, Capability);
            if (can.State != ModPermissionState.Yes) return can.State == ModPermissionState.No ? can.Reason : "Waiting for the host.";
            try
            {
                ModMoneyResult result = null;
                Money.ShowReal = true;
                try { player.AddMoney(Plugin.Instance, amount, r => result = r); }
                finally { Money.ShowReal = false; }
                switch (result?.Status)
                {
                    case ModMoneyStatus.Done:
                        int added = result.After.GetValueOrDefault() - result.Before.GetValueOrDefault();
                        Plugin.L.LogInfo($"Added {added} to {player}'s balance.");
                        return "Added " + Format(added) + (added < amount ? " (the most the game can hold)." : ".");
                    case ModMoneyStatus.Unchanged: return "Your balance is already at the most the game can hold.";
                    case ModMoneyStatus.NoSave:
                    case ModMoneyStatus.NotInWorld: return "You can't get money right now.";
                    case ModMoneyStatus.Failed: return "That didn't work (see the log).";
                    default: return "That didn't work.";
                }
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Adding money failed: " + e);
                return "That didn't work.";
            }
        }
    }
}
