// Host side of CM-16 to CM-21 (leave and rejoin, the Space trip, shop unlocks) and of the other pairings (B, C, D, F, G).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsNetTest
{
    public partial class NetTest
    {
        // ---- CM-16 leave and rejoin (S-CM1) ----

        private IEnumerator Cm16(string id = "CM-16")
        {
            yield return Baseline(id);
            var cli0 = Cli();
            yield return Step("cm16-pre", "", 60f);
            yield return Expect($"{id} host: the client's speed is 2.0 before it leaves", () => G.Move(cli0) && Mathf.Abs(G.Move(cli0).GetSpeedMultiplier() - 2f) < 0.01f, 8f);
            bool stored = Cm.Chosen(cli0, out float sp, out _);
            Info($"{id} before leaving: connection {cli0.ConnectionId}, local player {cli0.LocalPlayerId}, stored speed {(stored ? sp.ToString() : "none")}");
            uint conn1 = cli0.ConnectionId;
            int log0 = _log.Count;
            bool stale = false; int playersAway = -1;
            var o = new Outcome();
            yield return ClientRejoin(o, 10f, () => AwayCheck(id, cli0, log0, v => { stale = v.stale; playersAway = v.players; }));
            Check($"{id} host: the client left and came back (its test said hello again)", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            var cli = Cli();
            Info($"{id} after rejoining: connection {cli.ConnectionId} (was {conn1}), local player {cli.LocalPlayerId}; the stored boost {(stale ? "was still there while the client was away" : "was gone")}");
            yield return Expect($"{id} host: the rejoined client has a character", () => G.Move(Cli()) != null, 90f);
            yield return Wait(6f);   // the host's poll puts stored boosts on a new character within 0.2 s of it being linked
            cli = Cli();
            var mv = G.Move(cli);
            Check($"{id} host: the rejoined client's character has speed 1.0, not the boost of the player who left (S-CM1)",
                mv && Mathf.Abs(mv.GetSpeedMultiplier() - 1f) < 0.01f,
                $"speed {(mv ? mv.GetSpeedMultiplier() : -1)}; connection id before {conn1}, after {cli.ConnectionId}; the left player's boost {(stale ? "outlived it" : "was dropped")}");
            yield return Step("cm16-post", string.Join("|", Cm.Bits(), G.WeatherIndex().ToString(), G.N(G.Move(HostMe) ? G.Move(HostMe).GetSpeedMultiplier() : 1f), HostMe.NetworkId.ToString()), 120f);
        }

        private IEnumerator AwayCheck(string id, ModPlayer gone, int log0, Action<(bool stale, int players)> result)
        {
            yield return Wait(2f);
            bool stale = Cm.Chosen(gone, out float s, out _) && Mathf.Abs(s - 1f) > 0.01f;
            result((stale, Net.Players.Count));
            Check($"{id} host: with the client away only the host's player is left", Net.Players.Count == 1 && Net.Peers.Count == 0, $"{Net.Players.Count} players, {Net.Peers.Count} peers");
            var errs = ErrorsSince(log0);
            Check($"{id} host: no errors in the log while the client leaves", errs.Count == 0, string.Join(" | ", errs.Take(3).ToArray()));
        }

        // ---- CM-17 the client leaves in the middle of a teleport ----

        private static readonly Vector3[] FarSpots =
        {
            new Vector3(800f, 500f, 600f), new Vector3(-800f, 500f, 600f), new Vector3(600f, 500f, -800f), new Vector3(-600f, 500f, -800f),
            new Vector3(0f, 500f, 800f), new Vector3(0f, 500f, -800f), new Vector3(900f, 500f, 0f), new Vector3(-900f, 500f, 0f),
        };

        private IEnumerator Cm17(string id = "CM-17")
        {
            yield return Baseline(id);
            int log0 = _log.Count;
            // The client asks for a far teleport (the host loads the target for seconds) and is told to leave at once.
            yield return Step("cm17-request", G.V(FarSpots[0]), 60f);
            var o = new Outcome();
            yield return ClientRejoin(o, 8f, () => AwayCheck17(id, log0));
            Check($"{id} host: the client came back after leaving mid-teleport", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            yield return Expect($"{id} host: the rejoined client has a character", () => G.Move(Cli()) != null, 90f);
            yield return Baseline(id);
            yield return Wait(3f);
            var target = Near(G.Pos(Cli()));
            yield return Step("cm17-after", G.V(target), 90f);
            Check($"{id} host: a new teleport worked after the rejoin (Busy was freed)", G.Flat(G.Pos(Cli()), target) <= 7.5f && Cm.BusyCount == 0, $"{G.Show(G.Pos(Cli()))} vs {G.Show(target)}, {Cm.BusyCount} busy");
        }

        private IEnumerator AwayCheck17(string id, int log0)
        {
            yield return Wait(4f);
            var errs = ErrorsSince(log0);
            int unsent = Since(log0).Count(l => l.Contains("wasn't sent"));
            Check($"{id} host: no exception from the teleport coroutine, at most one \"wasn't sent\" line", errs.Count == 0 && unsent <= 1, $"{errs.Count} errors ({string.Join(" | ", errs.Take(2).ToArray())}), {unsent} 'wasn't sent'");
            Check($"{id} host: with the client away the teleport is over (Busy is empty)", Cm.BusyCount == 0, $"{Cm.BusyCount} busy");
        }

        // ---- the Space trip: CM-19 (and CM-20, CM-46, CM-48 on the same steps) ----

        private bool _spaceChecked, _spaceOk;

        private static bool TrainingMet()
        {
            try { return TrainingMetNow(); }
            catch (Exception) { return false; }   // a build without Space has no WobblySceneTransition
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool TrainingMetNow()
        {
            var o = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            return o != null && o.IsRequirementsMet();
        }

        /// <summary>Once: whether both characters have done the astronaut training (the game's own requirement check).</summary>
        private IEnumerator CheckSpace(string id)
        {
            if (_spaceChecked) yield break;
            _spaceChecked = true;
            Forget("cm19-ok");
            yield return Step("cm19-prep", "", 60f);
            yield return Hear("cm19-ok", 8f);
            bool hostOk = TrainingMet(), clientOk = Heard("cm19-ok") == "1";
            _spaceOk = hostOk && clientOk;
            Info($"{id} the astronaut training: host {hostOk}, client {clientOk}");
        }

        private IEnumerator Cm19(string id, bool full)
        {
            if (!_space.Value) { Skip($"{id} the trip to Space", "off: set [CheatsNetTest] Space = true"); yield break; }
            yield return CheckSpace(id);
            if (!_spaceOk) { Skip($"{id} the trip to Space", "both characters need the astronaut training (see the line above)"); yield break; }
            yield return Baseline(id);
            var hostPc = G.Pc(HostMe);

            // There.
            yield return Step("cm19-request", full ? "space" : "start", 60f);
            var yes = new Outcome();
            yield return ClickPrompt(hostPc, full ? 0 : 1, yes, 20f);
            Check($"{id} host: the game's vote prompt shows here and the host's {(full ? "Yes" : "No")} closes it", yes.Ok, $"{yes.Seconds:F1} s");
            if (!full)
            {
                yield return Step("cm19-vote", "no", 60f);
                yield return Wait(3f);
                Check($"{id} host: after both said No the island is still loaded", ModWorld.Kind == WorldKind.Island, $"{ModWorld.Kind}");
                yield break;
            }
            yield return Step("cm19-vote", "yes", 60f);
            yield return Expect($"{id} host: Space loads on the host", () => ModWorld.Kind == WorldKind.Space && G.Ch(HostMe) != null, 240f, () => $"{ModWorld.Kind}");
            yield return RefreshClientPlayers();
            yield return Step("cm19-arrive", "space|" + Cm.Bits(), 300f);
            yield return Expect($"{id} host: the client's character in Space has speed 2.0 (the stored boost went onto it)", () => G.Move(Cli()) && Mathf.Abs(G.Move(Cli()).GetSpeedMultiplier() - 2f) < 0.01f, 15f,
                () => G.Move(Cli()) ? $"speed {G.Move(Cli()).GetSpeedMultiplier()}" : "no character");
            if (Cm.IsNew || Cm.Present) yield return SpaceShip(id);

            // Back. The mod's cooldown is 30 s from the first request; the client waits it out.
            yield return Step("cm19-request", "back", 90f);
            hostPc = G.Pc(HostMe);
            var yes2 = new Outcome();
            yield return ClickPrompt(hostPc, 0, yes2, 20f);
            Check($"{id} host: the vote prompt for the way back shows here and Yes closes it", yes2.Ok, $"{yes2.Seconds:F1} s");
            yield return Step("cm19-vote", "yes", 60f);
            yield return Expect($"{id} host: the island loads on the host again", () => ModWorld.Kind == WorldKind.Island && G.Ch(HostMe) != null, 240f, () => $"{ModWorld.Kind}");
            yield return RefreshClientPlayers();
            yield return Step("cm19-arrive", "island|" + Cm.Bits(), 300f);
            yield return Expect($"{id} host: the client's character on the island has speed 2.0", () => G.Move(Cli()) && Mathf.Abs(G.Move(Cli()).GetSpeedMultiplier() - 2f) < 0.01f, 15f,
                () => G.Move(Cli()) ? $"speed {G.Move(Cli()).GetSpeedMultiplier()}" : "no character");
            yield return Step("cm15-set", "", 60f);   // leaves the boost at 2.0; reset below
            yield return Step("cm24", "reset", 60f);
        }

        private IEnumerator SpaceShip(string id)
        {
            var before = G.SpawnedIds();
            yield return Step("cm19-spawn", "", 60f);
            yield return Expect($"{id} host: the ship the client spawned in Space is in the manager's list", () => G.SpawnedIds().Count > before.Count, 30f, () => $"{before.Count} -> {G.SpawnedIds().Count}");
            var fresh = G.SpawnedIds().Except(before).Select(x => x.ToString()).ToArray();
            yield return Step("cm10-see", string.Join(",", fresh), 60f);
            int n = G.SpawnedIds().Count;
            yield return Step("cm10-clear", (n == 1 ? "Cleared 1 spawned thing." : $"Cleared {n} spawned things.") + "|" + string.Join(",", fresh), 60f);
        }

        /// <summary>
        /// After a Space case: both machines must be on the island, whatever happened. Asks for the trip back with the host's
        /// local player looked up fresh (an old ModPlayer goes stale when the character respawns), answers the prompts on both, retries.
        /// </summary>
        private IEnumerator BackOnIsland(string id)
        {
            if (!_space.Value) { Skip($"{id} back on the island", "the Space cases are off"); yield break; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Forget("kind");
                yield return Step("kind", "", 30f);
                yield return Hear("kind", 8f);
                if (ModWorld.Kind == WorldKind.Island && Heard("kind") == "Island")
                {
                    Check($"{id} host: both machines are on the island", true, $"attempt {attempt + 1}");
                    yield break;
                }
                Info($"{id} not back yet (host {ModWorld.Kind}, client {Heard("kind")}); asking for the trip back, attempt {attempt + 1}");
                string why = null;
                var o = new Outcome();
                yield return Until(() => { var me = HostMe; if (me == null) return false; why = Cm.TravelRequest(me); return why == null || !why.StartsWith("Wait "); }, 45f, o);
                if (why != null) { Info($"{id} the host's request was refused: {why}"); continue; }
                var yes = new Outcome();
                yield return ClickPrompt(G.Pc(HostMe), 0, yes, 20f);
                yield return Step("cm19-vote", "yes", 60f);
                yield return Until(() => ModWorld.Kind == WorldKind.Island && G.Ch(HostMe) != null, 240f);
                yield return RefreshClientPlayers();
            }
            Forget("kind");
            yield return Step("kind", "", 30f);
            yield return Hear("kind", 8f);
            Check($"{id} host: both machines are back on the island after three tries (the cases after this one need it)", ModWorld.Kind == WorldKind.Island && Heard("kind") == "Island", $"host {ModWorld.Kind}, client {Heard("kind")}");
        }

        // ---- CM-20 travel while a vote is open ----

        private IEnumerator Cm20(string id = "CM-20")
        {
            if (!_space.Value) { Skip($"{id} travel while a vote is open", "off: set [CheatsNetTest] Space = true"); yield break; }
            yield return CheckSpace(id);
            if (!_spaceOk) { Skip($"{id} travel while a vote is open", "both characters need the astronaut training"); yield break; }
            yield return Baseline(id);
            string why = Cm.TravelRequest(HostMe);
            Check($"{id} host: the host starts a trip (the vote prompt opens)", why == null, why ?? "");
            var hostPc = G.Pc(HostMe);
            yield return Expect($"{id} host: the vote prompt shows here", () => { var p = BasicPrompt(hostPc); return p && p.IsShowing(); }, 10f);
            yield return Step("cm20", "", 60f);
            var no = new Outcome();
            yield return ClickPrompt(hostPc, 1, no, 10f);
            Check($"{id} host: the host's No cancels the trip", no.Ok);
            yield return Wait(3f);
            Check($"{id} host: the island is still loaded", ModWorld.Kind == WorldKind.Island, $"{ModWorld.Kind}");
        }

        // ---- CM-21 shop unlock on the client (slow; the last case) ----

        private IEnumerator Cm21(string id = "CM-21")
        {
            yield return Baseline(id, true, new Dictionary<string, bool> { { "UnlockShopItems", true } });
            int log0 = _log.Count;
            string mark0 = Achievements.Available ? Achievements.OffReason ?? "" : "n/a";
            yield return Step("cm21", "clothes", 780f);
            var errs = ErrorsSince(log0);
            Check($"{id} host: no errors in the host's log during the unlock", errs.Count == 0, string.Join(" | ", errs.Take(3).ToArray()));
            string mark1 = Achievements.Available ? Achievements.OffReason ?? "" : "n/a";
            Check($"{id} host: the host's own world mark is unchanged", mark0 == mark1, $"'{mark0}' -> '{mark1}'");
            // The rule is switched off while a vehicle unlock runs: the client stops and says why.
            Forget("cm21-started");
            bool off = false;
            yield return Step("cm21", "vehicles-off", 300f, () => { if (off || Heard("cm21-started") == null) return; off = true; SetRule("UnlockShopItems", false); });
            if (!off) SetRule("UnlockShopItems", false);
        }

        // ---- pairing B: the client has the toolkit and this test, no Cheats Menu ----

        private IEnumerator Cm30()
        {
            const string id = "CM-30";
            var peer = PartnerPeer;
            Check($"{id} host: the client's peer doesn't have Cheats Menu", peer != null && !peer.HasMod(Cm.Guid), peer == null ? "no peer" : string.Join(", ", peer.ModVersions.Keys.ToArray()));
            yield return HostRules(id, false);
            // InfiniteMoney is on: the client has no Cheats Menu, so it pays.
            yield return Step("cm30-pre", "", 60f);
            var pc = CliPc(); var emp = pc ? pc.GetPlayerControllerEmployment() : null;
            if (emp) emp.UpdateMoney(-500);
            yield return Wait(1f);
            yield return Step("cm30-post", "500", 60f);
        }

        private IEnumerator Cm31()
        {
            const string id = "CM-31";
            int log0 = _log.Count;
            yield return Step("cm31", "mark", 30f);
            Cm.NoticeSend(Cli(), "CM-31 notice");
            var mv = G.Move(HostMe);
            if (mv) mv.SetSpeedMultiplier(1.5f);
            SetRule("SpeedBoost", false); yield return Wait(0.6f); SetRule("SpeedBoost", true);
            SetRule("Noclip", false); yield return Wait(0.6f); SetRule("Noclip", true);
            SetRule("InfiniteMoney", false); yield return Wait(0.6f); SetRule("InfiniteMoney", true);
            yield return Wait(4f);
            if (mv) mv.SetSpeedMultiplier(1f);
            var unsent = Since(log0).Where(l => l.Contains("wasn't sent")).ToList();
            Check($"{id} host: no \"wasn't sent\" line (NoChannel is quiet)", unsent.Count == 0, string.Join(" | ", unsent.Take(2).ToArray()));
            yield return Step("cm31", "check", 30f);
        }

        // ---- pairing C: the client is vanilla (no toolkit); its facts come from the runner's grep of its observer log ----

        private IEnumerator Cm35()
        {
            const string id = "CM-35";
            int log0 = _log.Count;
            var cli = Cli();
            Check($"{id} host: a client without the toolkit is in the session", cli != null && PartnerPeer == null, cli == null ? "no client" : $"{cli}");
            yield return HostRules(id, false);
            var pc = CliPc(); var emp = pc ? pc.GetPlayerControllerEmployment() : null;
            int m0 = G.Money(pc);
            if (emp) emp.UpdateMoney(-500);
            yield return Wait(1f);
            int m1 = G.Money(pc);
            Check($"{id} host: the host-side charge of 500 went out (the host's copy of the vanilla client's balance fell by 500)", m0 >= 500 ? m1 == m0 - 500 : m1 == 0, $"{m0} -> {m1}");
            Info($"{id} for the runner: the vanilla client's observer log should show its money going from {m0} to {Math.Max(0, m0 - 500)} ('observe: money')");
            var errs = ErrorsSince(log0);
            Check($"{id} host: no errors in the host's log with a vanilla client in the world", errs.Count == 0, string.Join(" | ", errs.Take(3).ToArray()));
        }

        private IEnumerator Cm36()
        {
            const string id = "CM-36";
            DayNightCycle.Instance.SetTimeOfDay(200f);
            int n = G.WeatherCount; int idx = n >= 2 ? (G.WeatherIndex() + 1) % n : -1;
            if (idx >= 0) UnitySingleton<WeatherSystem>.Instance.ServerSetWeatherByIndex(idx, true);
            var before = G.SpawnedIds();
            var car = Cm.SpawnEntries().FirstOrDefault(e => e.Prop != null && e.Group.IndexOf("Vehicle", StringComparison.OrdinalIgnoreCase) >= 0);
            if (car.Prop != null) Cm.Spawn(HostMe, car.Prop);
            yield return Expect($"{id} host: a vehicle is spawned", () => G.SpawnedIds().Count > before.Count, 20f);
            var fresh = G.SpawnedIds().Except(before).ToList();
            Info($"{id} for the runner: the vanilla client's observer log should show time of day near 200 deg (host: {G.TimeOfDay:F1}), weather index {idx} and vehicle network object {string.Join(",", fresh.Select(x => x.ToString()).ToArray())}");
        }

        // ---- pairing D: the host has the toolkit, not Cheats Menu ----

        private IEnumerator Cm40Host()
        {
            Check("CM-40 host: this host has the toolkit and no Cheats Menu", !Cm.Present);
            yield return Step("cm40", "", 90f);
        }

        // ---- pairing F: the client is Cheats Menu 0.4.0 on toolkit 0.4.4 ----

        private IEnumerator Cm45()
        {
            const string id = "CM-45";
            Check($"{id} host: the client runs Cheats Menu {ClientCheatsVersion()} (the old release)", ParseVersion(ClientCheatsVersion()) < new Version(0, 5, 0), ClientCheatsVersion());
            yield return Cm03();
            yield return Cm05();
            yield return Cm07();
        }

        private IEnumerator Cm46()
        {
            const string id = "CM-46";
            yield return Cm09();
            yield return Cm13();
            yield return Cm19(id, true);
        }

        // ---- pairing G: the host is Cheats Menu 0.4.0 on toolkit 0.4.4 ----

        private IEnumerator Cm47()
        {
            const string id = "CM-47";
            Check($"{id} host: this host runs Cheats Menu {Cm.Version} (the old release)", Cm.Version < new Version(0, 5, 0), $"{Cm.Version}");
            yield return Cm03();
            yield return Cm05();
            yield return Cm07();
            yield return Cm08();
            yield return Cm09();
        }

        private IEnumerator Cm48()
        {
            const string id = "CM-48";
            yield return Cm12();
            yield return Cm19(id, false);
        }

        // ---- CM-49 the toolkit's money command under this mod's rules (both new) ----

        private IEnumerator Cm49()
        {
            yield return Baseline("CM-49", true, new Dictionary<string, bool> { { "InfiniteMoney", true } });
            yield return Step("cm49-infinite", Cm.Bits(), 60f);
            SetRule("AddMoney", false);
            yield return Wait(0.8f);
            yield return Step("cm49-off", Cm.Bits(), 60f);
            SetRule("AddMoney", true);
            SetRule("InfiniteMoney", false);
            yield return Wait(0.8f);
            yield return Step("cm49-on", Cm.Bits(), 60f);
        }

        // ---- CM-50 one side below 0.5.2 (its own money command and no cheats switch) ----

        private IEnumerator Cm50OldClient()
        {
            yield return Baseline("CM-50", true, new Dictionary<string, bool> { { "InfiniteMoney", false } });
            Cmd("cheats off");
            yield return Wait(1f);
            Check("CM-50 host: `cheats off` turns Cheats Menu off here", !Cm.Activated, $"activated {Cm.Activated}");
            yield return Step("cm50-rules", Cm.Bits() + "|0", 60f);
            Cmd("cheats on");
            yield return Wait(1f);
            Check("CM-50 host: `cheats on` turns Cheats Menu on here", Cm.Activated, $"activated {Cm.Activated}");
            yield return Step("cm50-rules", Cm.Bits() + "|1", 60f);
            yield return Step("cm50-old-money", "", 60f);
        }

        private IEnumerator Cm50OldHost()
        {
            yield return Baseline("CM-50", true, new Dictionary<string, bool> { { "InfiniteMoney", false } });
            Cmd("cheats off");
            yield return Wait(1f);
            // The host's Cheats Menu keeps its own switch, so its rules stay on for the client with the toolkit's cheats off.
            yield return Step("cm50-rules", Cm.Bits() + "|1", 60f);
            yield return Step("cm50-take", "off", 60f);
            Cmd("cheats on");
            yield return Wait(1f);
            yield return Step("cm50-take", "on", 60f);
            Cmd("cheats off");
            SetActive(false);
            yield return Wait(1f);
            yield return Step("cm50-rules", Cm.Bits() + "|0", 60f);
        }
    }
}
