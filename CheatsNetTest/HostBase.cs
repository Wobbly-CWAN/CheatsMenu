// The host's helpers: who the client is, rule changes, waiting with a check, the baseline between cases, the late-join set-up.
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
        private static ModPlayer HostMe => G.Local(0);

        /// <summary>The client's local player <paramref name="i"/> as the host knows it (after the kit's RefreshClientPlayers), or the remote player.</summary>
        private static ModPlayer Cli(int i = 0)
        {
            var l = ClientPlayers;
            if (l != null && l.Count > i && l[i] != null && l[i].IsValid) return l[i];
            return i == 0 ? G.Remote : null;
        }

        private static PlayerController CliPc(int i = 0) => G.Pc(Cli(i));

        private static void SetRule(string rule, bool on) { var s = Cm.Setting(rule); if (s != null) s.Value = on; }
        private static void SetActive(bool on) => Cm.File.Activation.Value = on;

        /// <summary>Waits for a host-side condition and logs one check with the seconds it took.</summary>
        private static IEnumerator Expect(string name, Func<bool> cond, float timeout, Func<string> detail = null)
        {
            var o = new Outcome();
            yield return Until(cond, timeout, o);
            string d = "";
            try { d = detail?.Invoke(); } catch (Exception e) { d = "detail failed: " + e.Message; }
            Check(name, o.Ok, $"{o.Seconds:F1} s{(string.IsNullOrEmpty(d) ? "" : "; " + d)}");
        }

        // ---- the places the tests teleport to (the self-test's own, known to have open ground) ----

        private static readonly Vector3[] NearSpots = { new Vector3(100f, 0f, 100f), new Vector3(160f, 0f, 100f), new Vector3(100f, 0f, 200f) };

        /// <summary>The known spot farthest from where the player stands now.</summary>
        private static Vector3 Near(Vector3 from) => NearSpots.OrderByDescending(s => G.Flat(from, s)).First();

        // ---- the baseline: cheats on, every allowed action on, one for-everyone rule (infinite money), the client has the values ----

        private static readonly string[] AllowedNow = { "Teleport", "Travel", "AddMoney", "Spawning", "ClearSpawned", "Noclip", "SpeedBoost", "JumpBoost", "TimeOfDay", "Weather" };

        /// <summary>
        /// Puts the rules in the usual state for the cases (extra: rule name to value, on top) and, with <paramref name="sync"/>,
        /// has the client confirm its table matches the host's.
        /// </summary>
        private IEnumerator Baseline(string id, bool sync = true, IDictionary<string, bool> extra = null)
        {
            if (!Cm.Present || Cm.File == null || !Cm.File.IsLoaded) { Check($"{id} host: this world's rules are loaded", false); yield break; }
            SetActive(true);
            foreach (var r in Cm.RuleNames) SetRule(r, AllowedNow.Contains(r) || r == "InfiniteMoney");
            if (extra != null) foreach (var kv in extra) SetRule(kv.Key, kv.Value);
            yield return Wait(0.8f);
            if (sync) yield return Step("sync", id + "|" + Cm.Bits(), 30f);
        }

        // ---- late-join state: set before the client joins (HostBeforeJoin), checked by CM-01 and CM-14 ----

        private static readonly string[] LateOn = { "Teleport", "TimeOfDay", "Weather", "Spawning", "Noclip", "SpeedBoost", "ClearSpawned", "AddMoney", "InfiniteMoney", "NoTimeLimits" };
        private static float _lateSpeed = 1f;
        private static int _lateWeather = -1;
        private static string _lateIds = "";

        private IEnumerator LateJoinSetup()
        {
            var o = new Outcome();
            yield return Until(() => Cm.Loaded, 60f, o);
            Check("CM-01 host: this world's Cheats Menu rules are loaded before the client joins", o.Ok, $"{o.Seconds:F1} s");
            if (!o.Ok) yield break;
            // The plan's mixed set, plus No job time limits: that rule is one of those that make the client's world-mark notice show (CM-14).
            SetActive(true);
            foreach (var r in Cm.RuleNames) SetRule(r, LateOn.Contains(r));
            yield return Wait(1.5f);
            string want = string.Concat(Cm.RuleNames.Select(r => LateOn.Contains(r) ? '1' : '0'));
            Check("CM-01 host: the mixed set is in force here (Teleport, TimeOfDay, Weather, Spawning, Noclip, SpeedBoost, ClearSpawned, AddMoney, InfiniteMoney, NoTimeLimits on; the rest off)",
                Cm.Bits() == want, $"on now {Cm.Bits()}, wanted {want}");

            // CM-14: the host's own speed 2.5, a weather other than the current one, one spawned prop.
            var me = HostMe; var mv = G.Move(me);
            if (mv) { mv.SetSpeedMultiplier(2.5f); _lateSpeed = 2.5f; }
            Check("CM-14 host: the host's own speed is 2.5 before the client joins", mv && Mathf.Abs(mv.GetSpeedMultiplier() - 2.5f) < 0.01f);
            int n = G.WeatherCount;
            if (n >= 2 && UnitySingleton<WeatherSystem>.InstanceExists)
            {
                int idx = (Math.Max(0, G.WeatherIndex()) + 1) % n;
                UnitySingleton<WeatherSystem>.Instance.ServerSetWeatherByIndex(idx, true);
                yield return Expect("CM-14 host: the weather is set before the client joins", () => G.WeatherIndex() == idx, 10f, () => $"index {G.WeatherIndex()} of {n}");
                _lateWeather = idx;
            }
            else Skip("CM-14 host: a weather other than the current one", $"{n} weather(s) here");
            var prop = Cm.SpawnEntries().FirstOrDefault(e => e.Prop != null && e.Group.IndexOf("Vehicle", StringComparison.OrdinalIgnoreCase) < 0);
            var before = G.SpawnedIds();
            if (prop.Prop != null && me != null)
            {
                string err = Cm.Spawn(me, prop.Prop);
                yield return Expect("CM-14 host: a prop is spawned before the client joins", () => G.SpawnedIds().Count > before.Count, 20f, () => $"{prop.Name}; {err}");
                _lateIds = string.Join(",", G.SpawnedIds().Except(before).Select(x => x.ToString()).ToArray());
            }
            else Skip("CM-14 host: a prop spawned before the client joins", "the mod's catalog has no props here");
        }

        private static string[] Ids(string s) => (s ?? "").Split(',').Where(x => x.Length > 0).ToArray();

        // ---- the run preamble ----

        private static readonly string[] FourMods = { "cwan.cheatsmenu", "cwan.multiplehouses", "cwan.playableareaexpansion", "cwan.easybuttons" };
        private static string[] Installed() => FourMods.Where(g => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(g)).ToArray();

        private IEnumerator Pre1()
        {
            Forget("pre1-mods");
            yield return Step("pre1", string.Join(",", Installed()), 30f);
            yield return Hear("pre1-mods", 8f);
            var theirs = Ids(Heard("pre1-mods"));
            Check("PRE-1 host: the client says which of the four mods it has", Heard("pre1-mods") != null, string.Join(",", theirs));
            int i = 0;
            foreach (var p in ClientPlayers.ToList())
            {
                var mp = Net.PlayerFor(G.Pc(p));
                Check($"PRE-1 host: PlayerFor(client player {i}) has a peer", mp != null && mp.Peer != null, $"{mp}");
                var bad = FourMods.Where(g => mp != null && mp.HasMod(g) != theirs.Contains(g)).ToList();
                Check($"PRE-1 host: HasMod for client player {i} matches the client's mods exactly", mp != null && bad.Count == 0, $"client has [{string.Join(",", theirs)}]; differs: [{string.Join(",", bad)}]");
                i++;
            }
        }

        private IEnumerator Pre2()
        {
            bool clientHas = ClientCheatsVersion() != null;
            if (!clientHas) { Skip("PRE-2 world values", "the client has no Cheats Menu, so it binds none"); yield break; }
            if (!Cm.Present) { yield return Step("pre2", "defaults", 30f); yield break; }
            yield return Step("pre2", "values|" + (Cm.File.Activation.Value ? "1" : "0") + "|" + Cm.SettingBits(), 30f);
        }

        private IEnumerator Pre3()
        {
            string ids = string.Join(",", Net.Players.Select(p => p.NetworkId.ToString()).OrderBy(x => x).ToArray());
            Check("PRE-3 host: this machine is on the island, free roam", ModWorld.Kind == WorldKind.Island && ModWorld.IsFreeRoam, $"{ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}");
            Check("PRE-3 host: the host and every client player are listed", Net.Players.Count == 1 + ClientPlayers.Count, $"{Net.Players.Count} players, {ClientPlayers.Count} client players");
            yield return Step("pre3", ids + "|" + (Cm.Present && Cm.File != null && Cm.File.ActiveHere ? "1" : "0"), 30f);
        }
    }
}
