using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// "Unlock shop items": one click per kind unlocks, for the player's own character, everything the shops sell that isn't a
    /// mission or museum reward (<see cref="ShopList"/>). It runs on the player's own machine, where the character is saved
    /// (SaveSlot_M/PlayerData_N.sav); the host only decides whether it's allowed. No undo: the world is backed up first.
    /// <list type="number">
    /// <item>The rule is on (a client reads the host's), and this player's save is in.</item>
    /// <item>The game saves (ModSaves.SaveNow), then the slot is backed up once per game run. Either failing stops before any change.</item>
    /// <item>On an online client the player's own world is marked as cheated (Achievements.SwitchOffInMyWorld); that failing stops too.</item>
    /// <item>Clothes go through the game's UnlockClothing with this mod as the caller (a ClothesShop caller would complete the
    /// buy-clothes mission), 8 at a time, each polled with IsClothingUnlocked until owned or timed out. Vehicles go through the
    /// game's UnlockVehicle one at a time (it instantiates the prefab, non-networked, to export its default paint).</item>
    /// <item>The game saves again and the player gets a notice.</item>
    /// </list>
    /// Vehicles unlock only in their own world: island vehicles on the island, Space ships in Space, as the game's shops do.
    /// UnlockVehicle runs the prefab's Awake, and a Space ship's sound component looks up its FMOD events there; Space's bank
    /// loads only with Space (and the island's only with the island), so the other world's prefabs aren't made here.
    /// One unlock at a time on this machine, for all local players: the game's clothes loader can drop the second of two
    /// overlapping loads of one piece.
    /// </summary>
    internal static class ShopUnlocks
    {
        private const int ClothesAtOnce = 8;
        private const float ClothesTimeout = 20f, VehicleTimeout = 30f, RefreshEvery = 0.25f;

        private static bool ready;
        private static Job job;
        private static readonly HashSet<int> backedUp = new HashSet<int>();   // slots backed up this game run

        internal static void Init(PatchGroup g)
        {
            // Nothing to patch. Fail here, not in a menu callback, if a game update renamed what this calls.
            g.Method(typeof(PlayerControllerUnlocker), "UnlockClothing", Edition.CallerType, typeof(ClothingAssetReference));
            g.Method(typeof(PlayerControllerUnlocker), "IsClothingUnlocked", typeof(ClothingAssetReference));
            g.Method(typeof(PlayerControllerUnlocker), "UnlockVehicle", typeof(VehicleAssetReference));
            g.Method(typeof(PlayerControllerUnlocker), "IsVehicleUnlocked", typeof(GameGuid));
            g.Method(typeof(ClothingManager), "GetAllClothingReferences", typeof(ClothingSelectionType));
            g.Method(typeof(ClothingManager), "GetClothingReference", typeof(GameGuid));
            g.Method(typeof(VehicleManager), "GetVehicleReference", typeof(GameGuid));
            g.MethodNoArgs(typeof(PlayerController), "HasRecievedSave");
            g.MethodNoArgs(typeof(PlayerController), "GetPlayerControllerUnlocker");
            if (!ShopList.Load()) throw new InvalidOperationException("Unlock shop items: " + ShopList.Problem);

            ModConsole.Add(Plugin.Instance, "unlock", "unlock: what's left to unlock. unlock clothes|vehicles confirm: unlock everything the shops sell, for your character (can't be undone)", Command);
            ModWorld.Unloading += _ => OnUnloading();
            Edition.AddComponent<UnlockTicker>();
            ready = true;
        }

        // ================================================================== what there is to unlock

        private sealed class Entry
        {
            internal ShopList.Item Item;
            internal ClothingAssetReference Clothing;
            internal VehicleAssetReference Vehicle;
        }

        /// <summary>The list's items of one kind that this game has, for where the player is.</summary>
        private sealed class Catalog
        {
            internal UnlockKind Kind;
            internal bool Space;            // vehicles: the Space list (in Space), else the island's
            internal int Listed;
            internal int TypeMismatch;      // clothes the list files under another type than the game (still unlocked)
            internal int OtherWorld;        // vehicles of the other world that this game has (for the note)
            internal readonly List<Entry> Found = new List<Entry>();
            internal string Problem;        // why nothing can be listed here, or null
        }

        /// <summary>What a row calls the kind here: "Clothes", "Vehicles" (island), "Space ships".</summary>
        private static string Title(UnlockKind kind, bool space) => kind == UnlockKind.Clothes ? "Clothes" : space ? "Space ships" : "Vehicles";

        /// <summary>The kind in a sentence: "clothes pieces", "vehicles", "Space ships".</summary>
        private static string Noun(UnlockKind kind, bool space) => kind == UnlockKind.Clothes ? "clothes pieces" : space ? "Space ships" : "vehicles";

        private static Catalog Match(UnlockKind kind)
        {
            var c = new Catalog { Kind = kind };
            if (kind == UnlockKind.Clothes) MatchClothes(c);
            else MatchVehicles(c);
            return c;
        }

        private static void MatchClothes(Catalog c)
        {
            var items = ShopList.Items.Where(i => i.Kind == UnlockKind.Clothes).ToList();
            c.Listed = items.Count;
            var cm = UnitySingleton<ClothingManager>.GetRawInstance();
            if (!cm) { c.Problem = "the game's clothes aren't loaded here"; return; }
            // Any lookup by GUID bakes the catalog. The per-type lookup doesn't, and on 0.9.6.5 it throws until something has.
            cm.GetClothingReference(Guid.Empty.ToGame());
            var byGuid = new Dictionary<Guid, ClothingAssetReference>();
            foreach (var type in new[] { ClothingSelectionType.Hat, ClothingSelectionType.Top, ClothingSelectionType.Bottom, ClothingSelectionType.Outfit })
            {
                var refs = cm.GetAllClothingReferences(type);
                if (refs == null) continue;
                foreach (var r in refs)
                {
                    if (r == null) continue;
                    var guid = r.clothingGuid.ToGuid();
                    if (guid != Guid.Empty && !byGuid.ContainsKey(guid)) byGuid[guid] = r;
                }
            }
            foreach (var i in items)
            {
                if (!byGuid.TryGetValue(i.Guid, out var r)) continue;
                if (!string.Equals(i.Sub, r.selectionType.ToString(), StringComparison.OrdinalIgnoreCase)) c.TypeMismatch++;
                c.Found.Add(new Entry { Item = i, Clothing = r });
            }
        }

        private static void MatchVehicles(Catalog c)
        {
            bool island = Where.OnIsland(), space = Where.InSpace();
            c.Space = space;
            if (!island && !space) { c.Problem = "only on the island or in Space"; return; }
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            if (!vm) { c.Problem = "the game's vehicles aren't loaded here"; return; }
            string here = space ? "Space" : "Game";
            foreach (var i in ShopList.Items)
            {
                if (i.Kind != UnlockKind.Vehicles) continue;
                bool mine = string.Equals(i.Sub, here, StringComparison.OrdinalIgnoreCase);
                if (mine) c.Listed++;
                var r = vm.GetVehicleReference(i.Guid.ToGame());
                if (r == null) continue;
                if (mine) c.Found.Add(new Entry { Item = i, Vehicle = r });
                else c.OtherWorld++;
            }
        }

        private static bool Owned(PlayerControllerUnlocker u, Entry e) =>
            e.Clothing != null ? u.IsClothingUnlocked(e.Clothing) : e.Vehicle != null && u.IsVehicleUnlocked(e.Vehicle.vehicleGuid);

        /// <summary>The player's controller and unlocker, once their character's save is in; or why not.</summary>
        private static string Character(ModPlayer p, out PlayerController pc, out PlayerControllerUnlocker u)
        {
            pc = null; u = null;
            if (p == null || !p.IsLocal) return "You can only unlock things for your own character.";
            pc = p.GameController as PlayerController;
            if (!pc) return "Your character isn't here yet.";
            if (!pc.HasRecievedSave() || pc.GetPlayerPersistentData() == null) return "Your character's save isn't loaded yet. Try again in a moment.";
            u = pc.GetPlayerControllerUnlocker();
            return u ? null : "Your character isn't ready yet. Try again in a moment.";
        }

        private static int CountOwned(PlayerControllerUnlocker u, Catalog c) => c.Found.Count(e => Owned(u, e));

        private static void LogCounts(ModPlayer p, Catalog c, int owned, int toUnlock)
        {
            string extra = c.TypeMismatch > 0 ? $", {c.TypeMismatch} filed under another clothes type than the game's" : "";
            Plugin.L.LogInfo($"Unlock: {Noun(c.Kind, c.Space)} for {p}: listed {c.Listed}, found in the game {c.Found.Count}, owned {owned}, to unlock {toUnlock}{extra} (shop list for game {ShopList.ListVersion})");
        }

        // ================================================================== the job

        private enum Phase { Saving, Unlocking, Finishing }

        private sealed class Job
        {
            internal ModPlayer Player;
            internal PlayerController Pc;
            internal PlayerControllerUnlocker Unlocker;
            internal UnlockKind Kind;
            internal bool Space;
            internal int Slot;
            internal List<Entry> Todo;
            internal int Next, Done, Failed;
            internal readonly Dictionary<Entry, float> InFlight = new Dictionary<Entry, float>();
            internal readonly List<string> FailedNames = new List<string>();
            internal Phase Phase;
            internal string Stopped;        // why it stopped early, or null
            internal float LastRefresh;
            internal int ShownProgress = -1;

            internal string Noun => ShopUnlocks.Noun(Kind, Space);
            internal int Processed => Done + Failed;
        }

        private static string Progress(Job j)
        {
            string what = j.Kind == UnlockKind.Clothes ? "clothes" : j.Space ? "Space ships" : "vehicles";
            switch (j.Phase)
            {
                case Phase.Saving: return $"Unlocking {what}: saving your world first";
                case Phase.Finishing: return $"Unlocking {what}: saving";
                default: return $"Unlocking {what}: {j.Processed} of {j.Todo.Count}";
            }
        }

        /// <summary>
        /// Starts unlocking one kind for a local player. Returns the message for the player; <paramref name="started"/> tells
        /// whether it began (then the result comes later as a notice).
        /// </summary>
        private static string Start(ModPlayer p, UnlockKind kind, out bool started)
        {
            started = false;
            if (!ready) return "Unlocking shop items isn't available on this game version.";
            if (!Rules.On(Rule.UnlockShopItems))
                return Rules.Loaded ? "Unlocking shop items isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?).";
            if (job != null)
                return job.Player.Equals(p) ? Progress(job) + "." : $"{job.Player.Name} is unlocking right now. Try again when that's done.";
            var why = Character(p, out var pc, out var u);
            if (why != null) return why;
            var c = Match(kind);
            if (c.Problem != null) return Title(kind, c.Space) + ": " + c.Problem + ".";
            var todo = c.Found.Where(e => !Owned(u, e)).ToList();
            LogCounts(p, c, c.Found.Count - todo.Count, todo.Count);
            if (c.Found.Count == 0) return $"The game has none of the {Noun(kind, c.Space)} the shops sell.";
            if (todo.Count == 0) return $"You already own every {Noun(kind, c.Space).TrimEnd('s')} the shops sell.";
            int slot = ModWorld.SaveSlot;
            if (slot < 1) return "Your world's save slot isn't known, so nothing was unlocked.";

            var j = new Job { Player = p, Pc = pc, Unlocker = u, Kind = kind, Space = c.Space, Slot = slot, Todo = todo, Phase = Phase.Saving };
            job = j;
            started = true;
            Plugin.L.LogInfo($"Unlock: {p} starts unlocking {todo.Count} {j.Noun} (slot {slot}); saving first");
            ModSaves.SaveNow(Plugin.Instance, ok => OnSaved(j, ok));
            return "Saving and backing up your world first.";
        }

        // Steps 2 and 3: the save ran, so back up, then (online client) mark the player's own world. Only then change anything.
        private static void OnSaved(Job j, bool ok)
        {
            if (job != j) return;
            try { AfterSave(j, ok); }
            catch (Exception e) { Plugin.L.LogError("Unlock: preparing failed: " + e); End(j, "Something went wrong, so nothing was unlocked (see the log)."); }
        }

        private static void AfterSave(Job j, bool ok)
        {
            if (!ok) { End(j, "The game didn't save, so nothing was unlocked. Try again."); return; }
            if (!Alive(j)) { End(j, null); return; }
            if (!Rules.On(Rule.UnlockShopItems)) { End(j, "The rule was switched off, so nothing was unlocked."); return; }
            if (!backedUp.Contains(j.Slot))
            {
                var path = ModSaves.BackupMyWorld(Plugin.Instance, "before unlocking shop " + j.Noun);
                if (path == null) { End(j, "Your world couldn't be backed up, so nothing was unlocked."); return; }
                backedUp.Add(j.Slot);
                Plugin.L.LogInfo($"Unlock: slot {j.Slot} backed up to {path}");
            }
            if (Net.IsOnlineClient)
            {
                // As on the host (Rules.MarkAchievements): where the game's achievement code can't be blocked, cheats go on anyway.
                if (!Achievements.Available) Plugin.L.LogOnce("unlock achievements", "Unlock: achievements can't be switched off on this game version; unlocking anyway.");
                else if (!Achievements.SwitchOffInMyWorld(Plugin.Instance, "Cheats Menu unlocked shop items"))
                {
                    End(j, "Nothing unlocked: your own world couldn't be marked as cheated.");
                    return;
                }
            }
            j.Phase = Phase.Unlocking;
            Plugin.L.LogInfo($"Unlock: unlocking {j.Todo.Count} {j.Noun} for {j.Player}");
            RefreshFor(j, true);
        }

        /// <summary>" (slot N)", or nothing while no slot is known.</summary>
        internal static string SlotText() { int s = ModWorld.SaveSlot; return s > 0 ? $" (slot {s})" : ""; }

        private static bool Alive(Job j) => j.Pc && j.Unlocker && j.Player.IsValid;

        /// <summary>Step 4, once a frame: poll what's in flight, start more, and save when all are done.</summary>
        internal static void Tick()
        {
            var j = job;
            if (j == null || j.Phase != Phase.Unlocking) return;
            if (!Alive(j)) { Plugin.L.LogInfo($"Unlock: {j.Player} left; stopped after {j.Done} of {j.Todo.Count} {j.Noun}"); End(j, null); return; }
            if (j.Stopped == null && !Rules.On(Rule.UnlockShopItems)) j.Stopped = "the rule was switched off";

            float now = Time.realtimeSinceStartup;
            float timeout = j.Kind == UnlockKind.Clothes ? ClothesTimeout : VehicleTimeout;
            if (j.InFlight.Count > 0)
                foreach (var kv in j.InFlight.ToList())
                {
                    if (Owned(j.Unlocker, kv.Key)) { j.Done++; j.InFlight.Remove(kv.Key); }
                    else if (now - kv.Value > timeout)
                    {
                        j.Failed++;
                        j.InFlight.Remove(kv.Key);
                        j.FailedNames.Add(kv.Key.Item.Name);
                        Plugin.L.LogWarning($"Unlock: {kv.Key.Item.Name} ({kv.Key.Item.Guid:N}) didn't unlock within {timeout:0} s");
                    }
                }

            int atOnce = j.Kind == UnlockKind.Clothes ? ClothesAtOnce : 1;
            while (j.Stopped == null && j.InFlight.Count < atOnce && j.Next < j.Todo.Count)
            {
                var e = j.Todo[j.Next++];
                if (Owned(j.Unlocker, e)) { j.Done++; continue; }
                if (e.Clothing != null) j.Unlocker.UnlockClothing(Edition.UnlockCaller, e.Clothing);   // never a ClothesShop: that completes a mission
                else j.Unlocker.UnlockVehicle(e.Vehicle);
                j.InFlight[e] = now;
            }

            if (j.InFlight.Count == 0 && (j.Stopped != null || j.Next >= j.Todo.Count))
            {
                j.Phase = Phase.Finishing;
                Plugin.L.LogInfo($"Unlock: {j.Done} of {j.Todo.Count} {j.Noun} unlocked for {j.Player}{(j.Failed > 0 ? $", {j.Failed} didn't: {string.Join(", ", j.FailedNames)}" : "")}; saving");
                ModSaves.SaveNow(Plugin.Instance, ok => Finish(j, ok));
            }
            RefreshFor(j, false);
        }

        // Step 5: the notice.
        private static void Finish(Job j, bool saved)
        {
            if (job != j) return;
            string msg;
            if (j.Stopped != null) msg = $"Stopped after {j.Done} of {j.Todo.Count} {j.Noun}: {j.Stopped}.";
            else if (j.Failed > 0) msg = $"Unlocked {j.Done} of {j.Todo.Count} {j.Noun}; {j.Failed} didn't load (see the log).";
            else if (!saved) msg = $"Unlocked {j.Done} {j.Noun}; the game saves them at its next autosave.";
            else msg = $"Unlocked {j.Done} {j.Noun}.";
            if (!saved) Plugin.L.LogWarning("Unlock: the save after unlocking didn't run; the game's next autosave writes them");
            End(j, msg);
        }

        /// <summary>The per-frame step threw: end the job so the lock isn't held for good.</summary>
        internal static void Abort()
        {
            var j = job;
            if (j == null) return;
            End(j, j.Phase == Phase.Saving ? "Something went wrong, so nothing was unlocked (see the log)."
                : $"Stopped after {j.Done} of {j.Todo.Count} {j.Noun}: something went wrong (see the log).");
        }

        private static void End(Job j, string message)
        {
            if (job == j) job = null;
            if (message != null && j.Player.IsValid) Notice.Show(j.Player, message);
            else if (message != null) Plugin.L.LogInfo("Unlock: " + message);
            RefreshFor(j, true);
        }

        // A world change stops the job. What's unlocked so far is in the character's data, which the game saves as the world changes.
        private static void OnUnloading()
        {
            var j = job;
            if (j == null) return;
            switch (j.Phase)
            {
                case Phase.Saving:
                    End(j, "Stopped: the world changed before anything was unlocked.");
                    break;
                case Phase.Unlocking:
                    Plugin.L.LogInfo($"Unlock: the world changes; stopped after {j.Done} of {j.Todo.Count} {j.Noun} ({j.InFlight.Count} still loading)");
                    End(j, $"Stopped after {j.Done} of {j.Todo.Count} {j.Noun}: the world changed.");
                    break;
                // Finishing: the save request runs on; its callback posts the notice.
            }
        }

        private static void RefreshFor(Job j, bool now)
        {
            if (j?.Player == null) return;
            float t = Time.realtimeSinceStartup;
            if (!now && (j.Processed == j.ShownProgress || t - j.LastRefresh < RefreshEvery)) return;
            j.LastRefresh = t;
            j.ShownProgress = j.Processed;
            try { if (ModMenu.IsOpen(j.Player)) ModMenu.Refresh(j.Player); }
            catch (Exception e) { Plugin.L.LogOnce("unlock refresh", "Unlock: refreshing the menu failed: " + e); }
        }

        // ================================================================== menu

        /// <summary>The "Unlock shop items" row of the Cheats page. No game types in here: the rows that need them are built below.</summary>
        internal static void AddMenuItems(MenuPage menu)
        {
            var p = menu.Player;
            if (p == null || !p.IsLocal) return;
            if (Rules.On(Rule.UnlockShopItems)) { menu.AddSubMenu("Unlock shop items", Icons.Unlock, BuildPage); return; }
            // Allowed in this world, but this game version can't: say so where the player would look for it.
            var s = Rules.Setting(Rule.UnlockShopItems);
            if (Rules.Unavailable(Rule.UnlockShopItems) != null && Rules.File != null && Rules.File.ActiveHere && s != null && s.Value)
                menu.Text("Unlock shop items: not available on this game version.");
        }

        private static void BuildPage(MenuPage page)
        {
            if (!Rules.On(Rule.UnlockShopItems)) { page.Text("Unlocking shop items isn't allowed in this world."); return; }
            var why = Character(page.Player, out _, out var u);
            if (why != null) { page.Text(why); return; }
            KindRow(page, u, UnlockKind.Clothes);
            var vehicles = KindRow(page, u, UnlockKind.Vehicles);
            // Page notes go to the text area at the top, so the rows stay together.
            page.Info("Mission and museum rewards stay to be earned.");
            if (vehicles != null && vehicles.OtherWorld > 0)
                page.Info(vehicles.Space ? $"Island vehicles ({vehicles.OtherWorld}) unlock on the island." : $"Space ships ({vehicles.OtherWorld}) unlock while you're in Space.");
        }

        // One row per kind: "Clothes: 120 of 291 owned  >" opens the confirm page; "Unlocking clothes: 80 of 171" while it runs.
        private static Catalog KindRow(MenuPage page, PlayerControllerUnlocker u, UnlockKind kind)
        {
            var j = job;
            var c = Match(kind);
            string title = Title(kind, c.Space);
            if (j != null && j.Kind == kind && j.Player.Equals(page.Player)) { page.Text(Progress(j)); return c; }
            if (c.Problem != null) { page.Text($"{title}: {c.Problem}"); return c; }
            if (c.Found.Count == 0) { page.Text($"{title}: none sold here"); return c; }
            int owned = CountOwned(u, c);
            if (owned >= c.Found.Count) { page.Text($"{title}: all {c.Found.Count} owned"); return c; }
            var icon = kind == UnlockKind.Clothes ? Icons.Here(Icons.Clothes, Icons.SpaceClothes) : c.Space ? Icons.SpaceShips : Icons.Vehicles;
            page.AddSubMenu($"{title}: {owned} of {c.Found.Count} owned", icon, cp => BuildConfirm(cp, kind));
            return c;
        }

        private static void BuildConfirm(MenuPage page, UnlockKind kind)
        {
            var p = page.Player;
            if (!Rules.On(Rule.UnlockShopItems)) { page.Text("Unlocking shop items isn't allowed in this world."); return; }
            var j = job;
            if (j != null)
            {
                if (!j.Player.Equals(p)) page.Text($"{j.Player.Name} is unlocking right now.");
                else page.Text(Progress(j));
                return;
            }
            var why = Character(p, out _, out var u);
            if (why != null) { page.Text(why); return; }
            var c = Match(kind);
            if (c.Problem != null) { page.Text($"{Title(kind, c.Space)}: {c.Problem}"); return; }
            int owned = CountOwned(u, c);
            if (c.Found.Count == 0 || owned >= c.Found.Count) { page.Text($"{Title(kind, c.Space)}: all {c.Found.Count} owned"); return; }
            page.Info((kind == UnlockKind.Clothes ? "Unlocks every clothes piece the shops sell, for this character."
                : c.Space ? "Unlocks every ship the Space shop sells, for this character."
                : "Unlocks every vehicle the island's shops sell, for this character.")
                + " It can't be undone. Your world is backed up first.");
            if (Net.IsOnlineClient) page.Info($"Your own world{SlotText()} will be marked as cheated: no achievements there.");
            page.AddButton("Unlock", Icons.Unlock, () => Notice.Show(p, Start(p, kind, out _)));
        }

        // ================================================================== console

        private static void Command(ConsoleCall call)
        {
            var p = call.Player;
            if (p == null) { call.Error("No player."); return; }
            if (!Rules.On(Rule.UnlockShopItems))
            {
                call.Error(Rules.Loaded ? "Unlocking shop items isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?).");
                return;
            }
            if (call.Args.Count == 0) { Counts(call, p); return; }
            UnlockKind kind;
            string a = call.Args[0].ToLowerInvariant();
            if (a == "clothes") kind = UnlockKind.Clothes;
            else if (a == "vehicles" || a == "ships") kind = UnlockKind.Vehicles;
            else { call.Error("unlock, or unlock clothes|vehicles confirm."); return; }
            if (call.Args.Count < 2 || !string.Equals(call.Args[1], "confirm", StringComparison.OrdinalIgnoreCase))
            {
                call.Reply($"This unlocks every {(kind == UnlockKind.Clothes ? "clothes piece" : Where.InSpace() ? "Space ship" : "vehicle")} the shops sell, for your character, and can't be undone. Your world is backed up first. To go ahead: unlock {a} confirm");
                return;
            }
            string msg = Start(p, kind, out bool started);
            if (started) call.Reply(msg); else call.Error(msg);
        }

        private static void Counts(ConsoleCall call, ModPlayer p)
        {
            var why = Character(p, out _, out var u);
            if (why != null) { call.Error(why); return; }
            foreach (var kind in new[] { UnlockKind.Clothes, UnlockKind.Vehicles })
            {
                var c = Match(kind);
                string title = Title(kind, c.Space);
                if (c.Problem != null) { call.Reply($"{title}: {c.Problem}."); continue; }
                int owned = CountOwned(u, c);
                LogCounts(p, c, owned, c.Found.Count - owned);
                call.Reply($"{title}: {owned} of {c.Found.Count} owned.");
                if (kind == UnlockKind.Vehicles && c.OtherWorld > 0)
                    call.Reply(c.Space ? $"Island vehicles ({c.OtherWorld}) unlock on the island." : $"Space ships ({c.OtherWorld}) unlock while you're in Space.");
            }
            if (job != null) call.Reply(Progress(job) + (job.Player.Equals(p) ? "" : $" ({job.Player.Name})"));
        }
    }

    internal sealed partial class UnlockTicker : MonoBehaviour
    {
        private bool failed;

        private void Update()
        {
            try { ShopUnlocks.Tick(); }
            catch (Exception e)
            {
                if (!failed) { failed = true; Plugin.L.LogError("Unlock: the per-frame update failed (logged once): " + e); }
                try { ShopUnlocks.Abort(); } catch { }
            }
        }
    }
}
