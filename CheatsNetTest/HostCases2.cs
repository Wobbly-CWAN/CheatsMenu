// Host side of CM-10 to CM-13, CM-15, CM-18, CM-22, CM-23 (and the host-run rule checks CM-30 and CM-35 share).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace CheatsNetTest
{
    public partial class NetTest
    {
        // ---- CM-10 spawn and clear from the client ----

        private IEnumerator Cm10()
        {
            var cli = Cli();
            var before = G.SpawnedIds();
            int n0 = before.Count;
            yield return Step("cm10-spawn", "", 60f);
            yield return Expect("CM-10 host: the manager's spawned list grows by 2 (a prop and a vehicle)", () => G.SpawnedIds().Count >= n0 + 2, 30f, () => $"{n0} -> {G.SpawnedIds().Count}");
            var fresh = G.SpawnedIds().Except(before).ToList();
            yield return Step("cm10-see", string.Join(",", fresh.Select(x => x.ToString()).ToArray()), 60f);
            int n1 = G.SpawnedIds().Count;
            string text = n1 == 1 ? "Cleared 1 spawned thing." : $"Cleared {n1} spawned things.";
            yield return Step("cm10-clear", text + "|" + string.Join(",", fresh.Select(x => x.ToString()).ToArray()), 60f);
            yield return Expect("CM-10 host: after Clear the spawned list is empty", () => G.SpawnedIds().Count == 0, 15f, () => $"{G.SpawnedIds().Count} left");

            // With Spawning off the gate says nothing: no spawn, no notice. Recorded here.
            SetRule("Spawning", false);
            yield return Wait(0.8f);
            int c0 = G.SpawnedIds().Count, sent0 = Cm.Sent.Count;
            yield return Step("cm10-off", "", 60f);
            yield return Wait(3f);
            Check("CM-10 host: with Spawning off nothing is spawned", G.SpawnedIds().Count == c0, $"{c0} -> {G.SpawnedIds().Count}");
            var told = Cm.Sent.Skip(sent0).Where(x => x.Id == cli.NetworkId).Select(x => x.Text).ToList();
            Check("CM-10 host: with Spawning off no notice goes to the client (the gate is silent)", told.Count == 0, string.Join(" | ", told));
            SetRule("Spawning", true);
        }

        // ---- CM-11 infinite money for a remote modded player ----

        private IEnumerator Cm11()
        {
            var cli = Cli(); var pc = CliPc();
            var emp = pc ? pc.GetPlayerControllerEmployment() : null;
            yield return Step("cm11-prep", "", 60f);
            string mark0 = Achievements.Available ? Achievements.OffReason ?? "" : "n/a";
            int log0 = _log.Count;
            int copy0 = G.Money(pc);
            if (emp) emp.UpdateMoney(-500);   // the host charges the client's employment: the game then tells the owner (RPC_CLIENT_UPDATE_MONEY)
            yield return Wait(0.5f);
            Info($"CM-11 host's own copy of the client's balance: {copy0} -> {G.Money(pc)} (it pays here; the owner's prefix skips it there)");
            yield return Step("cm11-pay", "", 90f);
            string mark1 = Achievements.Available ? Achievements.OffReason ?? "" : "n/a";
            Check("CM-11 host: the host's own world mark is unchanged", mark0 == mark1 && !Since(log0).Any(l => l.Contains("Client mark")), $"'{mark0}' -> '{mark1}'");
        }

        // ---- CM-12 add money on the client ----

        private IEnumerator Cm12()
        {
            var pc = CliPc();
            int copy0 = G.Money(pc);
            yield return Step("cm12", ToolkitVersion, 60f);
            yield return Wait(1f);
            Info($"CM-12 host's copy of the client's balance: {copy0} -> {G.Money(pc)} (unchanged is expected: the money is added on the client)");
            if (BeforeConsoleCheats(ToolkitVersion)) yield break;   // the client has checked that it is refused
            SetRule("AddMoney", false);
            yield return Wait(0.8f);
            yield return Step("cm12-off", Cm.Bits(), 60f);
            SetRule("AddMoney", true);
        }

        // ---- CM-13 split-screen on the client ----

        private IEnumerator Cm13()
        {
            yield return Step("cm13-join", "", 240f);
            var o = new Outcome();
            yield return RefreshClientPlayers(o);
            Check("CM-13 host: the client has two players and the host knows both", o.Ok && ClientPlayers.Count >= 2, $"{ClientPlayers.Count} client players: {string.Join(", ", ClientPlayers.Select(p => p?.ToString() ?? "null").ToArray())}");
            if (ClientPlayers.Count < 2) yield break;
            var p1 = Cli(0); var p2 = Cli(1);
            Check("CM-13 host: both client players belong to the same connection (Owns passes for player 2)", p1.ConnectionId == p2.ConnectionId, $"{p1.ConnectionId} / {p2.ConnectionId}");
            var a0 = G.Pos(p1); var b0 = G.Pos(p2);
            var target = Near(b0);
            int sent0 = Cm.Sent.Count;
            yield return StepFor(1, "cm13-tp", G.V(target), 90f);
            Check("CM-13 host: only player 2's character moved", G.Flat(G.Pos(p2), target) <= 7.5f && G.Flat(G.Pos(p1), a0) < 3f,
                $"player 2 {G.Show(b0)} -> {G.Show(G.Pos(p2))} (target {G.Show(target)}), player 1 {G.Show(a0)} -> {G.Show(G.Pos(p1))}");
            Check("CM-13 host: \"Teleported.\" was sent to player 2 and not to player 1",
                Cm.Sent.Skip(sent0).Count(n => n.Id == p2.NetworkId && n.Text == "Teleported.") == 1 && Cm.Sent.Skip(sent0).All(n => n.Id != p1.NetworkId));
            yield return StepFor(1, "cm13-speed", "", 60f);
            yield return Expect("CM-13 host: player 2 has speed 2.0 and player 1 is still at 1.0",
                () => G.Move(p2) && G.Move(p1) && Mathf.Abs(G.Move(p2).GetSpeedMultiplier() - 2f) < 0.01f && Mathf.Abs(G.Move(p1).GetSpeedMultiplier() - 1f) < 0.01f, 8f,
                () => $"player 1 {(G.Move(p1) ? G.Move(p1).GetSpeedMultiplier() : -1)}, player 2 {(G.Move(p2) ? G.Move(p2).GetSpeedMultiplier() : -1)}");
            yield return StepFor(1, "cm13-money", "", 60f);
            yield return Step("cm13-check", "", 60f);
            yield return Step("cm13-drop", "", 120f);
            yield return RefreshClientPlayers();
        }

        // ---- CM-15 a boost from before the death, on a host-side respawn ----

        private IEnumerator Cm15()
        {
            var cli = Cli(); var pc = CliPc();
            yield return Step("cm15-set", "", 60f);
            yield return Expect("CM-15 host: the client's speed is 2.0 before the death", () => G.Move(cli) && Mathf.Abs(G.Move(cli).GetSpeedMultiplier() - 2f) < 0.01f, 8f);
            var old = G.Ch(cli);
            if (!old) { Check("CM-15 host: the client has a character to kill", false); yield break; }
            old.Kill(1f);
            var gone = new Outcome();
            yield return Until(() => { var c = G.Ch(cli); return !c || c != old; }, 20f, gone);
            var back = new Outcome();
            yield return Until(() => { var c = G.Ch(cli); return c && c != old && !c.IsDead(); }, 25f, back);
            if (!back.Ok && pc)
            {
                Info("CM-15 no respawn by itself after 25 s; asking for it");
                pc.ClientRequestRespawn(FreemodeGamemode.RESPAWN_OPTION_DEFAULT_SPAWN_POINT);
                yield return Until(() => { var c = G.Ch(cli); return c && c != old && !c.IsDead(); }, 25f, back);
            }
            Check("CM-15 host: the client gets a new, living character", back.Ok, $"{back.Seconds:F1} s");
            yield return Expect("CM-15 host: the new character has speed 2.0 again (the stored boost was put back)", () => G.Move(cli) && Mathf.Abs(G.Move(cli).GetSpeedMultiplier() - 2f) < 0.01f, 10f,
                () => G.Move(cli) ? $"speed {G.Move(cli).GetSpeedMultiplier()}" : "no character");
            yield return Step("cm15-shown", "", 60f);
            yield return Step("cm24", "reset", 60f);   // back to 1.0 for the next cases
        }

        // ---- CM-22 map icons come from the client's own save ----

        private IEnumerator Cm22()
        {
            SetRule("PresentsOnMap", true);
            yield return Wait(0.8f);
            yield return Step("sync", "CM-22|" + Cm.Bits(), 30f);
            yield return Step("cm22", "", 90f);
            SetRule("PresentsOnMap", false);
            yield return Wait(0.5f);
        }

        // ---- CM-23 / CM-30 / CM-35: the host-run rules on a remote player ----

        /// <summary>
        /// No knockout and no drowning, with the rules on and then off, on the client's character as the host sees it. The client
        /// needn't run this test or have the mod: everything is the host's.
        /// </summary>
        private IEnumerator HostRules(string id, bool syncClient)
        {
            var cli = Cli();
            if (cli == null || !G.Ch(cli)) { Check($"{id} host: the client has a character", false); yield break; }
            SetRule("NoKnockout", true); SetRule("NoWaterDeath", true);
            yield return Wait(0.8f);
            if (syncClient) yield return Step("sync", id + "|" + Cm.Bits(), 30f);

            var rc = G.Ch(cli).GetRagdollController();
            rc.Knockout();
            yield return Wait(1.5f);
            rc = G.Ch(cli) ? G.Ch(cli).GetRagdollController() : null;
            Check($"{id} host: with NoKnockout on the client's character is not knocked out", rc && !rc.IsKnockedout(), rc ? $"knocked out {rc.IsKnockedout()}" : "no character");
            yield return RecoverRemote(cli);

            Vector3 sea = new Vector3(-600f, _home.y + 30f, -600f);
            var found = new G.Spot(); bool haveSpot = false;
            var m1 = new Outcome();
            yield return MoveRemotePlayer(cli, sea, Quaternion.identity, m1, 8f, 25f);
            for (int i = 0; i < 6 && !haveSpot; i++)
            {
                yield return Wait(1f);
                foreach (var d in new[] { Vector2.zero, new Vector2(20, 0), new Vector2(-20, 0), new Vector2(0, 20), new Vector2(0, -20), new Vector2(40, 40) })
                    if (G.TrySpot(-600f + d.x, -600f + d.y, sea.y, out found)) { haveSpot = true; break; }
                var c = G.Ch(cli);
                if (!haveSpot && c && !c.IsDead()) c.SetPlayerPositionAndRotation(sea, Quaternion.identity);
            }
            if (!haveSpot)
            {
                Skip($"{id} host: drowning with NoWaterDeath on and off", "no deep water found near (-600, -600) from the host's raycasts (the sea chunks may not be loaded on the host)");
            }
            else
            {
                Info($"{id} deep water at ({found.x:F0}, {found.z:F0}), surface {found.surfaceY:F1}, depth {found.Depth:F1} m");
                yield return Drown($"{id} host: with NoWaterDeath on the client's character is alive after 8 s with its head under water", cli, found, 8f, true);
                SetRule("NoWaterDeath", false); SetRule("NoKnockout", false);
                yield return Wait(0.8f);
                if (syncClient) yield return Step("sync", id + "|" + Cm.Bits(), 30f);
                yield return Drown($"{id} host: with NoWaterDeath off the client's character drowns", cli, found, 20f, false);
            }
            var back = new Outcome();
            yield return MoveRemotePlayer(cli, _home, Quaternion.identity, back, 8f, 30f);

            SetRule("NoKnockout", false); SetRule("NoWaterDeath", false);
            yield return Wait(0.8f);
            if (syncClient) yield return Step("sync", id + "|" + Cm.Bits(), 30f);
            rc = G.Ch(cli) ? G.Ch(cli).GetRagdollController() : null;
            if (rc) rc.Knockout();
            yield return Wait(1.5f);
            rc = G.Ch(cli) ? G.Ch(cli).GetRagdollController() : null;
            Check($"{id} host: with NoKnockout off Knockout() knocks the client's character out (vanilla)", rc && rc.IsKnockedout(), rc ? $"knocked out {rc.IsKnockedout()}" : "no character");
            yield return RecoverRemote(cli);
        }

        private static IEnumerator RecoverRemote(ModPlayer cli)
        {
            var rc = G.Ch(cli) ? G.Ch(cli).GetRagdollController() : null;
            if (rc && rc.IsKnockedout())
            {
                yield return Wait(2.2f);
                rc.Wakeup(true);
                yield return Until(() => { var r = G.Ch(cli)?.GetRagdollController(); return r && !r.IsKnockedout(); }, 6f);
            }
            yield return Wait(1f);
        }

        /// <summary>Puts the character's head 3 m under, holds it there for <paramref name="seconds"/>, and judges alive (expected) or dead.</summary>
        private IEnumerator Drown(string name, ModPlayer cli, G.Spot spot, float seconds, bool expectAlive)
        {
            var ch = G.Ch(cli);
            if (!ch || ch.IsDead()) { Check(name, false, "the character isn't alive before going under"); yield break; }
            G.PlaceUnderwater(ch, spot, 3f);
            float t0 = Time.realtimeSinceStartup, minD = 999f, maxD = -999f; bool died = false;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                ch = G.Ch(cli); var mv = G.Move(cli);
                if (!ch || !mv) { died = true; break; }
                float hd = G.HeadDepth(mv, spot.water);
                if (!float.IsNaN(hd)) { minD = Mathf.Min(minD, hd); maxD = Mathf.Max(maxD, hd); }
                if (ch.IsDead()) { died = true; break; }
                if (expectAlive && Time.frameCount % 12 == 0 && !float.IsNaN(hd) && Mathf.Abs(hd - 3f) > 0.3f) G.PlaceUnderwater(ch, spot, 3f);
                yield return null;
            }
            ch = G.Ch(cli);
            bool alive = ch && !ch.IsDead() && !died;
            string d = $"{(alive ? "alive" : "dead")}, head depth min {minD:F2} max {maxD:F2}";
            if (expectAlive && alive && maxD < 1f) Skip(name, "the head was never under water, so this proves nothing: " + d);
            else Check(name, alive == expectAlive, d);
            if (!alive)
            {
                var pc = G.Pc(cli);
                var back = new Outcome();
                yield return Until(() => { var c = G.Ch(cli); return c && !c.IsDead(); }, 30f, back);
                if (!back.Ok && pc) { pc.ClientRequestRespawn(FreemodeGamemode.RESPAWN_OPTION_DEFAULT_SPAWN_POINT); yield return Until(() => { var c = G.Ch(cli); return c && !c.IsDead(); }, 30f); }
            }
        }

        // ---- CM-18 far teleport, as the client sees it ----

        private IEnumerator Cm18()
        {
            var cli = Cli();
            yield return Step("cm18", "", 210f);
            Info($"CM-18 host sees the client at {G.Show(G.Pos(cli))}");
        }
    }
}
