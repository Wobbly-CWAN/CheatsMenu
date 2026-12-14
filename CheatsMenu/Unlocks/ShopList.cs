using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ModdingToolkit;

namespace CheatsMenu
{
    internal enum UnlockKind { Clothes, Vehicles }

    /// <summary>
    /// What the shops sell, minus every mission and museum reward: one list per game version, embedded from
    /// <c>Data/shop-items-&lt;version&gt;.tsv</c> (written by tools/unlockdata). Each row is <c>kind sub guid name</c>:
    /// kind <c>clothes</c> (sub hat, top, bottom or outfit) or <c>vehicle</c> (sub Game or Space, the game's two vehicle lists).
    /// The guid is the item GUID the game saves and compares (ClothingAssetReference.clothingGuid, VehicleAssetReference.vehicleGuid),
    /// not the Addressables asset GUID. No game types here.
    /// </summary>
    internal static class ShopList
    {
        internal sealed class Item
        {
            internal UnlockKind Kind;
            internal string Sub;
            internal Guid Guid;
            internal string Name;
        }

        private static readonly Regex ResourceName = new Regex(@"shop-items-(\d+(?:\.\d+){1,3})\.tsv$", RegexOptions.IgnoreCase);

        /// <summary>The rows of the list in use; empty until <see cref="Load"/> succeeded.</summary>
        internal static IReadOnlyList<Item> Items { get; private set; } = new Item[0];

        /// <summary>The game version the list in use was made for, e.g. 1.2.0.0.</summary>
        internal static string ListVersion { get; private set; }

        /// <summary>Why there's no list, or null.</summary>
        internal static string Problem { get; private set; } = "not loaded";

        /// <summary>
        /// Picks the list for the running game version, or the newest one for a version the mod has none for (logged).
        /// False when the build carries no usable list; <see cref="Problem"/> says why.
        /// </summary>
        internal static bool Load()
        {
            var asm = typeof(ShopList).Assembly;
            var lists = new List<KeyValuePair<Version, string>>();
            foreach (var res in asm.GetManifestResourceNames())
            {
                var m = ResourceName.Match(res);
                if (m.Success && TryVersion(m.Groups[1].Value, out var v)) lists.Add(new KeyValuePair<Version, string>(v, res));
            }
            if (lists.Count == 0) { Problem = "this build of Cheats Menu has no shop list"; return false; }
            lists.Sort((a, b) => b.Key.CompareTo(a.Key));   // newest first

            var game = GameInfo.Version == null ? null : Four(GameInfo.Version);
            var pick = lists.Find(l => game != null && l.Key == game);
            if (pick.Value == null)
            {
                pick = lists[0];
                Plugin.L.LogInfo($"Unlock: there's no shop list for game {(game == null ? "(version unknown)" : game.ToString())}, so the newest one is used, made for {pick.Key}.");
            }

            var items = new List<Item>();
            int bad = 0;
            string firstBad = null;
            using (var s = asm.GetManifestResourceStream(pick.Value))
            {
                if (s == null) { Problem = "the shop list can't be read"; return false; }
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    bool header = false;
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        line = line.TrimEnd('\r');
                        if (line.Length == 0 || line[0] == '#') continue;
                        var cols = line.Split('\t');
                        if (!header)
                        {
                            header = true;
                            if (cols.Length < 4 || cols[0] != "kind" || cols[1] != "sub" || cols[2] != "guid" || cols[3] != "name")
                            {
                                Problem = "the shop list's header isn't \"kind sub guid name\"";
                                return false;
                            }
                            continue;
                        }
                        var item = Parse(cols);
                        if (item != null) items.Add(item);
                        else { bad++; if (firstBad == null) firstBad = line; }
                    }
                }
            }
            if (bad > 0) Plugin.L.LogWarning($"Unlock: {bad} row(s) of the shop list were skipped, the first: {firstBad}");
            if (items.Count == 0) { Problem = "the shop list is empty"; return false; }
            Items = items;
            ListVersion = pick.Key.ToString();
            Problem = null;
            Plugin.L.LogInfo($"Unlock: shop list for game {ListVersion}: {items.FindAll(i => i.Kind == UnlockKind.Clothes).Count} clothes, {items.FindAll(i => i.Kind == UnlockKind.Vehicles).Count} vehicles");
            return true;
        }

        private static Item Parse(string[] cols)
        {
            if (cols.Length < 4) return null;
            UnlockKind kind;
            if (cols[0] == "clothes") kind = UnlockKind.Clothes;
            else if (cols[0] == "vehicle") kind = UnlockKind.Vehicles;
            else return null;
            if (!Guid.TryParseExact(cols[2], "N", out var guid) || guid == Guid.Empty) return null;
            return new Item { Kind = kind, Sub = cols[1], Guid = guid, Name = cols[3] };
        }

        private static bool TryVersion(string s, out Version v)
        {
            v = null;
            if (!Version.TryParse(s, out var parsed)) return false;
            v = Four(parsed);
            return true;
        }

        // 1.2 and 1.2.0.0 compare equal.
        private static Version Four(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }
}
