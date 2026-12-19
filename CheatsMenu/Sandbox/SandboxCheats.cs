using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Spawn things, Noclip, Speed boost, Jump boost and Clear spawned, through the game's own Sandbox requests. Every
    /// machine asks with the vanilla client calls (<c>SandboxManager.Client*</c>); the host's gate (<see cref="SandboxGate"/>)
    /// lets them through when the rule is on. Modded remote players use the same calls.
    /// </summary>
    internal static class SandboxCheats
    {
        internal static void Init(PatchGroup group)
        {
            // Patches first: if any target is missing this throws, and the group removes them and the rules are marked
            // unavailable before anything below is registered.
            SpawnCatalog.Init();
            SandboxGate.Patch(group.Harmony);
            SandboxState.Init();
            AddCommands();
            Plugin.Instance.gameObject.AddComponent<SandboxTicker>();

            // Space vehicles are extra too: without them the spawn menu is the game's catalog, as before.
            try { SpaceVehicles.Init(); }
            catch (Exception e) { Plugin.L.LogWarning("Sandbox: Space vehicles can't be offered on this game version. " + e.Message); }

            // Vehicle protection is extra: an optional child, off alone if it fails (and removed with the Sandbox group if that
            // fails). Without it, spawning works with the vanilla overlap vanish.
            var protect = group.Optional("Vehicle protection", c => SpawnProtection.Patch(c.Harmony));
            if (!protect.Active)
                Plugin.L.LogWarning("Sandbox: vehicle protection isn't available on this game version, so a spawned vehicle vanishes any vehicle it overlaps, as in vanilla.");
        }

        // ---- menu ----

        internal static void AddMenuItems(MenuPage menu)
        {
            var p = menu.Player;
            if (p == null) return;
            if (Rules.On(Rule.Spawning)) AddSpawnRows(menu);
            if (Rules.On(Rule.Noclip))
                menu.AddToggle("Noclip", Icons.Noclip, () => SandboxState.ShownNoclip(p), on => { if (on != SandboxState.ShownNoclip(p)) Report(ToggleNoclip(p)); });
            if (Rules.On(Rule.SpeedBoost))
                menu.AddStepper("Speed", Icons.Here(Icons.Speed, Icons.SpaceSpeed), () => SandboxState.ShownSpeed(p), v => Report(SetBoost(p, true, v)), 0.5f, SandboxGate.MinBoost, SandboxGate.MaxBoost, "0.0#", "x");
            if (Rules.On(Rule.JumpBoost))
                menu.AddStepper("Jump", Icons.Jump, () => SandboxState.ShownJump(p), v => Report(SetBoost(p, false, v)), 0.5f, SandboxGate.MinBoost, SandboxGate.MaxBoost, "0.0#", "x");
            if (Rules.On(Rule.ClearSpawned))
                menu.AddButton("Clear spawned things", Icons.Clear, () => Report(Clear(p)));
        }

        // Arcade lists each spawner group (props, vehicles) as its own row that opens the group's icon grid. The Space
        // vehicles, which the game's catalog lacks, follow as a text submenu where they're offered.
        private static void AddSpawnRows(MenuPage menu)
        {
            var groups = SpawnCatalog.Groups();
            if (groups.Count == 0) { menu.Text("Spawn things: the game's catalog isn't loaded here."); return; }
            if (groups.Count == 1 && SpaceVehicles.Offered().Count == 0)
            {
                var only = groups[0];
                menu.AddGamePage("Spawn things", Icons.Spawn, _ => new SandboxPropCategoryMenu("Spawn things", only.Value));
                return;
            }
            menu.AddSubMenu("Spawn things", Icons.Spawn, page =>
            {
                foreach (var g in SpawnCatalog.Groups())
                {
                    var group = g;
                    page.GamePage(group.Key, _ => new SandboxPropCategoryMenu(group.Key, group.Value));
                }
                if (SpaceVehicles.Offered().Count > 0) page.SubMenu(SpaceVehicles.Group, AddSpaceRows);
            });
        }

        private static void AddSpaceRows(MenuPage page)
        {
            var p = page.Player;
            var offered = SpaceVehicles.Offered();
            if (offered.Count == 0) { page.Text("Space vehicles aren't offered here."); return; }
            foreach (var v in offered)
            {
                var prop = v.Value;
                page.Button(v.Key, () => Report(Spawn(p, prop)));
            }
        }

        private static void Report(string error)
        {
            if (error == null) return;
            Plugin.L.LogInfo("[sandbox] " + error);
            ModConsole.Print(error);
        }

        // ---- requests (menu and console) ----

        /// <summary>Sends the vanilla noclip toggle. Returns why it couldn't, or null.</summary>
        private static string ToggleNoclip(ModPlayer p)
        {
            if (!Ready(p, out var sm, out var pc, out var ch, out var why)) return why;
            bool next = !SandboxState.ShownNoclip(p);
            sm.ClientToggleNoClip(pc, ch);
            SandboxState.AskNoclip(p, next);
            return null;
        }

        /// <summary>Asks for this speed or jump (clamped to 0.5-3) as a delta from the current value, the way the vanilla call works.</summary>
        private static string SetBoost(ModPlayer p, bool speed, float target)
        {
            if (!Ready(p, out var sm, out var pc, out var ch, out var why)) return why;
            target = Mathf.Clamp(Mathf.Round(target * 100f) / 100f, SandboxGate.MinBoost, SandboxGate.MaxBoost);
            float now = speed ? SandboxState.ShownSpeed(p) : SandboxState.ShownJump(p);
            float delta = target - now;
            if (Mathf.Abs(delta) < 0.001f) return null;
            if (speed) { sm.ClientIncreasePlayerSpeed(pc, ch, delta); SandboxState.AskSpeed(p, target); }
            else { sm.ClientIncreasePlayerJump(pc, ch, delta); SandboxState.AskJump(p, target); }
            return null;
        }

        private static string Clear(ModPlayer p)
        {
            var sm = SpawnCatalog.Manager;
            var pc = SandboxState.ControllerOf(p);
            if (!sm || !pc) return "Clear spawned: the game isn't ready.";
            sm.ClientClearAllSpawnedObjects(pc);
            return null;
        }

        private static string Spawn(ModPlayer p, SandboxMenuPropScriptableObject prop)
        {
            var sm = SpawnCatalog.Manager;
            var pc = SandboxState.ControllerOf(p);
            if (!sm || !pc) return "Spawn: the game isn't ready.";
            sm.ClientSpawnProp(pc, prop);
            return null;
        }

        private static bool Ready(ModPlayer p, out SandboxManager sm, out PlayerController pc, out PlayerCharacter ch, out string why)
        {
            sm = SpawnCatalog.Manager;
            pc = SandboxState.ControllerOf(p);
            ch = pc ? pc.GetPlayerCharacter() : null;
            why = !sm || !pc ? "The game isn't ready." : !ch ? "You have no character right now." : null;
            return why == null;
        }

        // ---- console ----

        private static void AddCommands()
        {
            var mod = Plugin.Instance;
            Add(mod, "noclip", "noclip: fly through walls, again to stop (when the host allows it)", NoclipCommand);
            Add(mod, "speed", "speed <x>: your walking speed, 0.5 to 3 (1 is normal)", call => BoostCommand(call, true));
            Add(mod, "jump", "jump <x>: your jump height, 0.5 to 3 (1 is normal)", call => BoostCommand(call, false));
            Add(mod, "clearspawned", "clearspawned: remove everything spawned from the menu, everyone's", ClearCommand);
            Add(mod, "spawn", "spawn <name>: spawn a prop or vehicle in front of you. spawn list [filter]: the names", SpawnCommand);
        }

        private static void Add(Plugin mod, string name, string help, Action<ConsoleCall> run)
        {
            if (!ModConsole.Add(mod, name, help, run)) Plugin.L.LogWarning($"Sandbox: the console command '{name}' is taken by another mod.");
        }

        private static bool Allowed(ConsoleCall call, Rule rule)
        {
            if (call.Player == null) { call.Error("Not in a world."); return false; }
            if (Rules.On(rule)) return true;
            string why = Rules.Unavailable(rule);
            call.Error(why != null ? $"{Rules.Name(rule)}: {why}." : $"{Rules.Name(rule)} isn't allowed in this world.");
            return false;
        }

        private static void NoclipCommand(ConsoleCall call)
        {
            if (!Allowed(call, Rule.Noclip)) return;
            bool next = !SandboxState.ShownNoclip(call.Player);
            string err = ToggleNoclip(call.Player);
            if (err != null) call.Error(err); else call.Reply("Noclip: " + (next ? "ON" : "OFF"));
        }

        private static void BoostCommand(ConsoleCall call, bool speed)
        {
            var rule = speed ? Rule.SpeedBoost : Rule.JumpBoost;
            string what = speed ? "Speed" : "Jump";
            if (!Allowed(call, rule)) return;
            float now = speed ? SandboxState.ShownSpeed(call.Player) : SandboxState.ShownJump(call.Player);
            if (call.Args.Count == 0) { call.Reply($"{what}: {X(now)}. {what.ToLowerInvariant()} <x> sets it, 0.5 to 3."); return; }
            if (!call.TryFloat(0, out float v) || float.IsNaN(v) || float.IsInfinity(v)) { call.Error($"{what.ToLowerInvariant()} <x>, a number from 0.5 to 3"); return; }
            float target = Mathf.Clamp(Mathf.Round(v * 100f) / 100f, SandboxGate.MinBoost, SandboxGate.MaxBoost);
            string err = SetBoost(call.Player, speed, target);
            if (err != null) call.Error(err);
            else call.Reply($"{what}: {X(target)}" + (target != v ? " (0.5 to 3)" : ""));
        }

        private static void ClearCommand(ConsoleCall call)
        {
            if (!Allowed(call, Rule.ClearSpawned)) return;
            string err = Clear(call.Player);
            if (err != null) call.Error(err);
        }

        private static void SpawnCommand(ConsoleCall call)
        {
            if (!Allowed(call, Rule.Spawning)) return;
            var all = SpawnCatalog.Entries();
            if (all.Count == 0) { call.Error("Spawn: the game's catalog isn't loaded here."); return; }
            if (call.Args.Count == 0) { call.Reply($"spawn <name>: {all.Count} things. spawn list shows them, spawn list car filters."); return; }
            if (call.Args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                string filter = SpawnCatalog.Normalize(string.Join(" ", call.Args.Skip(1)));
                var hits = all.Where(e => filter.Length == 0 || e.Key.Contains(filter)).ToList();
                if (hits.Count == 0) { call.Reply("Nothing matches."); return; }
                foreach (var group in hits.GroupBy(e => e.Group))
                    foreach (var line in Lines(group.Key + ": ", group.Select(e => e.Name).Distinct()))
                        call.Reply(line);
                return;
            }
            string query = string.Join(" ", call.Args);
            var found = SpawnCatalog.Find(query, out var candidates);
            if (found == null)
            {
                if (candidates.Count == 0) call.Error($"Nothing called '{query}'. spawn list shows the names.");
                else call.Error($"'{query}' could be: " + string.Join(", ", candidates.Select(e => e.Name).Distinct().Take(12)) + (candidates.Count > 12 ? ", ..." : ""));
                return;
            }
            string err = Spawn(call.Player, found.Prop);
            if (err != null) call.Error(err); else call.Reply("Spawning " + found.Name + ".");
        }

        private static IEnumerable<string> Lines(string head, IEnumerable<string> names)
        {
            var line = new System.Text.StringBuilder(head);
            int n = 0;
            foreach (var name in names)
            {
                if (n > 0 && line.Length + name.Length > 100) { yield return line.ToString(); line.Clear().Append("  "); n = 0; }
                if (n > 0) line.Append(", ");
                line.Append(name);
                n++;
            }
            if (n > 0) yield return line.ToString();
        }

        private static string X(float v) => v.ToString("0.0#", CultureInfo.InvariantCulture) + "x";
    }
}
