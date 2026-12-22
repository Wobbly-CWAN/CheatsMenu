// CheatsNetTest: the Cheats Menu's two-machine network test, on the testing kit's network mode (SelfTestPlugin.Net.cs).
// The plan is scratch/toolkit-work/net-test-plan.md (section 3, case ids CM-xx; PRE-n for the run preamble).
//
// One DLL for every pairing (A to G). It reaches the mod by name (Cm.cs), so it runs beside Cheats Menu 0.5.0, beside 0.4.0 and
// with no Cheats Menu at all. It is compiled against toolkit 0.4.9; the 0.4.9 types are only used in client steps, so an old host
// (pairing G) runs its side only if its kit loads there (not checked):
//   host   HostBeforeJoin sets the late-join state; HostCases picks its list from who is on the other side (HostMode) and drives
//          the client with Step/StepFor; each case asserts what the plan puts on the host and has the client assert its part
//   client ClientStep answers by case name; ClientCases is the client alone (pairing E, a host without the toolkit)
//   Check names start with the case id and say "host" or "client": "CM-03 host: ...".
// A case that fails shows the suspected bug (S-CM1 in CM-16, S-CM2 in CM-24) or the missing behaviour; the mod isn't changed here.
// [CheatsNetTest] Only / Skip: words matched against the section names ("CM-03", "PRE") for a short run.
//
// Needs, for the best result: a host world with the Space training done; a client slot with the Space training done (CM-19);
// CM-21 unlocks every clothes piece in the client's own slot (the runner's saves guard restores it): Skip = CM-21 to leave it out.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace CheatsNetTest
{
    [BepInPlugin(PluginGuid, "Cheats Menu net test", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    // Soft: this one DLL also runs on a machine without Cheats Menu (pairings B and D).
    [BepInDependency("cwan.cheatsmenu", BepInDependency.DependencyFlags.SoftDependency)]
    [ModNetwork(NetworkSide.Local)]
    public partial class NetTest : SelfTestPlugin
    {
        internal const string PluginGuid = "cwan.cheatsmenu.nettest";

        private readonly ConfigEntry<string> _only, _skip;
        private readonly ConfigEntry<bool> _space;
        private LogCapture _log;
        private Harmony _harmony;

        protected override bool AutoPatch => false;
        protected override float SectionLimit => 900f;
        protected override float WorldLimit => 7200f;
        protected override float NetCaseLimit => 6000f;
        protected override string PartnerJoinCheck => "CM-00 host: the client joins and its Cheats Menu test says hello";

        public NetTest()
        {
            _space = BindConfig("CheatsNetTest", "Space", false, "Run the trips to Space (CM-19, CM-20, CM-46, CM-48), each followed by a section that brings both machines back to the island. Off by default: a trip that fails leaves the session in Space.");
            _only = BindConfig("CheatsNetTest", "Only", "", "Run only the sections whose names contain one of these comma-separated words (CM-03, PRE-1, ...). Empty: all.");
            _skip = BindConfig("CheatsNetTest", "Skip", "", "Leave out the sections whose names contain one of these comma-separated words (CM-21 changes the client's own save).");
        }

        protected override string SkipSection(string what)
        {
            if (Words(_skip.Value).Any(w => what.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) return "[CheatsNetTest] Skip";
            var only = Words(_only.Value);
            if (only.Count > 0 && !only.Any(w => what.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) return "not in [CheatsNetTest] Only";
            return null;
        }

        private static List<string> Words(string s) => (s ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        protected override IEnumerator WorldChecks() { yield break; }

        // ================================================================== set-up and clean-up (both machines)

        protected override void BeforeWorld()
        {
            Cm.Init();
            _log = new LogCapture();
            if (Cm.Present)
            {
                try { _harmony = new Harmony("cwan.cheatsmenu.nettest"); Cm.Patch(_harmony); }
                catch (Exception e) { Check("CM-00 setup: the notice recorders attach to Cheats Menu", false, e.ToString()); }
            }
            OpenSay();
            Info($"role {NetRole.Value}; Cheats Menu {(Cm.Present ? Cm.Version.ToString() : "not installed")}; toolkit {ToolkitVersion}; game {GameInfo.Version} ({GameInfo.Flavour})");
        }

        private static string ToolkitVersion => PluginVersion("cwan.moddingtoolkit") ?? "?";

        /// <summary>A toolkit before 0.4.9 has no console cheats: a new client's money is refused against such a host.</summary>
        private static bool BeforeConsoleCheats(string toolkit)
        {
            var v = ParseVersion(toolkit);
            return v != null && v < new Version(0, 4, 9);
        }

        /// <summary>A loaded plugin's instance and version, for the static helpers (the kit's lookups are protected; BepInEx 6 has no Chainloader).</summary>
        internal static object LoadedPlugin(string guid) => PluginInstance(guid);
        internal static Version LoadedVersion(string guid) => Version.TryParse(PluginVersion(guid) ?? "", out var v) ? v : null;

        protected override void Restore()
        {
            try
            {
                if (Cm.Present && Net.IsAuthority && Cm.File != null && Cm.File.IsLoaded)
                {
                    foreach (var r in Cm.RuleNames) { var s = Cm.Setting(r); if (s != null) s.Value = false; }
                    Cm.File.Activation.Value = false;
                }
            }
            catch (Exception e) { Info("restore: " + e.Message); }
            try { _harmony?.UnpatchSelf(); } catch { }
            _log?.Dispose();
        }

        // ================================================================== what the other machine reports (client to host)

        // The kit's steps only say pass or fail. A case that needs a number from the client (its own position, what it shows) has it
        // say the number on its own raw channel. 0.4.4 has this API, so an old client can talk.
        private static ModChannel _say;
        private static readonly Dictionary<string, string> Told = new Dictionary<string, string>();

        private void OpenSay()
        {
            _say = Net.Channel(this, "cwan.cheatsnettest/say");
            _say.Received += (peer, bytes) =>
            {
                string s = Encoding.UTF8.GetString(bytes ?? new byte[0]);
                int i = s.IndexOf('=');
                if (i > 0) lock (Told) Told[s.Substring(0, i)] = s.Substring(i + 1);
            };
        }

        /// <summary>Client: tells the host a value.</summary>
        internal static void Say(string key, string value) { try { _say?.SendToHost(Encoding.UTF8.GetBytes(key + "=" + value)); } catch (Exception e) { Info("say failed: " + e.Message); } }

        /// <summary>Host: forget what the client said under this key.</summary>
        internal static void Forget(string key) { lock (Told) Told.Remove(key); }

        /// <summary>Host: what the client said under this key, or null.</summary>
        internal static string Heard(string key) { lock (Told) return Told.TryGetValue(key, out var v) ? v : null; }

        /// <summary>Host: waits until the client has said something under this key.</summary>
        internal static IEnumerator Hear(string key, float timeout = 8f) => Until(() => Heard(key) != null, timeout);

        // ================================================================== log helpers

        /// <summary>Lines since a mark, without the test's own PASS/FAIL lines.</summary>
        private List<string> Since(int mark) => _log.Since(mark).Where(l => l.IndexOf(Prefix, StringComparison.Ordinal) < 0).ToList();

        private static bool IsError(string line) => line.StartsWith("[Error", StringComparison.Ordinal) || line.StartsWith("[Fatal", StringComparison.Ordinal);

        /// <summary>Error-level lines (not the test's own) since a mark.</summary>
        private List<string> ErrorsSince(int mark) => Since(mark).Where(IsError).ToList();

        private int CountNotice(int mark, string text) => Since(mark).Count(l => l.IndexOf("[notice] " + text, StringComparison.Ordinal) >= 0);

        private bool GotNotice(int mark, string text) => CountNotice(mark, text) > 0;

        /// <summary>Notices the mod showed on this machine for a player id since a record index.</summary>
        private static int ShownCount(int from, uint id, string text) => Cm.Shown.Skip(from).Count(n => n.Id == id && n.Text == text);

        // ================================================================== who is on the other side

        private enum Mode { None, A, B, C, D, F, G, H, I }

        /// <summary>The first Cheats Menu without its own money command (it takes the toolkit's, 0.4.9).</summary>
        private static readonly Version ToolkitMoneyCheats = new Version(0, 5, 2);

        private static Version ParseVersion(string s)
        {
            if (s == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(s, @"\d+(\.\d+){1,3}");
            return m.Success && Version.TryParse(m.Value, out var v) ? v : null;
        }

        private string ClientCheatsVersion()
        {
            var peer = PartnerPeer;
            if (peer == null) return null;
            return peer.ModVersions.TryGetValue(Cm.Guid, out var v) ? v : null;
        }

        private Mode HostMode()
        {
            if (!Cm.Present) return HasPartner ? Mode.D : Mode.None;
            if (!HasPartner) return RemotePlayer != null ? Mode.C : Mode.None;
            string cv = ClientCheatsVersion();
            if (cv == null) return Mode.B;
            var v = ParseVersion(cv);
            bool clientOld = v != null && v < new Version(0, 5, 0);
            if (Cm.IsNew)
            {
                if (clientOld) return Mode.F;
                // H: a client below 0.5.2 (its own money command) on a new host; I: a new client on a host below 0.5.2.
                bool hostBefore = Cm.Version < ToolkitMoneyCheats, clientBefore = v != null && v < ToolkitMoneyCheats;
                return clientBefore && !hostBefore ? Mode.H : hostBefore && !clientBefore ? Mode.I : Mode.A;
            }
            return clientOld ? Mode.None : Mode.G;
        }

        // ================================================================== the host

        protected override IEnumerator HostBeforeJoin()
        {
            if (!Cm.Present) yield break;
            yield return Guard("CM-01 late join: the host's state before the client joins", LateJoinSetup(), 120f);
        }

        protected override IEnumerator HostCases()
        {
            var mode = HostMode();
            Info($"CM-00 pairing: {mode} (host Cheats Menu {(Cm.Present ? Cm.Version.ToString() : "none")}, client {ClientCheatsVersion() ?? "none"}, partner runs this test {HasPartner})");
            if (mode == Mode.None) { Skip("CM-00 the cases", "nothing for this host and client to test"); yield break; }
            if (RemotePlayer == null) { Check("CM-00 host: a client player is in the session", false); yield break; }
            Forget("kind");
            if (HasPartner) { yield return Step("kind", "", 30f); yield return Hear("kind", 8f); }
            bool hostIsland = ModWorld.Kind == WorldKind.Island && ModWorld.IsFreeRoam;
            string theirs = HasPartner ? Heard("kind") : null;
            if (!hostIsland || (HasPartner && theirs != "Island"))
            {
                Check("CM-00 host: both machines start on the island in free roam (the island cases need it)", false, $"host {ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}; client {theirs ?? "unknown"}. Nothing else was run.");
                yield break;
            }
            _home = G.Pos(RemotePlayer);

            if (HasPartner)
            {
                yield return Guard("PRE-1 who has what", Pre1(), 60f);
                yield return Guard("PRE-2 world values", Pre2(), 60f);
                yield return Guard("PRE-3 where", Pre3(), 60f);
            }
            switch (mode)
            {
                case Mode.A: yield return RunA(); break;
                case Mode.B: yield return RunB(); break;
                case Mode.C: yield return RunC(); break;
                case Mode.D: yield return Guard("CM-40 the host has the toolkit, not Cheats Menu", Cm40Host(), 90f); break;
                case Mode.F: yield return RunF(); break;
                case Mode.G: yield return RunG(); break;
                case Mode.H: yield return RunH(); break;
                case Mode.I: yield return RunI(); break;
            }
        }

        private Vector3 _home;

        private IEnumerator RunA()
        {
            yield return Guard("CM-01 late join: rules", Cm01(), 90f);
            yield return Guard("CM-14 late join: other state", Cm14(), 90f);
            yield return Guard("CM-00 baseline", Baseline("CM-00"), 60f);
            yield return Guard("CM-02 live rule changes", Cm02(), 90f);
            yield return Guard("CM-03 client teleport by coordinates", Cm03(), 120f);
            yield return Guard("CM-04 client teleport to its map marker", Cm04(), 120f);
            yield return Guard("CM-26 teleport right after moving the marker", Cm26(), 120f);
            yield return Guard("CM-05 refusals reach only the asker", Cm05(), 240f);
            yield return Guard("CM-06 a forged player id is ignored", Cm06(), 90f);
            yield return Guard("CM-07 time of day from the client", Cm07(), 120f);
            yield return Guard("CM-08 weather from the client", Cm08(), 90f);
            yield return Guard("CM-09 noclip, speed and jump from the client", Cm09(), 180f);
            yield return Guard("CM-24 rapid boost steps", Cm24(), 180f);
            yield return Guard("CM-10 spawn and clear from the client", Cm10(), 180f);
            yield return Guard("CM-11 infinite money for a remote modded player", Cm11(), 150f);
            yield return Guard("CM-12 add money on the client", Cm12(), 120f);
            yield return Guard("CM-49 the money command follows the host's money rules", Cm49(), 180f);
            yield return Guard("CM-13 split-screen on the client", Cm13(), 360f);
            yield return Guard("CM-15 a boost from before, on a host-side respawn", Cm15(), 180f);
            yield return Guard("CM-22 map icons come from the client's own save", Cm22(), 120f);
            yield return Guard("CM-23 host-run rules on a remote modded player", HostRules("CM-23", false), 300f);
            yield return Guard("CM-18 far teleport, as the client sees it", Cm18(), 240f);
            yield return Guard("CM-20 travel while a vote is open", Cm20(), 120f);
            yield return Guard("CM-20 back on the island", BackOnIsland("CM-20"), 600f);
            yield return Guard("CM-19 travel to Space and back, online", Cm19("CM-19", true), 720f);
            yield return Guard("CM-19 back on the island", BackOnIsland("CM-19"), 600f);
            yield return Guard("CM-16 leave and rejoin", Cm16(), 480f);
            yield return Guard("CM-17 the client leaves mid-teleport", Cm17(), 480f);
            yield return Guard("CM-21 shop unlock on the client", Cm21(), 1200f);
        }

        private IEnumerator RunB()
        {
            yield return Guard("CM-00 baseline", Baseline("CM-00", false), 60f);
            yield return Guard("CM-30 a toolkit-only client gets the host-run rules and pays its own way", Cm30(), 420f);
            yield return Guard("CM-31 no noise toward a client without the channel", Cm31(), 120f);
        }

        private IEnumerator RunC()
        {
            yield return Guard("CM-00 baseline", Baseline("CM-00", false), 60f);
            yield return Guard("CM-35 a vanilla client in a world with cheats on", Cm35(), 420f);
            yield return Guard("CM-36 what the vanilla client sees", Cm36(), 90f);
        }

        private IEnumerator RunF()
        {
            yield return Guard("CM-01 late join: rules (old client)", Cm01(), 90f);
            yield return Guard("CM-00 baseline", Baseline("CM-00"), 60f);
            yield return Guard("CM-45 old client, new host", Cm45(), 360f);
            yield return Guard("CM-46 old client: boost table and Space flags", Cm46(), 900f);
            yield return Guard("CM-46 back on the island", BackOnIsland("CM-46"), 600f);
        }

        private IEnumerator RunG()
        {
            yield return Guard("CM-01 late join: rules (old host)", Cm01(), 90f);
            yield return Guard("CM-00 baseline", Baseline("CM-00"), 60f);
            yield return Guard("CM-47 new client, old host", Cm47(), 480f);
            yield return Guard("CM-48 travel and money with an old host", Cm48(), 420f);
            yield return Guard("CM-48 back on the island", BackOnIsland("CM-48"), 600f);
        }

        private IEnumerator RunH()
        {
            yield return Guard("CM-50 client below 0.5.2, new host", Cm50OldClient(), 300f);
        }

        private IEnumerator RunI()
        {
            yield return Guard("CM-50 new client, host below 0.5.2", Cm50OldHost(), 300f);
        }

        // ================================================================== client

        protected override IEnumerator ClientCases()
        {
            // The host doesn't run this test: pairing E is a host without the toolkit.
            if (NetHostToolkit() == PeerState.Absent) yield return Guard("CM-41 the host has nothing", Cm41(), 120f);
            else Skip("CM-00 client cases", "the host has the toolkit but doesn't run this test");
        }

        private static IEnumerator Nothing() { yield break; }

        private static PeerState NetHostToolkit() => Net.HostToolkit;

        protected override IEnumerator ClientStep(string name, string arg, int player, Action<string> detail)
        {
            var me = G.Local(player);
            var a = (arg ?? "").Split('|');
            switch (name)
            {
                case "sync": return CSync(a);
                case "kind": Say("kind", ModWorld.Kind.ToString()); return Nothing();
                case "pre1": return CPre1(arg);
                case "pre2": return CPre2(arg);
                case "pre3": return CPre3(arg);
                case "cm01": return CCm01(arg);
                case "cm02": return CCm02(arg);
                case "cm03": return CCm03(me, arg);
                case "cm04-mark": return CCm04Mark(me, arg);
                case "cm04-go": return CCm04Go(me, arg);
                case "cm26": return CCm26(me, arg);
                case "cm05": return CCm05(me, a);
                case "cm06": return CCm06(me, arg);
                case "cm07-req": return CCm07Req(me, arg);
                case "cm07-verify": return CCm07Verify(me, a);
                case "cm08-req": return CCm08Req(me, arg);
                case "cm08-verify": return CCm08Verify(me, arg);
                case "cm09-set": return CCm09Set(me);
                case "cm09-five": return CCm09Five(me);
                case "cm09-shown": return CCm09Shown(me);
                case "cm09-off": return CCm09Off(me);
                case "cm24": return CCm24(me, a);
                case "cm10-spawn": return CCm10Spawn(me);
                case "cm10-see": return CCm10See(a);
                case "cm10-clear": return CCm10Clear(me, a);
                case "cm10-off": return CCm10Off(me);
                case "cm11-prep": return CCm11Prep(me);
                case "cm11-pay": return CCm11Pay(me);
                case "cm12": return CCm12(me, arg);
                case "cm49-infinite": return CCm49Infinite(me, arg);
                case "cm49-off": return CCm49Off(me, arg);
                case "cm49-on": return CCm49On(me, arg);
                case "cm50-rules": return CCm50Rules(a);
                case "cm50-old-money": return CCm50OldMoney(me);
                case "cm50-take": return CCm50Take(me, arg);
                case "cm12-off": return CCm12Off(arg);
                case "cm13-join": return CCm13Join();
                case "cm13-tp": return CCm13Tp(me, player, arg);
                case "cm13-speed": return CCm13Speed(me, player);
                case "cm13-money": return CCm13Money(me, player);
                case "cm13-check": return CCm13Check();
                case "cm13-drop": return CCm13Drop();
                case "cm14": return CCm14(a);
                case "cm15-set": return CCm15Set(me);
                case "cm15-shown": return CCm15Shown(me);
                case "cm16-pre": return CCm16Pre(me);
                case "cm16-post": return CCm16Post(me, arg);
                case "cm17-request": return CCm17Request(me, arg);
                case "cm17-after": return CCm17After(me, arg);
                case "cm18": return CCm18(me);
                case "cm19-prep": return CCm19Prep(me);
                case "cm19-request": return CCm19Request(me, a);
                case "cm19-spawn": return CCm19Spawn(me);
                case "cm19-vote": return CCm19Vote(a);
                case "cm19-arrive": return CCm19Arrive(me, a);
                case "cm20": return CCm20(me);
                case "cm21": return CCm21(me, a);
                case "cm22": return CCm22(me);
                case "cm30-pre": return CCm30Pre(me);
                case "cm30-post": return CCm30Post(me, arg);
                case "cm31": return CCm31(arg);
                case "cm40": return CCm40(me);
                default: return base.ClientStep(name, arg, player, detail);
            }
        }
    }
}
