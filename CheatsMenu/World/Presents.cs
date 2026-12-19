using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Presents on the map": a world setting (the "For everyone" rules, off by default, owner 2026-12-14). While it's on, every local
    /// player gets a map and minimap icon for every present in this world (the island's 120, Space's 51) that their character hasn't
    /// collected. Local only: it shows on this PC's screens, from each player's own save, so it needs nothing from the host except the
    /// rule. There's no per-player switch: <see cref="Tick"/> keeps every local player switched on while the rule is.
    /// <list type="bullet">
    /// <item>The list is every loaded <c>WizardPresentData.GetWizardPresents()</c> (the island's is on the wizard tent; Space carries its own),
    /// merged by present GUID. Presents with <c>bShowOnMap == false</c> are skipped, and an interior present sits at its entrance
    /// (<c>PresentAdjustedPosition</c>), because the game hides mod icons while a player is inside a building.</item>
    /// <item>The icons are the toolkit's <see cref="ModMap"/> icons (category Gameplay, so jobs don't hide them), made once per world on
    /// the first switch-on and shown per player. The wizard's own paid hint is never touched.</item>
    /// <item>A present collected (<c>PlayerControllerUnlocker.onPresentCollected</c>) hides its icon for that player; their save loading
    /// (<c>PlayerController.onPersistentDataLoaded</c>) recomputes theirs. Both fire for remote players on the host too, so only local
    /// controllers are subscribed.</item>
    /// <item>The icons end with the world (the toolkit) and with the rule, and are made again when the rule is on in the next one.</item>
    /// </list>
    /// Every game member used is public and exists on all four supported builds (0.9.6.5 to 1.2). 0.9.6.5 has no Space, so it only ever
    /// finds the island's list.
    /// </summary>
    internal static class Presents
    {
        private sealed class Present { internal Guid Guid; internal ModMapIcon Icon; }

        private sealed class Switched
        {
            internal ModPlayer Player;
            internal PlayerController Pc;
            internal PlayerControllerUnlocker Unlocker;
            internal object DataLoaded, Collected;   // the event handles (Edition)
        }

        private static bool ready;
        private static List<Present> icons;             // null until the first switch-on in this world
        private static int totalPresents;               // every present the world lists, for the log and the count
        private static bool spriteLogged;               // once per world
        private static float nextSync;                  // Tick runs Sync once a second
        private static float retryAt;                   // after a failed switch-on (no list or no sprite yet), wait before trying again
        private static readonly HashSet<string> whyLogged = new HashSet<string>();   // once per world
        private static readonly Dictionary<uint, Switched> on = new Dictionary<uint, Switched>();
        private static readonly HashSet<uint> countLogged = new HashSet<uint>();

        internal static void Init(PatchGroup g)
        {
            // Nothing to patch. Fail here, not in a menu callback, if a game update renamed what this uses.
            g.MethodNoArgs(typeof(WizardPresentData), "GetWizardPresents");
            g.Field(typeof(WizardPresent), "presentGuidStr");
            g.Field(typeof(WizardPresent), "bShowOnMap");
            g.Property(typeof(WizardPresent), "PresentAdjustedPosition");
            g.Field(typeof(PlayerControllerUnlocker), "onPresentCollected");
            if (!Edition.HasDataLoadedEvent) throw new MissingMemberException("PlayerController.onPersistentDataLoaded");
            g.MethodNoArgs(typeof(PlayerController), "GetPlayerControllerUnlocker");
            g.MethodNoArgs(typeof(PlayerController), "GetPlayerPersistentData");
            g.Property(typeof(SavePlayerPersistentData), "MiscData");
            g.Method(typeof(PlayerMiscData), "IsPresentUnlocked", typeof(GameGuid));
            if (!ModMap.Available) throw new InvalidOperationException("the toolkit has no map icons on this game version");

            ModConsole.Add(Plugin.Instance, "presents", "presents: how many presents player 1 still has to find (the map icons are a world setting)", Command);
            ModWorld.Unloading += _ => Clear(true);
            Rules.Changed += (r, now) => { if (r != Rule.PresentsOnMap) return; if (!now) Clear(false); nextSync = 0f; retryAt = 0f; };
            ready = true;
        }

        // ================================================================== who sees them

        /// <summary>Called every frame by the plugin. Once a second: while the rule is on, every local player is switched on (a split-screen
        /// player who joins, or whose character appears, is picked up here) and players who left are dropped.</summary>
        internal static void Tick()
        {
            if (!ready || Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 1f;
            try { Sync(); }
            catch (Exception e) { Plugin.L.LogOnce("presents:sync", "Presents: keeping the icons up to date failed: " + e, BepInEx.Logging.LogLevel.Error); }
        }

        private static void Sync()
        {
            if (!Rules.On(Rule.PresentsOnMap)) { if (on.Count > 0 || icons != null) Clear(false); return; }
            var locals = Net.LocalPlayers;
            foreach (var id in on.Keys.ToList())
            {
                var s = on[id];
                if (s.Pc && locals.Any(lp => lp.NetworkId == id)) continue;
                Set(s.Player, false);   // left, or their character is gone
            }
            if (Time.unscaledTime < retryAt) return;
            foreach (var lp in locals)
            {
                if (on.ContainsKey(lp.NetworkId) || !(lp.GameController is PlayerController pc) || !pc) continue;
                string why = Set(lp, true);
                if (why == null) continue;
                if (whyLogged.Add(why)) Plugin.L.LogInfo("Presents: no icons yet: " + why);
                retryAt = Time.unscaledTime + 5f;
                break;
            }
        }

        // ================================================================== state

        internal static bool IsOn(ModPlayer p) => p != null && on.ContainsKey(p.NetworkId);

        /// <summary>How many icons this local player sees now (the uncollected presents, once their save is in).</summary>
        internal static int ShownCount(ModPlayer p) => icons == null || p == null ? 0 : icons.Count(i => i.Icon.IsShownTo(p));

        /// <summary>How many icons exist in this world (the presents that show on the map).</summary>
        internal static int IconCount => icons?.Count ?? 0;

        /// <summary>Switches it on or off for a local player. Returns why it didn't, or null.</summary>
        private static string Set(ModPlayer p, bool want)
        {
            if (!ready) return "Presents on the map isn't available in this game version.";
            if (p == null || !p.IsLocal) return "That's only for players on this PC.";
            if (!want)
            {
                if (!on.TryGetValue(p.NetworkId, out var gone)) return null;
                Unsubscribe(gone);
                on.Remove(p.NetworkId);
                if (icons != null) foreach (var i in icons) i.Icon.Hide(p);
                Plugin.L.LogInfo($"Presents: off for {p.Name}");
                return null;
            }
            if (!Rules.On(Rule.PresentsOnMap))
                return "Presents on the map is off in this world.";
            if (on.ContainsKey(p.NetworkId)) return null;
            var pc = p.GameController as PlayerController;
            if (!pc) return "Your character isn't in the world yet.";

            string why = Build();
            if (why != null) return why;
            var s = new Switched { Player = p, Pc = pc, Unlocker = pc.GetPlayerControllerUnlocker() };
            s.DataLoaded = Edition.OnDataLoaded(pc, OnDataLoaded);
            if (s.Unlocker) s.Collected = Edition.OnPresentCollected(s.Unlocker, OnCollected);
            on[p.NetworkId] = s;
            Refresh(s);
            return null;
        }

        /// <summary>Makes the world's icons, shown to nobody yet. Returns why it can't, or null (also when they already exist).</summary>
        private static string Build()
        {
            if (icons != null) return null;
            // Every WizardPresentData loaded, not just the wizard tent's: the island's sits on the tent, and Space's may be on another object.
            var seen = new HashSet<string>();
            var list = new List<WizardPresent>();
            foreach (var d in UnityEngine.Object.FindObjectsOfType<WizardPresentData>())
            {
                var ps = d ? d.GetWizardPresents() : null;
                if (ps == null) continue;
                foreach (var wp in ps) if (wp != null && seen.Add(wp.presentGuidStr ?? "")) list.Add(wp);
            }
            var all = list.ToArray();
            if (all.Length == 0) return "This place has no presents.";

            var sprite = ModMap.GameSprite("present");
            if (!spriteLogged)
            {
                spriteLogged = true;
                Plugin.L.LogInfo(sprite != null ? "Presents: present sprite: found" : "Presents: present sprite: missing, no icons");
            }
            if (sprite == null) return "The game's present icon isn't loaded here yet, so there's nothing to show.";

            var made = new List<Present>(all.Length);
            string error = null;
            var nobody = new ModPlayer[0];
            foreach (var wp in all)
            {
                if (wp == null || !wp.bShowOnMap || !Guid.TryParse(wp.presentGuidStr, out var guid)) continue;
                var icon = ModMap.Add(Plugin.Instance, "Present", wp.PresentAdjustedPosition, sprite, new ModMapIconOptions { Title = "Present", ShowTo = nobody });
                if (icon.Error != null) { error = icon.Error; continue; }
                made.Add(new Present { Guid = guid, Icon = icon });
            }
            if (error != null) Plugin.L.LogWarning($"Presents: {all.Length - made.Count} icons couldn't be added: {error}");
            if (made.Count == 0) return "The map couldn't take the present icons.";
            icons = made;
            totalPresents = all.Length;
            return null;
        }

        /// <summary>Shows this player the icons for what their character hasn't collected; hides the rest.</summary>
        private static void Refresh(Switched s)
        {
            if (icons == null) return;
            var misc = MiscOf(s.Pc);
            if (misc == null)
            {   // their save isn't in yet: OnDataLoaded comes back here
                foreach (var i in icons) i.Icon.Hide(s.Player);
                return;
            }
            int shown = 0;
            foreach (var i in icons)
            {
                if (misc.IsPresentUnlocked(i.Guid.ToGame())) i.Icon.Hide(s.Player);
                else { i.Icon.Show(s.Player); shown++; }
            }
            if (shown > 0) ClientMark.Note("Cheats Menu's presents on the map showed icons");   // a local player, and the icons come from their own save
            if (countLogged.Add(s.Player.NetworkId)) Plugin.L.LogInfo($"Presents: {shown} of {totalPresents} shown for {s.Player.Name}");
        }

        private static PlayerMiscData MiscOf(PlayerController pc)
        {
            if (!pc) return null;
            var data = pc.GetPlayerPersistentData();
            return data?.MiscData;
        }

        private static Switched For(PlayerController pc)
        {
            if (!pc) return null;
            foreach (var s in on.Values) if (s.Pc == pc) return s;
            return null;
        }

        private static void OnDataLoaded(PlayerController pc, SavePlayerPersistentData data)
        {
            try { var s = For(pc); if (s != null) Refresh(s); }
            catch (Exception e) { Plugin.L.LogError("Presents: refreshing after a save load failed: " + e); }
        }

        /// <summary>The game raised "collected" for this controller (its save already has the present). Also the self-test's entry point.</summary>
        internal static void OnCollected(PlayerController pc, Guid presentGuid)
        {
            try
            {
                var s = For(pc);
                if (s == null || icons == null) return;
                foreach (var i in icons) if (i.Guid == presentGuid) i.Icon.Hide(s.Player);
            }
            catch (Exception e) { Plugin.L.LogError("Presents: hiding a collected present failed: " + e); }
        }

        private static void Unsubscribe(Switched s)
        {
            if (s.Pc && s.DataLoaded != null) Edition.OffDataLoaded(s.Pc, s.DataLoaded);
            if (s.Unlocker && s.Collected != null) Edition.OffPresentCollected(s.Unlocker, s.Collected);
        }

        /// <summary>Removes every icon and every switch-on. <paramref name="newWorld"/>: also forget what was logged for this world.</summary>
        private static void Clear(bool newWorld)
        {
            if (on.Count > 0 || icons != null)
            {
                foreach (var s in on.Values) { try { Unsubscribe(s); } catch { } }
                on.Clear();
                if (icons != null) foreach (var i in icons) { try { i.Icon.Dispose(); } catch { } }
                icons = null;
            }
            if (newWorld) { spriteLogged = false; countLogged.Clear(); whyLogged.Clear(); retryAt = 0f; }
        }

        // ================================================================== console

        private static void Command(ConsoleCall call)
        {
            var p = call.Player;
            if (p == null) { call.Error("Not in a world."); return; }
            if (!Rules.On(Rule.PresentsOnMap))
            {
                call.Reply("Presents on the map is off in this world. Turn it on in Pause > Mods > This world > Cheats Menu, or with the config command.");
                return;
            }
            call.Reply(IsOn(p) ? $"Presents on the map: {ShownCount(p)} of {totalPresents} still to find." : "Presents on the map: on, but there are no icons yet (see the log).");
        }
    }
}
