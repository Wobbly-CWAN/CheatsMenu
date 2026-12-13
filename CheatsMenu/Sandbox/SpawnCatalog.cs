using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>
    /// The game's spawn catalog, from <c>SandboxManager.categoriesData</c> (private): the same data the host bakes its
    /// list of valid spawnables from. Two spawner groups today (props and vehicles), each with icon categories.
    /// </summary>
    internal static class SpawnCatalog
    {
        internal sealed class Entry
        {
            internal string Name, Key, Group;
            internal SandboxMenuPropScriptableObject Prop;
        }

        private static AccessTools.FieldRef<SandboxManager, SandboxMenuPropSpawnerCategoriesData> categoriesRef;
        private static SandboxManager manager;
        private static SandboxManager builtFor;
        private static readonly List<Entry> entries = new List<Entry>();

        internal static void Init()
        {
            categoriesRef = AccessTools.FieldRefAccess<SandboxManager, SandboxMenuPropSpawnerCategoriesData>("categoriesData");
        }

        /// <summary>This scene's SandboxManager (every gamemode spawns one), or null.</summary>
        internal static SandboxManager Manager
        {
            get
            {
                if (!manager) manager = UnityEngine.Object.FindObjectOfType<SandboxManager>();
                return manager ? manager : null;
            }
        }

        /// <summary>The spawner groups that have something in them, with a label ("Props", "Vehicles").</summary>
        internal static List<KeyValuePair<string, SandBoxMenuPropSpawnerCategory>> Groups()
        {
            var list = new List<KeyValuePair<string, SandBoxMenuPropSpawnerCategory>>();
            var sm = Manager;
            var data = sm && categoriesRef != null ? categoriesRef(sm) : null;
            var spawners = data ? data.GetPropSpawners() : null;
            if (spawners == null) return list;
            foreach (var g in spawners)
                if (g != null && g.sandboxMenuCategories != null && g.sandboxMenuCategories.Any(c => c))
                    list.Add(new KeyValuePair<string, SandBoxMenuPropSpawnerCategory>(GroupLabel(g, list.Count), g));
            return list;
        }

        // The group's own title is a LocalizedString, and this mod doesn't reference Unity.Localization. Its icon
        // categories are named "PropSpawner_..." and "VehicleSpawner_...", which give "Props" and "Vehicles".
        private static string GroupLabel(SandBoxMenuPropSpawnerCategory g, int index)
        {
            var first = g.sandboxMenuCategories.FirstOrDefault(c => c);
            string name = first ? first.name : "";
            int at = name.IndexOf("Spawner_", StringComparison.OrdinalIgnoreCase);
            if (at > 0) return name.Substring(0, at) + "s";
            return "Group " + (index + 1);
        }

        /// <summary>Every valid prop in the catalog, named for the console.</summary>
        internal static List<Entry> Entries()
        {
            var sm = Manager;
            if (!sm) { entries.Clear(); builtFor = null; return entries; }
            if (ReferenceEquals(builtFor, sm) && entries.Count > 0) return entries;
            entries.Clear();
            builtFor = sm;
            var seen = new HashSet<SandboxMenuPropScriptableObject>();
            foreach (var g in Groups())
                foreach (var cat in g.Value.sandboxMenuCategories)
                {
                    if (!cat) continue;
                    var props = cat.GetProps();
                    if (props == null) continue;
                    foreach (var so in props)
                    {
                        if (!so || !so.IsValid() || !seen.Add(so)) continue;
                        string name = NameOf(so.name);
                        entries.Add(new Entry { Name = name, Key = Normalize(name), Group = g.Key, Prop = so });
                    }
                }
            entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        // "Vehicle_Combine Harvester_SandboxMenuPropScriptableObject" -> "Combine Harvester"
        private static string NameOf(string asset)
        {
            string s = asset ?? "";
            const string suffix = "SandboxMenuPropScriptableObject";
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - suffix.Length);
            s = s.Trim('_', ' ');
            int u = s.IndexOf('_');
            if (u > 0)
            {
                string head = s.Substring(0, u);
                if (head.StartsWith("Prop", StringComparison.OrdinalIgnoreCase) || head.StartsWith("Vehicle", StringComparison.OrdinalIgnoreCase))
                    s = s.Substring(u + 1);
            }
            s = s.Replace('_', ' ').Trim();
            return s.Length > 0 ? s : asset ?? "?";
        }

        internal static string Normalize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>The one entry the query names (whole name, then start, then anywhere), or null with the candidates.</summary>
        internal static Entry Find(string query, out List<Entry> candidates)
        {
            candidates = new List<Entry>();
            string q = Normalize(query ?? "");
            if (q.Length == 0) return null;
            var all = Entries();
            foreach (Func<Entry, bool> test in new Func<Entry, bool>[] { e => e.Key == q, e => e.Key.StartsWith(q, StringComparison.Ordinal), e => e.Key.Contains(q) })
            {
                var hits = all.Where(test).ToList();
                if (hits.Count == 0) continue;
                // The same name twice (one prop listed in two categories under different assets) counts as one.
                if (hits.Select(e => e.Key).Distinct().Count() == 1) return hits[0];
                candidates = hits;
                return null;
            }
            return null;
        }
    }
}
