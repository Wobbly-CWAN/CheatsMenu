using System;
using System.Globalization;
using HarmonyLib;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// "Add money": a player adds a fixed amount to their own balance from the mods menu (or "money &lt;amount&gt;" in the console).
    /// Money lives in each player's own save, so it's added on the player's own machine, through the game's UpdateMoney: the HUD
    /// updates and Space adds to its own balance. The host decides whether it's allowed.
    /// The island caps the balance at int.MaxValue, but Space's OnUpdateMoney doesn't (it would wrap negative, then reset to 0),
    /// so the amount is cut to what fits.
    /// </summary>
    internal static class AddMoney
    {
        /// <summary>
        /// The menu's amounts, from the game's 1.2 prices: clothes cost 10-600, a pet or vehicle 200-2,000, a house 500-11,000.
        /// So 100 is a few clothes, 1,000 any pet or vehicle, 10,000 nearly any house, 100,000 a shopping spree.
        /// </summary>
        internal static readonly int[] Amounts = { 100, 1000, 10000, 100000 };

        internal static void Init(Harmony harmony)
        {
            // Nothing to patch; fail here (not in a menu callback) if a game update renamed the method.
            if (AccessTools.Method(typeof(PlayerControllerEmployment), "UpdateMoney", new[] { typeof(int) }) == null)
                throw new MissingMethodException("PlayerControllerEmployment.UpdateMoney(int)");
            ModConsole.Add(Plugin.Instance, "money", "money <amount>: add money to your own balance", MoneyCommand);
        }

        internal static void AddMenuItems(MenuPage menu)
        {
            var player = menu.Player;
            if (player == null || !player.IsLocal || !Rules.On(Rule.AddMoney)) return;
            menu.SubMenu("Add money", page =>
            {
                Notice.AddRows(page);   // "Added 10,000." shows here, where the player clicked
                page.Text("Adds to your own balance. It stays after cheats are off.");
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
            try
            {
                var pc = player.GameController as PlayerController;
                var emp = pc ? pc.GetPlayerControllerEmployment() : null;
                if (!emp) return "You can't get money right now.";
                // With infinite money on, GetLocalMoney shows a floor, so the before/after check only works with it off.
                bool canCheck = !Rules.On(Rule.InfiniteMoney);
                int before = emp.GetLocalMoney();
                // With infinite money on, `before` may be the floor rather than the real balance; that only leaves less room.
                int room = int.MaxValue - Math.Max(0, before);
                if (room <= 0) return "Your balance is already at the most the game can hold.";
                int add = Math.Min(amount, room);
                emp.UpdateMoney(add);
                if (canCheck && emp.GetLocalMoney() == before) return "That didn't work (your save isn't loaded yet?).";
                Plugin.L.LogInfo($"Added {add} to {player}'s balance.");
                return "Added " + Format(add) + (add < amount ? " (the most the game can hold)." : ".");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Adding money failed: " + e);
                return "That didn't work.";
            }
        }

        private static void MoneyCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player."); return; }
            if (!call.TryInt(0, out int amount) || amount <= 0) { call.Error("money <amount>, for example money 10000."); return; }
            string result = Give(call.Player, amount);
            if (result.StartsWith("Added", StringComparison.Ordinal)) call.Reply(result); else call.Error(result);
        }
    }
}
