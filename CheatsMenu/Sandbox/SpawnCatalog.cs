using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>
    /// The game's spawn catalog: the same data the host bakes its list of valid spawnables from. From 1.0 it's
    /// <c>SandboxManager.categoriesData</c> (private), two spawner groups (props and vehicles) with icon categories.
    /// Before 1.0 the manager holds a flat category list (<c>GetCategories()</c>), grouped here by name.
    /// The console's list (<see cref="Entries"/>) also has the Space vehicles where they're offered (<see cref="SpaceVehicles"/>).
    /// </summary>
    internal static class SpawnCatalog
    {
        internal sealed class Entry
        {
            internal string Name, Key, Group;
            internal SandboxMenuPropScriptableObject Prop;
        }

        private static Func<SandboxManager, IList<SandBoxMenuPropSpawnerCategory>> source;
        private static SandboxManager manager;
        private static SandboxManager builtFor;
        private static int builtSpace;   // how many Space vehicles the cached entries have
        private static readonly List<Entry> entries = new List<Entry>();

        internal static void Init()
        {
            Exception modern = null;
            try { source = ModernSource(); }
            catch (Exception e) { modern = e; }
            if (source != null) return;
            var flat = AccessTools.Method(typeof(SandboxManager), "GetCategories", Type.EmptyTypes);
            if (flat == null || flat.ReturnType != typeof(SandboxMenuCategoryScriptableObject[]))
                throw new MissingFieldException("SandboxManager.categoriesData (and no GetCategories()): " + modern?.Message);
            SandboxManager flatFor = null;
            IList<SandBoxMenuPropSpawnerCategory> flatGroups = null;
            source = sm =>
            {
                if (!ReferenceEquals(flatFor, sm)) { flatFor = sm; flatGroups = GroupFlat((SandboxMenuCategoryScriptableObject[])flat.Invoke(sm, null)); }
                return flatGroups;
            };
            Plugin.L.LogInfo("Spawn catalog: this game lists spawnables without groups (before 1.0); grouped by category name.");
        }

        // Its own class and method: on a game without SandboxMenuPropSpawnerCategoriesData only these fail to load.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Func<SandboxManager, IList<SandBoxMenuPropSpawnerCategory>> ModernSource() => ModernCatalog.Source();

        private static class ModernCatalog
        {
            // The private field in plain C#: on a game without it (before 1.0) this method fails to compile, inside Init's try.
            internal static Func<SandboxManager, IList<SandBoxMenuPropSpawnerCategory>> Source()
            {
                Read(null);
                return sm =>
                {
                    var data = Read(sm);
                    return data ? data.GetPropSpawners() : null;
                };
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private static SandboxMenuPropSpawnerCategoriesData Read(SandboxManager sm) => sm != null ? sm.categoriesData : null;
        }

        /// <summary>A flat category list as spawner groups, one per name prefix ("PropSpawner_..." and "VehicleSpawner_..."), in first-seen order.</summary>
        private static SandBoxMenuPropSpawnerCategory[] GroupFlat(SandboxMenuCategoryScriptableObject[] cats)
        {
            if (cats == null) return null;
            var order = new List<string>();
            var byKey = new Dictionary<string, List<SandboxMenuCategoryScriptableObject>>();
            foreach (var c in cats)
            {
                if (!c) continue;
                int at = c.name.IndexOf("Spawner_", StringComparison.OrdinalIgnoreCase);
                string key = at > 0 ? c.name.Substring(0, at).ToLowerInvariant() : "";
                if (!byKey.TryGetValue(key, out var list)) { byKey[key] = list = new List<SandboxMenuCategoryScriptableObject>(); order.Add(key); }
                list.Add(c);
            }
            return order.Select(k => new SandBoxMenuPropSpawnerCategory { sandboxMenuCategories = byKey[k].ToArray() }).ToArray();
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
            var spawners = sm && source != null ? source(sm) : null;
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

        /// <summary>Every valid prop in the catalog, named for the console, and the Space vehicles where they're offered.</summary>
        internal static List<Entry> Entries()
        {
            var sm = Manager;
            if (!sm) { entries.Clear(); builtFor = null; return entries; }
            // The Space vehicles come and go without a new manager (the host's word arrives, a scene changes).
            var space = SpaceVehicles.Offered();
            if (ReferenceEquals(builtFor, sm) && builtSpace == space.Count && entries.Count > 0) return entries;
            entries.Clear();
            builtFor = sm;
            builtSpace = space.Count;
            foreach (var v in space)
                entries.Add(new Entry { Name = v.Key, Key = Normalize(v.Key), Group = SpaceVehicles.Group, Prop = v.Value });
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
