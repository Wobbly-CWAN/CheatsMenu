using System;
using System.Collections.Generic;
using System.IO;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Per-player Sandbox state.
    /// Host: the speed and jump each player chose through the cheat, keyed by machine and local player id (a scene change
    /// can bring a new controller), put back on every new character (respawn, scene change). Noclip isn't put back.
    /// Every machine: each player's live speed, jump and noclip for the menu labels. The host polls them and sends them to
    /// modded clients: speed and jump have no vanilla replication. A value a local player just asked for is shown until
    /// the host's answer arrives.
    /// </summary>
    internal static class SandboxState
    {
        private const byte StateMsg = 30;
        private const float PollEvery = 0.2f, AskedFor = 2f;

        private sealed class Chosen
        {
            internal float Speed = 1f, Jump = 1f;
            internal PlayerCharacterMovement SpeedOn, JumpOn;   // the character each was last applied to
        }

        private struct View
        {
            internal float Speed, Jump;
            internal bool Noclip;
            internal bool Same(View o) => Speed == o.Speed && Jump == o.Jump && Noclip == o.Noclip;
        }

        private sealed class Asked
        {
            internal ModPlayer Player;
            internal float Speed, Jump, SpeedUntil, JumpUntil, NoclipUntil;
            internal bool Noclip;
            internal bool Any => SpeedUntil > 0f || JumpUntil > 0f || NoclipUntil > 0f;
        }

        private static readonly Dictionary<long, Chosen> chosen = new Dictionary<long, Chosen>();
        private static readonly Dictionary<uint, View> view = new Dictionary<uint, View>();
        private static readonly Dictionary<uint, Asked> asked = new Dictionary<uint, Asked>();
        private static readonly List<uint> gone = new List<uint>();
        private static readonly List<long> unused = new List<long>();
        private static bool pollNow;
        private static float nextPoll;

        internal static void Init()
        {
            Channel.On(StateMsg, OnState);
            Channel.PeerJoined += peer =>
            {
                try { if (Net.IsAuthority && peer != null) Channel.To(peer, StateMsg, WriteView); }
                catch (Exception e) { SandboxGate.Once("peer joined", "Sandbox: couldn't send the boost values to a new client: " + e); }
            };
            Net.SessionChanged += Clear;
            Net.PeerLeft += OnPeerLeft;
            Rules.Changed += OnRuleChanged;
            // A new character on any machine: on the host, the next tick puts the stored boosts on it (its controller may
            // not be linked yet, so the tick keeps trying on every poll).
            GameInstance.onAssignedPlayerCharacter += _ => pollNow = true;
        }

        private static void OnPeerLeft(ModPeer peer)
        {
            if (peer == null) return;
            unused.Clear();
            foreach (var k in chosen.Keys)
                if ((uint)(k >> 32) == peer.ConnectionId) unused.Add(k);
            foreach (var k in unused) chosen.Remove(k);
            pollNow = true;
        }

        private static void Clear()
        {
            chosen.Clear();
            view.Clear();
            asked.Clear();
            pollNow = true;
        }

        /// <summary>Host: something changed (a handler ran); poll on the next frame.</summary>
        internal static void Changed() => pollNow = true;

        private static bool Mine(Rule r) => r == Rule.Spawning || r == Rule.Noclip || r == Rule.SpeedBoost || r == Rule.JumpBoost || r == Rule.ClearSpawned;

        // ---- players ----

        internal static PlayerController ControllerOf(ModPlayer p)
        {
            var pc = p?.GameController as PlayerController;
            return pc ? pc : null;
        }

        internal static PlayerCharacterMovement MovementOf(ModPlayer p)
        {
            var pc = ControllerOf(p);
            var ch = pc ? pc.GetPlayerCharacter() : null;
            var m = ch ? ch.GetPlayerCharacterMovement() : null;
            return m ? m : null;
        }

        internal static ModPlayer PlayerOf(PlayerController pc)
        {
            if (!pc) return null;
            foreach (var p in Net.Players) if (ReferenceEquals(p.GameController, pc)) return p;
            return null;
        }

        private static long Key(ModPlayer p) => ((long)p.ConnectionId << 32) | (uint)p.LocalPlayerId;

        private static ModPlayer PlayerByKey(IReadOnlyList<ModPlayer> players, long key)
        {
            foreach (var p in players) if (p.IsValid && Key(p) == key) return p;
            return null;
        }

        // ---- host: chosen boosts ----

        /// <summary>Host: the gate let a speed or jump request through and this character ended at <paramref name="value"/>.</summary>
        internal static void Chose(PlayerCharacter character, bool speed, float value)
        {
            pollNow = true;
            var p = character ? PlayerOf(character.GetPlayerController()) : null;
            if (p == null) return;
            long key = Key(p);
            if (!chosen.TryGetValue(key, out var c)) chosen[key] = c = new Chosen();
            var m = character.GetPlayerCharacterMovement();
            if (speed) { c.Speed = value; c.SpeedOn = m; }
            else { c.Jump = value; c.JumpOn = m; }
            if (c.Speed == 1f && c.Jump == 1f) chosen.Remove(key);
        }

        /// <summary>Host: puts each stored boost on the player's current character if it hasn't had it yet.</summary>
        private static void Reapply(IReadOnlyList<ModPlayer> players)
        {
            if (chosen.Count == 0) return;
            bool speedOn = Rules.On(Rule.SpeedBoost), jumpOn = Rules.On(Rule.JumpBoost);
            if (!speedOn && !jumpOn) return;
            foreach (var kv in chosen)
            {
                var c = kv.Value;
                bool s = speedOn && c.Speed != 1f, j = jumpOn && c.Jump != 1f;
                if (!s && !j) continue;
                var p = PlayerByKey(players, kv.Key);
                var m = MovementOf(p);
                if (!m) continue;
                if (s && !ReferenceEquals(c.SpeedOn, m)) { m.SetSpeedMultiplier(c.Speed); c.SpeedOn = m; Plugin.L.LogInfo($"Speed {c.Speed}x back on for {p}"); }
                if (j && !ReferenceEquals(c.JumpOn, m)) { m.SetJumpMultiplier(c.Jump); c.JumpOn = m; Plugin.L.LogInfo($"Jump {c.Jump}x back on for {p}"); }
            }
        }

        private static void OnRuleChanged(Rule r, bool on)
        {
            if (!Mine(r)) return;
            if (!Net.IsAuthority) return;
            pollNow = true;
            if (on) return;   // stored boosts go back on in the next poll (Reapply)
            // A real change: the host turned the rule or the world's cheats off. Otherwise the rule is off for now
            // (not free roam, or a scene loading): live values are reset, stored boosts are kept for when it's back.
            var setting = Rules.Setting(r);
            bool drop = Rules.Loaded && (!Rules.Activated || setting == null || !setting.Value);
            switch (r)
            {
                case Rule.Noclip: NoclipOffForAll(); break;
                case Rule.SpeedBoost: ResetBoosts(true, drop); break;
                case Rule.JumpBoost: ResetBoosts(false, drop); break;
            }
        }

        private static void NoclipOffForAll()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            var all = gi ? gi.GetPlayerCharacters() : null;
            if (all == null) return;
            int n = 0;
            foreach (var ch in all)
            {
                var m = ch ? ch.GetPlayerCharacterMovement() : null;
                if (!m || !m.IsNoClipEnabled()) continue;
                m.SetNoClipEnabled(false);
                n++;
            }
            if (n > 0) Plugin.L.LogInfo($"Noclip: turned off for {n} player(s)");
        }

        private static void ResetBoosts(bool speed, bool drop)
        {
            unused.Clear();
            var players = Net.Players;
            foreach (var kv in chosen)
            {
                var c = kv.Value;
                if ((speed ? c.Speed : c.Jump) == 1f) continue;
                // The player's character now, and the one the boost was put on, in case the player lookup misses.
                var m = MovementOf(PlayerByKey(players, kv.Key));
                var applied = speed ? c.SpeedOn : c.JumpOn;
                foreach (var target in new[] { m, applied ? applied : null })
                {
                    if (!target) continue;
                    if (speed) target.SetSpeedMultiplier(1f); else target.SetJumpMultiplier(1f);
                }
                if (speed) { c.SpeedOn = null; if (drop) c.Speed = 1f; }
                else { c.JumpOn = null; if (drop) c.Jump = 1f; }
                if (c.Speed == 1f && c.Jump == 1f) unused.Add(kv.Key);
            }
            foreach (var k in unused) chosen.Remove(k);
            unused.Clear();
        }

        // ---- every machine: labels ----

        internal static float ShownSpeed(ModPlayer p) => Shown(p, true);
        internal static float ShownJump(ModPlayer p) => Shown(p, false);

        private static float Shown(ModPlayer p, bool speed)
        {
            if (p == null) return 1f;
            float now = Time.unscaledTime;
            if (asked.TryGetValue(p.NetworkId, out var a))
            {
                if (speed && a.SpeedUntil > now) return a.Speed;
                if (!speed && a.JumpUntil > now) return a.Jump;
            }
            if (Net.IsAuthority)
            {
                var m = MovementOf(p);
                return m ? (speed ? m.GetSpeedMultiplier() : m.GetJumpMultiplier()) : 1f;
            }
            return view.TryGetValue(p.NetworkId, out var v) ? (speed ? v.Speed : v.Jump) : 1f;
        }

        internal static bool ShownNoclip(ModPlayer p)
        {
            if (p == null) return false;
            if (asked.TryGetValue(p.NetworkId, out var a) && a.NoclipUntil > Time.unscaledTime) return a.Noclip;
            if (Net.IsAuthority)
            {
                var m = MovementOf(p);
                return m && m.IsNoClipEnabled();
            }
            return view.TryGetValue(p.NetworkId, out var v) && v.Noclip;
        }

        internal static void AskSpeed(ModPlayer p, float v) { var a = AskedOf(p); a.Speed = v; a.SpeedUntil = Time.unscaledTime + AskedFor; }
        internal static void AskJump(ModPlayer p, float v) { var a = AskedOf(p); a.Jump = v; a.JumpUntil = Time.unscaledTime + AskedFor; }
        internal static void AskNoclip(ModPlayer p, bool on) { var a = AskedOf(p); a.Noclip = on; a.NoclipUntil = Time.unscaledTime + AskedFor; }

        private static Asked AskedOf(ModPlayer p)
        {
            if (!asked.TryGetValue(p.NetworkId, out var a)) asked[p.NetworkId] = a = new Asked();
            a.Player = p;
            return a;
        }

        /// <summary>The host answered for a local player: drop what was asked for the values that changed, show the real ones.</summary>
        private static void Answered(ModPlayer p, View old, View now, bool hadOld)
        {
            if (asked.TryGetValue(p.NetworkId, out var a))
            {
                if (!hadOld || old.Speed != now.Speed) a.SpeedUntil = 0f;
                if (!hadOld || old.Jump != now.Jump) a.JumpUntil = 0f;
                if (!hadOld || old.Noclip != now.Noclip) a.NoclipUntil = 0f;
                if (!a.Any) asked.Remove(p.NetworkId);
            }
            if (ModMenu.IsOpen(p)) ModMenu.Refresh(p);
        }

        // ---- tick ----

        internal static void Tick()
        {
            float now = Time.unscaledTime;
            if (asked.Count > 0) ExpireAsked(now);
            bool mine = Rules.On(Rule.Noclip) || Rules.On(Rule.SpeedBoost) || Rules.On(Rule.JumpBoost);
            if (!pollNow && (!mine || now < nextPoll)) return;
            pollNow = false;
            nextPoll = now + PollEvery;
            if (!Net.IsAuthority) return;
            var players = Net.Players;
            Reapply(players);
            Poll(players);
        }

        private static void ExpireAsked(float now)
        {
            gone.Clear();
            foreach (var kv in asked)
            {
                var a = kv.Value;
                bool expired = false;
                if (a.SpeedUntil > 0f && a.SpeedUntil <= now) { a.SpeedUntil = 0f; expired = true; }
                if (a.JumpUntil > 0f && a.JumpUntil <= now) { a.JumpUntil = 0f; expired = true; }
                if (a.NoclipUntil > 0f && a.NoclipUntil <= now) { a.NoclipUntil = 0f; expired = true; }
                if (!a.Any) gone.Add(kv.Key);
                // No answer in time (refused, or nothing changed): show the real value again.
                if (expired && a.Player != null && ModMenu.IsOpen(a.Player)) ModMenu.Refresh(a.Player);
            }
            foreach (var id in gone) asked.Remove(id);
            gone.Clear();
        }

        /// <summary>Host: reads every player's live values; on a change, refreshes local menus and tells modded clients.</summary>
        private static void Poll(IReadOnlyList<ModPlayer> players)
        {
            bool changed = false;
            gone.Clear();
            foreach (var id in view.Keys) gone.Add(id);
            foreach (var p in players)
            {
                var m = MovementOf(p);
                var v = m ? new View { Speed = m.GetSpeedMultiplier(), Jump = m.GetJumpMultiplier(), Noclip = m.IsNoClipEnabled() }
                          : new View { Speed = 1f, Jump = 1f };
                gone.Remove(p.NetworkId);
                bool had = view.TryGetValue(p.NetworkId, out var old);
                if (had && old.Same(v)) continue;
                view[p.NetworkId] = v;
                changed = true;
                if (p.IsLocal) Answered(p, old, v, had);
            }
            foreach (var id in gone) { view.Remove(id); changed = true; }
            gone.Clear();
            if (changed) Channel.ToClients(StateMsg, WriteView);
        }

        private static void WriteView(BinaryWriter w)
        {
            w.Write(view.Count);
            foreach (var kv in view)
            {
                w.Write(kv.Key);
                w.Write(kv.Value.Speed);
                w.Write(kv.Value.Jump);
                w.Write(kv.Value.Noclip);
            }
        }

        // Client: the host's values for every player.
        private static void OnState(ModPeer from, BinaryReader r)
        {
            if (!Channel.FromHost(from) || Net.IsAuthority) return;
            int n = r.ReadInt32();
            if (n < 0 || n > 256) return;
            var fresh = new Dictionary<uint, View>(n);
            for (int i = 0; i < n; i++)
            {
                uint id = r.ReadUInt32();
                fresh[id] = new View { Speed = r.ReadSingle(), Jump = r.ReadSingle(), Noclip = r.ReadBoolean() };
            }
            var before = new Dictionary<uint, View>(view);
            view.Clear();
            foreach (var kv in fresh) view[kv.Key] = kv.Value;
            foreach (var p in Net.LocalPlayers)
            {
                bool had = before.TryGetValue(p.NetworkId, out var old);
                bool has = view.TryGetValue(p.NetworkId, out var now);
                if (!has || (had && old.Same(now))) continue;
                Answered(p, old, now, had);
            }
        }
    }

    /// <summary>Runs <see cref="SandboxState.Tick"/> every frame, on the plugin's object.</summary>
    internal sealed class SandboxTicker : MonoBehaviour
    {
        private bool failed;

        private void Update()
        {
            try { SandboxState.Tick(); }
            catch (Exception e)
            {
                if (failed) return;
                failed = true;
                Plugin.L.LogError("Sandbox: the per-frame update failed (logged once): " + e);
            }
        }
    }
}
