// The client's side: ClientStep answers (see NetTest.cs for the list), and the client-alone cases. Checks say "client:".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using IngameDebugConsole;
using ModdingToolkit;
using UnityEngine;

namespace CheatsNetTest
{
    public partial class NetTest
    {
        private static void Cmd(string line)
        {
            Info("> " + line);
            try { DebugLogConsole.ExecuteCommand(line); }
            catch (Exception e) { Info("command '" + line + "' threw " + e.Message); }
        }

        private static IEnumerator Stay(Func<bool> cond, float seconds)   // true for the whole time
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < seconds && cond()) yield return null;
        }

        private static bool Near3(float a, float b, float tol = 0.02f) => Mathf.Abs(a - b) <= tol;

        /// <summary>The Cheats page's rows for a local player (opens the mods menu and the Cheats entry, reads it, closes it).</summary>
        private List<string> _rows = new List<string>();
        /// <summary>The Cheats page's action rows (buttons, submenus, arrow rows) whose icon slot is empty or missing; null when not read.</summary>
        private List<string> _bare;
        private IEnumerator MenuRows(ModPlayer player)
        {
            _rows = new List<string>();
            _bare = null;
            var pc = G.Pc(player);
            if (player == null || !pc) yield break;
            ModMenu.Open(player);
            yield return Until(() => ModMenu.IsOpen(player), 8f);
            yield return Wait(1f);
            if (KitMenu())
            {
                // Toolkit 0.4.6 and later: the root lists every mod's entries; the rows are on the Cheats page, read as drawn
                // (one per text-area line and row).
                OpenCheatsEntry(player);
                yield return null; yield return null; yield return null;
                _rows = KitRows(player);
                _bare = BareRows(player);
            }
            else _rows = OldRows(pc);   // an older toolkit (a 0.4.4 client in pairings F/G): the game's buttons, as before
            ModMenu.Close(player);
            yield return Until(() => !ModMenu.IsOpen(player), 4f);
        }

        /// <summary>This machine's toolkit draws the menu itself (0.4.6 and later). Older ones have no KitProbe seam.</summary>
        private static bool KitMenu()
        {
            var tk = LoadedVersion("cwan.moddingtoolkit");
            return tk != null && tk >= new Version(0, 4, 6);
        }

        // Kept out of MenuRows so a toolkit without the seam never JITs a call into it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void OpenCheatsEntry(ModPlayer player) => ModdingToolkit.Testing.KitProbe.OpenEntry(player, "Cheats");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool PressRow(ModPlayer player, string label) => ModdingToolkit.Testing.KitProbe.Press(player, label);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<string> AllLabels(ModPlayer player) => ModdingToolkit.Testing.KitProbe.Labels(player);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<string> KitRows(ModPlayer player) =>
            ModdingToolkit.Testing.KitProbe.Rows(player).Where(r => r.Kind != "back").Select(r => r.Label).ToList();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<string> BareRows(ModPlayer player) =>
            ModdingToolkit.Testing.KitProbe.Rows(player)
                .Where(r => r.Kind == "button" || r.Kind == "submenu" || r.Kind == "gamepage" || r.Kind == "toggle" || r.Kind == "stepper")
                .Where(r => !(r.HasIcon && r.Object && r.Object.GetComponentsInChildren<UnityEngine.UI.Image>(true).Any(i => i && i.name == "Icon" && i.gameObject.activeInHierarchy && i.sprite)))
                .Select(r => r.Label).ToList();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<string> OldRows(PlayerController pc)
        {
            var c = UnityEngine.Object.FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>(true).FirstOrDefault(x => x && x.GetPlayerController() == pc && x.bOpen && x.gameObject.activeInHierarchy);
            return c && c.textMenu ? Edition.Seq(c.textMenu.menuButtons).Select(b => b && b.titleText ? b.titleText.text : "").ToList() : new List<string>();
        }

        private static string Texts(IEnumerable<Cm.Note> notes) => string.Join(" | ", notes.Select(n => n.Text).ToArray());

        /// <summary>Notices shown on this machine since a record index.</summary>
        private static List<Cm.Note> ShownSince(int from) => Cm.Shown.Skip(from).ToList();

        private int ClientCount(int from, string text) => Cm.Shown.Skip(from).Count(n => n.Text == text);

        private IEnumerator AtSpot(string name, ModPlayer me, Vector3 target, float seconds)
        {
            var o = new Outcome();
            yield return Until(() => G.Flat(G.Pos(me), target) <= 7.5f, seconds, o);
            Check(name, o.Ok, $"at {G.Show(G.Pos(me))}, target {G.Show(target)}, {o.Seconds:F1} s");
        }

        // ---- the preamble and the sync ----

        private IEnumerator CSync(string[] a)
        {
            if (!Cm.Present) yield break;
            yield return Until(() => Cm.Loaded, 15f);
            var o = new Outcome();
            yield return Until(() => Cm.Bits() == a[1], 15f, o);
            Check($"{a[0]} client: its effective rule table matches the host's", o.Ok, $"mine {Cm.Bits()}, host {a[1]}");
        }

        private IEnumerator CPre1(string hostMods)
        {
            var host = Ids(hostMods);
            Say("pre1-mods", string.Join(",", Installed()));
            Check("PRE-1 client: the host has the toolkit", Net.HostToolkit == PeerState.Present, $"{Net.HostToolkit}");
            var bad = FourMods.Where(g => Net.HostHasMod(g) != host.Contains(g)).ToList();
            Check("PRE-1 client: HostHasMod matches the host's mods exactly for the four mods", bad.Count == 0, $"host has [{string.Join(",", host)}]; differs: [{string.Join(",", bad)}]");
            yield break;
        }

        private IEnumerator CPre2(string arg)
        {
            if (!Cm.Present) yield break;
            yield return Until(() => Cm.Loaded, 15f);
            var a = arg.Split('|');
            Check("PRE-2 client: the world file is loaded here", Cm.Loaded && Cm.File != null && Cm.File.IsLoaded);
            Check("PRE-2 client: the client can't edit the world values", Cm.File != null && !Cm.File.CanEdit);
            if (a[0] == "defaults")
                Check("PRE-2 client: the host has no Cheats Menu, so every value is its default and cheats are off", !Cm.Activated && Cm.Bits().All(c => c == '0'), $"activated {Cm.Activated}, on {Cm.Bits()}");
            else
            {
                var o = new Outcome();
                yield return Until(() => (Cm.File.Activation.Value ? "1" : "0") == a[1] && Cm.SettingBits() == a[2], 10f, o);
                Check("PRE-2 client: the world values equal the host's", o.Ok, $"mine {(Cm.File.Activation.Value ? 1 : 0)}|{Cm.SettingBits()}, host {a[1]}|{a[2]}");
            }
        }

        private IEnumerator CPre3(string arg)
        {
            var a = arg.Split('|');
            string mine = string.Join(",", Net.Players.Select(p => p.NetworkId.ToString()).OrderBy(x => x).ToArray());
            Check("PRE-3 client: on the island, free roam", ModWorld.Kind == WorldKind.Island && ModWorld.IsFreeRoam, $"{ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}");
            Check("PRE-3 client: the same players with the same network ids as the host", mine == a[0], $"mine [{mine}], host [{a[0]}]");
            if (Cm.Present && Cm.File != null) Check("PRE-3 client: this world's Cheats Menu is active here as it is on the host", (Cm.File.ActiveHere ? "1" : "0") == a[1], $"mine {Cm.File.ActiveHere}, host {a[1]}");
            yield break;
        }

        // ---- CM-01, CM-14 late join ----

        private IEnumerator CCm01(string arg)
        {
            var a = arg.Split('|');
            var o = new Outcome();
            yield return Until(() => Cm.Loaded && Cm.Bits() == a[0], 15f, o);
            Check("CM-01 client: right after joining, the effective rules match the host's (cheats active)", o.Ok, $"mine {Cm.Bits()}, host {a[0]}; activated {Cm.Activated}");
            Check("CM-01 client: the client is told the world is active", Cm.Activated);
            var me = G.Local(0);
            yield return MenuRows(me);
            Check("CM-01 client: the menu shows the host's \"For everyone\" line", _rows.Any(t => t == a[1]), $"want '{a[1]}', rows: {string.Join(" | ", _rows)}");
            // 0.5.1 and later: the game's map icons on every action row, also on a client (the rows come from the host's rules).
            if (_bare != null && Cm.Present && Cm.Version >= new Version(0, 5, 1))
                Check("CM-01 client: every action row on the Cheats page shows its icon", _bare.Count == 0, "without one: " + string.Join(", ", _bare) + $"; rows: {string.Join(" | ", _rows)}");
        }

        private IEnumerator CCm14(string[] a)
        {
            uint hostId = uint.Parse(a[0]);
            float speed = G.PF(a[1]); int weather = int.Parse(a[2]); var ids = Ids(a[3]); float deg = G.PF(a[4]);
            string want = string.Concat(Cm.RuleNames.Select(r => LateOn.Contains(r) ? '1' : '0'));
            Check("CM-14 client: the late-join rule set is in force", Cm.Bits() == want, $"mine {Cm.Bits()}, wanted {want}");
            var o = new Outcome();
            yield return Until(() => Cm.ViewOf(hostId, out float s, out _, out _) && Near3(s, speed), 15f, o);
            Cm.ViewOf(hostId, out float seen, out _, out _);
            Check("CM-14 client: the host player's speed 2.5 is in this client's table", o.Ok, $"seen {seen}, host {speed}");
            if (weather >= 0) Check("CM-14 client: the weather is the one the host set before the join", G.WeatherIndex() == weather, $"mine {G.WeatherIndex()}, host {weather}");
            Check("CM-14 client: the time of day is near the host's (within 20 degrees)", G.Angle(G.TimeOfDay, deg) < 20f, $"mine {G.TimeOfDay:F1}, host {deg:F1}");
            foreach (var id in ids)
            {
                var so = new Outcome();
                uint nid = uint.Parse(id);
                yield return Until(() => G.Exists(nid), 20f, so);
                Check($"CM-14 client: the prop spawned before the join (network id {id}) exists here", so.Ok, $"{so.Seconds:F1} s");
            }
            if (ids.Length == 0) Skip("CM-14 client: the prop spawned before the join", "none was spawned");
            var shown = ShownSince(0);
            Check("CM-14 client: \"Cheats in this world mark your own world ...\" showed once", shown.Count(n => n.Text.StartsWith("Cheats in this world mark your own world")) == 1, Texts(shown));
            Check("CM-14 client: \"Buying for free marks ...\" showed once", shown.Count(n => n.Text.StartsWith("Buying for free marks your own world")) == 1, Texts(shown));
            Check("CM-14 client: no refusal and no \"Teleported.\" from before the join", !shown.Any(n => n.Text == "Teleported." || n.Text.Contains("isn't allowed")), Texts(shown));
        }

        // ---- CM-02 live rule changes ----

        private IEnumerator CCm02(string arg)
        {
            var a = arg.Split('|'); bool want = a[1] == "1";
            float t0 = Time.realtimeSinceStartup;
            var o = new Outcome();
            Func<bool> now = a[0] == "activation" ? (Func<bool>)(() => Cm.Activated) : () => Cm.On(a[0]);
            yield return Until(() => now() == want, 5f, o);
            Check($"CM-02 client: {a[0]} turned {(want ? "on" : "off")} here within 2 s of the host's change", o.Ok && o.Seconds <= 2f, $"{o.Seconds:F2} s");
            if (a[0] == "Teleport")
            {
                var me = G.Local(0);
                yield return MenuRows(me);
                bool row = _rows.Any(t => t.IndexOf("Teleport", StringComparison.OrdinalIgnoreCase) >= 0);
                Check($"CM-02 client: the menu {(want ? "has" : "has no")} Teleport row", row == want, string.Join(" | ", _rows));
            }
        }

        // ---- CM-03, CM-04, CM-26 teleport ----

        private IEnumerator CCm03(ModPlayer me, string arg)
        {
            var target = G.PV(arg);
            int s0 = Cm.Shown.Count, l0 = _log.Count;
            Cm.RequestCoords(me, target);
            yield return AtSpot("CM-03 client: the client's character is within 7.5 m of the target", me, target, 40f);
            Say("cm03-pos", G.V(G.Pos(me)));
            yield return Wait(2f);
            Check("CM-03 client: exactly one \"Teleported.\" showed", ClientCount(s0, "Teleported.") == 1, Texts(ShownSince(s0)));
            if (Cm.IsNew) Check("CM-03 client: the notice is in the feed", G.Feed(G.Pc(me)).Any(t => t.Contains("Teleported.")), string.Join(" | ", G.Feed(G.Pc(me))));
            var errs = ErrorsSince(l0);
            Check("CM-03 client: no errors in the log", errs.Count == 0, string.Join(" | ", errs.Take(2).ToArray()));
        }

        private IEnumerator CCm04Mark(ModPlayer me, string arg)
        {
            var wp = G.Pc(me)?.GetPlayerControllerWaypoint();
            Check("CM-04 client: the player has a map waypoint component", wp != null);
            if (wp != null) wp.ClientShowWaypoint(G.PV(arg));
            yield return Wait(0.5f);
        }

        private IEnumerator CCm04Go(ModPlayer me, string arg)
        {
            int s0 = Cm.Shown.Count;
            Cm.RequestMarker(me);
            yield return AtSpot("CM-04 client: the client's character is within 7.5 m of its marker", me, G.PV(arg), 40f);
            yield return Wait(1.5f);
            Check("CM-04 client: one \"Teleported.\" showed", ClientCount(s0, "Teleported.") == 1, Texts(ShownSince(s0)));
        }

        private IEnumerator CCm26(ModPlayer me, string arg)
        {
            var a = arg.Split('|'); var b = G.PV(a[1]);
            var wp = G.Pc(me)?.GetPlayerControllerWaypoint();
            if (wp != null) wp.ClientShowWaypoint(b);
            Cm.RequestMarker(me);   // in the same frame as the move: the host may still hold the old marker
            yield return Wait(8f);
            Check("CM-26 client: the character landed at the new marker (not the old one)", G.Flat(G.Pos(me), b) <= 7.5f, $"at {G.Show(G.Pos(me))}, new {G.Show(b)}, old {a[0]}");
        }

        // ---- CM-05 refusals ----

        private IEnumerator CCm05(ModPlayer me, string[] a)
        {
            int s0 = Cm.Shown.Count;
            string want;
            switch (a[0])
            {
                case "tp": Cm.RequestCoords(me, G.PV(a[1])); want = "Teleporting isn't allowed in this world."; break;
                case "time": Cm.RequestTime(me, float.Parse(a[1], CultureInfo.InvariantCulture)); want = "Changing the time isn't allowed in this world."; break;
                case "weather": Cm.RequestWeather(me, int.Parse(a[1])); want = "Changing the weather isn't allowed in this world."; break;
                default:   // busy: two requests in one frame
                    Cm.RequestCoords(me, G.PV(a[1])); Cm.RequestCoords(me, G.PV(a[1]));
                    yield return Wait(6f);
                    yield return AtSpot("CM-05 client: the character arrived at the target after the double request", me, G.PV(a[1]), 40f);
                    Check("CM-05 client: it was told to wait once and teleported once", ClientCount(s0, "Wait, you are still teleporting.") == 1 && ClientCount(s0, "Teleported.") == 1, Texts(ShownSince(s0)));
                    yield break;
            }
            yield return Wait(2.5f);
            Check($"CM-05 client: exactly one refusal \"{want}\" showed", ClientCount(s0, want) == 1, Texts(ShownSince(s0)));
        }

        // ---- CM-06 a forged player id ----

        private IEnumerator CCm06(ModPlayer me, string arg)
        {
            var host = Net.Players.FirstOrDefault(p => p.IsLocal == false && p.NetworkId != me.NetworkId) ?? Net.Players.First(p => p.NetworkId != me.NetworkId);
            var ch = Net.Channel(Cm.Plugin);
            // The mod's own wire format: [type][player id][x][y][z] for teleport (type 11), [type][player id][hour] for time (type 21).
            byte[] Tele(Vector3 v)
            {
                using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)11); w.Write(host.NetworkId); w.Write(v.x); w.Write(v.y); w.Write(v.z); w.Flush(); return ms.ToArray(); }
            }
            byte[] Time(float hour)
            {
                using (var ms = new MemoryStream()) using (var w = new BinaryWriter(ms)) { w.Write((byte)21); w.Write(host.NetworkId); w.Write(hour); w.Flush(); return ms.ToArray(); }
            }
            ch.SendToHost(Tele(G.PV(arg)));
            ch.SendToHost(Time(3f));
            yield return Wait(2f);
            Check("CM-06 client: the forged requests were sent without an error here", true, $"as player {host.NetworkId} (the host's), I am {me.NetworkId}");
        }

        // ---- CM-07, CM-08 ----

        private IEnumerator CCm07Req(ModPlayer me, string arg)
        {
            Cm.RequestTime(me, float.Parse(arg, CultureInfo.InvariantCulture));
            yield return Wait(1f);
        }

        private IEnumerator CCm07Verify(ModPlayer me, string[] a)
        {
            float hostDeg = G.PF(a[0]); int hostDay = int.Parse(a[1]);
            var o = new Outcome();
            yield return Until(() => G.Angle(G.TimeOfDay, hostDeg) < 6f && G.Day == hostDay, 10f, o);
            Check($"CM-07 client: this machine's clock agrees with the host's after setting {a[2]}:00", o.Ok, $"mine {G.TimeOfDay:F1} deg day {G.Day}, host {hostDeg:F1} day {hostDay}");
            string hh = ((int)float.Parse(a[2], CultureInfo.InvariantCulture)).ToString();
            var shown = Cm.Shown.Where(n => n.Text.StartsWith("The time is now")).Select(n => n.Text).ToList();
            Check("CM-07 client: a \"The time is now ...\" notice showed", shown.Count > 0, string.Join(" | ", shown));
        }

        private IEnumerator CCm08Req(ModPlayer me, string arg)
        {
            Cm.RequestWeather(me, int.Parse(arg));
            yield return Wait(1f);
        }

        private IEnumerator CCm08Verify(ModPlayer me, string arg)
        {
            int idx = int.Parse(arg);
            var o = new Outcome();
            yield return Until(() => G.WeatherIndex() == idx, 10f, o);
            Check("CM-08 client: this machine shows the requested weather", o.Ok, $"mine {G.WeatherIndex()}, wanted {idx}");
            var names = Cm.WeatherNames();
            string name = idx >= 0 && idx < names.Count ? names[idx] : "?";
            Check("CM-08 client: \"The weather is now <name>.\" showed", Cm.Shown.Any(n => n.Text == "The weather is now " + name + "."), $"{name}; shown: {Texts(Cm.Shown)}");
        }

        // ---- CM-09 noclip, speed, jump ----

        private IEnumerator CCm09Set(ModPlayer me)
        {
            Cm.ToggleNoclip(me);
            Cm.SetBoost(me, true, 2f);
            Cm.SetBoost(me, false, 1.5f);
            var o = new Outcome();
            yield return Until(() => Cm.ShownNoclip(me) && Near3(Cm.ShownSpeed(me), 2f) && Near3(Cm.ShownJump(me), 1.5f), 10f, o);
            Check("CM-09 client: the menu state shows noclip on, speed 2.0, jump 1.5", o.Ok, $"noclip {Cm.ShownNoclip(me)}, speed {Cm.ShownSpeed(me)}, jump {Cm.ShownJump(me)}");
        }

        private IEnumerator CCm09Five(ModPlayer me)
        {
            // Asks for 5 with one big step: the client's own clamp (0.5 to 3) is bypassed so the host's clamp is what's tested.
            var pc = G.Pc(me); var ch = G.Ch(me);
            G.Sandbox.ClientIncreasePlayerSpeed(pc, ch, 3f);
            yield return Wait(1f);
        }

        private IEnumerator CCm09Shown(ModPlayer me)
        {
            var o = new Outcome();
            yield return Until(() => Near3(Cm.ShownSpeed(me), 3f), 8f, o);
            Check("CM-09 client: the client shows speed 3.0 (the host's clamp)", o.Ok, $"shown {Cm.ShownSpeed(me)}");
        }

        private IEnumerator CCm09Off(ModPlayer me)
        {
            var o = new Outcome();
            yield return Until(() => !Cm.On("SpeedBoost"), 10f, o);
            yield return Wait(1f);
            Check("CM-09 client: SpeedBoost is off here and the shown speed is back to 1.0", o.Ok && Near3(Cm.ShownSpeed(me), 1f), $"on {Cm.On("SpeedBoost")}, shown {Cm.ShownSpeed(me)}");
        }

        // ---- CM-24 rapid steps ----

        private IEnumerator CCm24(ModPlayer me, string[] a)
        {
            switch (a[0])
            {
                case "reset":
                    Cm.SetBoost(me, true, 1f);
                    var o = new Outcome();
                    yield return Until(() => Near3(Cm.ShownSpeed(me), 1f), 8f, o);
                    Check("CM-24 client: the speed is back at 1.0 before the run", o.Ok, $"shown {Cm.ShownSpeed(me)}");
                    break;
                case "fast":
                    for (int i = 0; i < 5; i++) { Cm.SetBoost(me, true, Cm.ShownSpeed(me) + 0.5f); yield return null; }
                    yield return Wait(3f);
                    Say("cm24-fast", G.N(Cm.ShownSpeed(me)));
                    break;
                default:
                    for (int i = 0; i < 5; i++) { Cm.SetBoost(me, true, Cm.ShownSpeed(me) + 0.5f); yield return Wait(0.3f); }
                    yield return Wait(3f);
                    Say("cm24-slow", G.N(Cm.ShownSpeed(me)));
                    break;
            }
        }

        // ---- CM-10 spawn and clear ----

        private IEnumerator CCm10Spawn(ModPlayer me)
        {
            var entries = Cm.SpawnEntries();
            var prop = entries.FirstOrDefault(e => e.Group.IndexOf("Vehicle", StringComparison.OrdinalIgnoreCase) < 0 && e.Prop != null);
            var car = entries.FirstOrDefault(e => e.Group.IndexOf("Vehicle", StringComparison.OrdinalIgnoreCase) >= 0 && e.Prop != null);
            Check("CM-10 client: the spawn catalog has a prop and a vehicle", prop.Prop != null && car.Prop != null, $"{entries.Count} entries");
            if (prop.Prop != null) Info("CM-10 spawn: " + prop.Name + " -> " + Cm.Spawn(me, prop.Prop));
            yield return Wait(0.5f);
            if (car.Prop != null) Info("CM-10 spawn: " + car.Name + " -> " + Cm.Spawn(me, car.Prop));
        }

        private IEnumerator CCm10See(string[] a)
        {
            foreach (var id in Ids(a[0]))
            {
                var o = new Outcome(); uint nid = uint.Parse(id);
                yield return Until(() => G.Exists(nid), 20f, o);
                Check($"CM-10 client: the spawned object {id} exists here", o.Ok, $"{o.Seconds:F1} s");
            }
        }

        private IEnumerator CCm10Clear(ModPlayer me, string[] a)
        {
            int s0 = Cm.Shown.Count;
            Cm.Clear(me);
            var o = new Outcome();
            yield return Until(() => Ids(a[1]).All(i => !G.Exists(uint.Parse(i))), 20f, o);
            Check("CM-10 client: every spawned object is gone here after Clear", o.Ok, $"{o.Seconds:F1} s");
            Check($"CM-10 client: \"{a[0]}\" showed once", ClientCount(s0, a[0]) == 1, Texts(ShownSince(s0)));
        }

        private IEnumerator CCm10Off(ModPlayer me)
        {
            var o = new Outcome();
            yield return Until(() => !Cm.On("Spawning"), 8f, o);
            int s0 = Cm.Shown.Count;
            var prop = Cm.SpawnEntries().FirstOrDefault(e => e.Prop != null);
            if (prop.Prop != null) Cm.Spawn(me, prop.Prop);
            yield return Wait(3f);
            Check("CM-10 client: with Spawning off, asking to spawn shows nothing", Cm.Shown.Count == s0, Texts(ShownSince(s0)));
        }

        // ---- CM-11, CM-12 money ----

        private int _m0, _c11;
        private int _l0;

        private IEnumerator CCm11Prep(ModPlayer me)
        {
            var pc = G.Pc(me);
            if (G.Money(pc) < 2000) { Info("CM-11 client: topping up: " + Cm.Give(me, 2000)); yield return Wait(1f); }
            _m0 = G.Money(pc); _l0 = _log.Count; _c11 = Cm.Shown.Count;
            Info($"CM-11 client: balance before: {_m0}");
        }

        private IEnumerator CCm11Pay(ModPlayer me)
        {
            var pc = G.Pc(me);
            // The client's own purchase (the host's charge was sent by the host's step): a local UpdateMoney(-100).
            var emp = pc.GetPlayerControllerEmployment();
            if (emp) emp.UpdateMoney(-100);
            yield return Wait(3f);
            if (_m0 < 600) Skip("CM-11 client: the real balance is unchanged after both charges", $"the real balance was only {_m0} before, so a charge can't show");
            else Check("CM-11 client: with infinite money on, neither charge (host -500, local -100) took money: the real balance is unchanged", G.Money(pc) == _m0, $"{_m0} -> {G.Money(pc)}");
            Check("CM-11 client: the balance shown is at least the floor (999999)", emp && emp.GetLocalMoney() >= 999999, emp ? $"{emp.GetLocalMoney()}" : "no employment");
            // The plan: infinite money marks the client's own world, with a backup first, and tells the player once.
            var marks = Since(_l0).Where(l => l.Contains("Client mark:") && l.Contains("is marked as cheated")).ToList();
            Check("CM-11 client: the purchase marked this client's own world as cheated (one \"Client mark\" line)", marks.Count == 1, $"{marks.Count} line(s): {string.Join(" | ", marks.ToArray())}");
            // The toolkit backs a world up on its first mark only (AchievementsMine.MarkOnDisk). The prep's top-up through Add
            // money, or an earlier case, may have made that mark, so look at the whole run.
            var run = Since(0);
            int backup = run.FindIndex(l => l.Contains("backed up this machine's own world before marking it") || l.Contains("was backed up since the game's last save"));
            int first = run.FindIndex(l => l.Contains("achievements are off for good in this machine's own world"));
            if (first < 0) Skip("CM-11 client: the own world was backed up before its first mark", "no first mark in this run: the world was marked before it started");
            else Check("CM-11 client: the own world was backed up before its first mark (whole run)", backup >= 0 && backup < first,
                $"backup at line {backup}, first mark at line {first}: " + string.Join(" | ", run.Where(l => l.Contains("[achievements]") && l.Contains("own world")).Take(3).ToArray()));
            int free = Cm.Shown.Count(n => n.Text.StartsWith("Buying for free marks your own world"));
            Check("CM-11 client: \"Buying for free marks your own world ...\" was shown once (in the whole run)", free == 1, $"{free} time(s)");
        }

        private IEnumerator CCm12(ModPlayer me, string hostToolkit)
        {
            if (BeforeConsoleCheats(hostToolkit)) { yield return CCm12OldHost(me); yield break; }
            var pc = G.Pc(me);
            int b0 = G.Money(pc); int s0 = Cm.Shown.Count; int l0 = _log.Count;
            ModMenu.Open(me);
            yield return Until(() => ModMenu.IsOpen(me), 8f);
            yield return Wait(1f);
            OpenCheatsEntry(me);
            yield return null; yield return null; yield return null;
            bool sub = PressRow(me, "Add money");
            yield return null; yield return null; yield return null;
            var labels = AllLabels(me);
            Check("CM-12 client: the Add money page says this machine's own world will be marked", sub && labels.Any(t => t.StartsWith("Your own world")), $"pressed {sub}; {string.Join(" | ", labels.ToArray())}");
            ModMenu.Close(me);
            yield return Until(() => !ModMenu.IsOpen(me), 4f);
            string msg = Cm.Give(me, 1000);
            Check("CM-12 client: Give(1000) says \"Added 1,000.\"", msg == "Added 1,000.", msg);
            Cm.NoticeShow(me, msg);
            yield return Wait(1f);
            Check("CM-12 client: the real balance rose by 1000", G.Money(pc) == b0 + 1000, $"{b0} -> {G.Money(pc)}");
            // The toolkit marks the client's own world. Its line is written once: an earlier case of this run (CM-11) may have marked it.
            const string ownMark = "achievements are off for good in this machine's own world";
            bool now = Since(l0).Any(l => l.Contains(ownMark)), earlier = !now && Since(0).Any(l => l.Contains(ownMark));
            Check("CM-12 client: adding money marks this machine's own world (the toolkit's line, not Cheats Menu's)",
                (now || earlier) && !Since(l0).Any(l => l.Contains("Client mark")), now ? "marked by this add" : earlier ? "marked earlier in this run" : "no mark line");
        }

        private IEnumerator CCm12Off(string arg)
        {
            var o = new Outcome();
            yield return Until(() => Cm.Bits() == arg, 10f, o);
            var pc = G.Pc(G.Local(0));
            int b0 = G.Money(pc); int l0 = _log.Count;
            yield return Until(() => ModPermissions.Can(G.Local(0), "moddingtoolkit.money").State == ModPermissionState.No, 5f);
            Cmd("money +1000");
            yield return Wait(1f);
            var lines = Since(l0);
            Check("CM-12 client: with AddMoney off the command is refused (\"isn't allowed\") and the balance is unchanged", G.Money(pc) == b0 && lines.Any(l => l.Contains("Changing money isn't allowed in this world.")), $"{b0} -> {G.Money(pc)}; {string.Join(" | ", lines.Take(3).ToArray())}");
        }

        private IEnumerator CCm12OldHost(ModPlayer me)
        {
            yield return MenuRows(me);
            Check("CM-48 client: with a host toolkit before 0.4.9 the Cheats page has no \"Add money\"", _rows.Count > 0 && !_rows.Any(t => t.StartsWith("Add money")), string.Join(" | ", _rows));
            var pc = G.Pc(me); int b0 = G.Money(pc); int l0 = _log.Count;
            Cmd("money +1000");
            yield return Wait(1f);
            Check("CM-48 client: `money +1000` says the host's toolkit is too old and the balance is unchanged",
                G.Money(pc) == b0 && Since(l0).Any(l => l.Contains("too old for console cheats")), $"{b0} -> {G.Money(pc)}; {string.Join(" | ", Since(l0).Take(3).ToArray())}");
        }

        // ---- CM-49 the money command under the host's rules ----

        /// <summary>Types a money command and checks that it is refused with <paramref name="reason"/> and the balance stays.</summary>
        private IEnumerator MoneyRefused(ModPlayer me, string line, string reason)
        {
            int? b0 = me.Money; int l0 = _log.Count;
            Cmd(line);
            yield return Wait(1f);
            Check($"CM-49 client: `{line}` is refused (\"{reason}\") and the balance is unchanged",
                me.Money == b0 && Since(l0).Any(l => l.Contains(reason)), $"{b0} -> {me.Money}; {string.Join(" | ", Since(l0).Take(3).ToArray())}");
        }

        private static ModPermissionState MoneyCan(ModPlayer me, bool take) =>
            ModPermissions.Can(me, take ? "moddingtoolkit.money.take" : "moddingtoolkit.money").State;

        private IEnumerator CCm49Infinite(ModPlayer me, string bits)
        {
            yield return Until(() => Cm.Bits() == bits && MoneyCan(me, true) == ModPermissionState.No, 10f);
            yield return MoneyRefused(me, "money -100", "Infinite money is on in this world, so money can't go down.");
        }

        private IEnumerator CCm49Off(ModPlayer me, string bits)
        {
            yield return Until(() => Cm.Bits() == bits && MoneyCan(me, false) == ModPermissionState.No, 10f);
            yield return MoneyRefused(me, "money +100", "Changing money isn't allowed in this world.");
        }

        private IEnumerator CCm49On(ModPlayer me, string bits)
        {
            yield return Until(() => Cm.Bits() == bits && MoneyCan(me, false) == ModPermissionState.Yes && MoneyCan(me, true) == ModPermissionState.Yes, 10f);
            int b0 = me.Money ?? -1;
            Cmd("money -100");
            yield return Wait(1f);
            Check("CM-49 client: with Allow changing money on and Infinite money off, `money -100` takes 100", b0 >= 0 && me.Money == Math.Max(0, b0 - 100), $"{b0} -> {me.Money}");
        }

        // ---- CM-50 one side below 0.5.2 ----

        private IEnumerator CCm50Rules(string[] a)
        {
            bool on = a.Length > 1 && a[1] == "1";
            var o = new Outcome();
            yield return Until(() => Cm.Activated == on && Cm.Bits() == a[0], 10f, o);
            Check($"CM-50 client: Cheats Menu is {(on ? "on" : "off")} here, as on the host", o.Ok, $"activated {Cm.Activated}, on {Cm.Bits()}, host {a[0]}");
        }

        private IEnumerator CCm50OldMoney(ModPlayer me)
        {
            var pc = G.Pc(me); int b0 = G.Money(pc);
            Cmd("money 100");
            yield return Wait(1f);
            Check("CM-50 client: this Cheats Menu's own `money 100` adds 100", G.Money(pc) == b0 + 100, $"{b0} -> {G.Money(pc)}");
        }

        private IEnumerator CCm50Take(ModPlayer me, string cheats)
        {
            bool on = cheats == "on";
            yield return Until(() => MoneyCan(me, true) == (on ? ModPermissionState.Yes : ModPermissionState.No), 10f);
            int b0 = me.Money ?? -1; int l0 = _log.Count;
            Cmd("money -1");
            yield return Wait(1f);
            if (on) Check("CM-50 client: after the host's `cheats on`, `money -1` takes 1", b0 >= 0 && me.Money == Math.Max(0, b0 - 1), $"{b0} -> {me.Money}");
            else Check("CM-50 client: after the host's `cheats off`, `money -1` is refused and the balance is unchanged",
                me.Money == b0 && Since(l0).Any(l => l.Contains("Cheats are off")), $"{b0} -> {me.Money}; {string.Join(" | ", Since(l0).Take(3).ToArray())}");
        }

        // ---- CM-13 split-screen ----

        private int _c13Mark; private int _p1Money;
        private IEnumerator CCm13Join()
        {
            _c13Mark = Cm.Shown.Count;
            var o = new Outcome();
            yield return JoinLocalPlayer(o);
            Check("CM-13 client: a second local player joined", o.Ok && LocalPcs().Count >= 2, $"{LocalPcs().Count} local players");
            yield return Wait(8f);
        }

        private IEnumerator CCm13Tp(ModPlayer me, int player, string arg)
        {
            Check("CM-13 client: this step runs for local player 2", player == 1 && me != null && me.LocalIndex == 1, $"player {player}");
            _c13Mark = Cm.Shown.Count;
            Cm.RequestCoords(me, G.PV(arg));
            yield return AtSpot("CM-13 client: player 2's character is within 7.5 m of the target", me, G.PV(arg), 40f);
            yield return Wait(1f);
        }

        private IEnumerator CCm13Speed(ModPlayer me, int player)
        {
            Cm.SetBoost(me, true, 2f);
            var o = new Outcome();
            yield return Until(() => Near3(Cm.ShownSpeed(me), 2f), 8f, o);
            Check("CM-13 client: player 2 shows speed 2.0", o.Ok, $"{Cm.ShownSpeed(me)}");
            Check("CM-13 client: player 1 still shows speed 1.0", Near3(Cm.ShownSpeed(G.Local(0)), 1f), $"{Cm.ShownSpeed(G.Local(0))}");
        }

        private IEnumerator CCm13Money(ModPlayer me, int player)
        {
            var pc2 = G.Pc(me); var pc1 = G.Pc(G.Local(0));
            int a2 = G.Money(pc2); _p1Money = G.Money(pc1);
            Cm.Give(me, 1000);
            yield return Wait(1f);
            Check("CM-13 client: 1000 went to player 2's balance", G.Money(pc2) == a2 + 1000, $"{a2} -> {G.Money(pc2)}");
            Check("CM-13 client: player 1's balance didn't change", G.Money(pc1) == _p1Money, $"{_p1Money} -> {G.Money(pc1)}");
        }

        private IEnumerator CCm13Check()
        {
            var p1 = G.Local(0); var p2 = G.Local(1);
            var told2 = Cm.Shown.Skip(_c13Mark).Where(n => n.Id == p2.NetworkId).Select(n => n.Text).ToList();
            var told1 = Cm.Shown.Skip(_c13Mark).Where(n => n.Id == p1.NetworkId).Select(n => n.Text).ToList();
            Check("CM-13 client: the teleport and money notices went to player 2's screen only", told2.Count > 0 && told1.Count == 0, $"player 2 [{string.Join(" | ", told2)}], player 1 [{string.Join(" | ", told1)}]");
            yield break;
        }

        private IEnumerator CCm13Drop()
        {
            yield return DropJoinedPlayers();
            Check("CM-13 client: back to one local player", LocalPcs().Count == 1, $"{LocalPcs().Count}");
        }

        // ---- CM-15, CM-16, CM-17, CM-18 ----

        private IEnumerator CCm15Set(ModPlayer me)
        {
            Cm.SetBoost(me, true, 2f);
            var o = new Outcome();
            yield return Until(() => Near3(Cm.ShownSpeed(me), 2f), 8f, o);
            Check("CM-15 client: the speed boost 2.0 is on", o.Ok, $"{Cm.ShownSpeed(me)}");
        }

        private IEnumerator CCm15Shown(ModPlayer me)
        {
            var o = new Outcome();
            yield return Until(() => G.Ch(me) != null && Near3(Cm.ShownSpeed(me), 2f), 20f, o);
            Check("CM-15 client: after the respawn the client still shows speed 2.0", o.Ok, $"{Cm.ShownSpeed(me)}");
        }

        private IEnumerator CCm16Pre(ModPlayer me)
        {
            Cm.SetBoost(me, true, 2f);
            var o = new Outcome();
            yield return Until(() => Near3(Cm.ShownSpeed(me), 2f), 8f, o);
            Check("CM-16 client: speed 2.0 is on before leaving", o.Ok, $"{Cm.ShownSpeed(me)}");
        }

        private IEnumerator CCm16Post(ModPlayer me, string arg)
        {
            var a = arg.Split('|');
            var o = new Outcome();
            yield return Until(() => Cm.Loaded && Cm.Bits() == a[0], 20f, o);
            Check("CM-16 client: after rejoining the rules match the host's", o.Ok, $"mine {Cm.Bits()}, host {a[0]}");
            Check("CM-16 client: the weather is the host's", G.WeatherIndex() == int.Parse(a[1]), $"mine {G.WeatherIndex()}, host {a[1]}");
            uint hostId = uint.Parse(a[3]);
            var o2 = new Outcome();
            yield return Until(() => Cm.ViewOf(hostId, out float s, out _, out _) && Near3(s, G.PF(a[2])), 15f, o2);
            Cm.ViewOf(hostId, out float seen, out _, out _);
            Check("CM-16 client: the host player's speed is in this client's table", o2.Ok, $"seen {seen}, host {a[2]}");
            Check("CM-16 client: this client shows speed 1.0 after rejoining (S-CM1)", Near3(Cm.ShownSpeed(me), 1f), $"shown {Cm.ShownSpeed(me)}");
        }

        private IEnumerator CCm17Request(ModPlayer me, string arg)
        {
            Cm.RequestCoords(me, G.PV(arg));
            yield return Wait(0.2f);
        }

        private IEnumerator CCm17After(ModPlayer me, string arg)
        {
            yield return Until(() => Cm.Loaded, 20f);
            int s0 = Cm.Shown.Count;
            Cm.RequestCoords(me, G.PV(arg));
            yield return AtSpot("CM-17 client: a teleport after rejoining works", me, G.PV(arg), 40f);
            yield return Wait(1.5f);
            Check("CM-17 client: \"Teleported.\" showed once", ClientCount(s0, "Teleported.") == 1, Texts(ShownSince(s0)));
        }

        private IEnumerator CCm18(ModPlayer me)
        {
            int l0 = _log.Count;
            Vector3 start = G.Pos(me), got = default; bool landed = false;
            foreach (var target in FarSpots)
            {
                int s0 = Cm.Shown.Count;
                float t0 = Time.realtimeSinceStartup;
                Cm.RequestCoords(me, target);
                var o = new Outcome();
                yield return Until(() => Cm.Shown.Skip(s0).Any(n => n.Text == "Teleported.") || Cm.Shown.Skip(s0).Any(n => n.Text.StartsWith("Couldn't") || n.Text.Contains("can't")), 45f, o);
                if (Cm.Shown.Skip(s0).Any(n => n.Text == "Teleported."))
                {
                    landed = true; got = target;
                    yield return Wait(2f);
                    Check("CM-18 client: the far teleport lands within 7.5 m (x/z)", G.Flat(G.Pos(me), target) <= 7.5f, $"{G.Show(G.Pos(me))} vs {G.Show(target)}, {Time.realtimeSinceStartup - t0:F1} s");
                    Check("CM-18 client: the character is standing, not falling through the world (y above -20, ground loaded under it)", G.Pos(me).y > -20f && UnityEngine.Object.FindObjectOfType<WorldManager>().IsSceneChunkLoaded(WorldManager.WorldToChunkSpace(G.Pos(me))), $"{G.Show(G.Pos(me))}");
                    break;
                }
                Info($"CM-18 far spot {G.Show(target)} wasn't accepted: {Texts(ShownSince(s0))}");
            }
            if (!landed) Skip("CM-18 client: the far teleport", "none of the guessed far spots was accepted");
            Check("CM-18 client: no errors in the log", ErrorsSince(l0).Count == 0, string.Join(" | ", ErrorsSince(l0).Take(2).ToArray()));
            // Back near the start so the next cases start where they expect to.
            Cm.RequestCoords(me, Near(start));
            yield return Wait(10f);
        }

        // ---- the Space trip: CM-19, CM-20 ----

        private IEnumerator CCm19Prep(ModPlayer me)
        {
            Say("cm19-ok", TrainingMet() ? "1" : "0");
            yield break;
        }

        private IEnumerator CCm19Request(ModPlayer me, string[] a)
        {
            if (a[0] == "back")
            {
                string first = Cm.TravelRequest(me);
                Check("CM-19 client: asking again within 30 s of the last trip says \"Wait N s before asking everyone again.\"", first != null && first.StartsWith("Wait "), $"{first ?? "(accepted)"}");
                if (first == null) yield break;
                var o = new Outcome(); string why = first;
                yield return Until(() => (why = Cm.TravelRequest(me)) == null, 40f, o);
                Check("CM-19 client: after the cooldown the request is accepted", why == null, $"{o.Seconds:F0} s; {why}");
            }
            else
            {
                string why = Cm.TravelRequest(me);
                Check("CM-19 client: the trip request is accepted (the vote prompt opens)", why == null, why ?? "");
            }
        }

        private IEnumerator CCm19Vote(string[] a)
        {
            var pc = G.Pc(G.Local(0));
            var o = new Outcome();
            yield return Until(() => { var p = BasicPrompt(pc); return p && p.IsShowing(); }, 20f, o);
            Check("CM-19 client: the vote prompt shows on the client", o.Ok, $"{o.Seconds:F1} s");
            var c = new Outcome();
            yield return ClickPrompt(pc, a[0] == "yes" ? 0 : 1, c, 20f);
            Check($"CM-19 client: the prompt closes on {(a[0] == "yes" ? "Yes" : "No")}", c.Ok, $"{c.Seconds:F1} s");
        }

        private IEnumerator CCm19Arrive(ModPlayer me0, string[] a)
        {
            var want = a[0] == "space" ? WorldKind.Space : WorldKind.Island;
            var o = new Outcome();
            yield return Until(() => ModWorld.Kind == want && G.Local(0) != null && G.Ch(G.Local(0)) != null, 240f, o);
            Check($"CM-19 client: {a[0]} loaded on the client", o.Ok, $"{ModWorld.Kind}, {o.Seconds:F0} s");
            var me = G.Local(0);
            var o2 = new Outcome();
            yield return Until(() => Cm.Bits() == a[1], 20f, o2);
            Check($"CM-19 client: the rules are the same in {a[0]}", o2.Ok, $"mine {Cm.Bits()}, host {a[1]}");
            var o3 = new Outcome();
            yield return Until(() => Near3(Cm.ShownSpeed(me), 2f), 20f, o3);
            Check($"CM-19 client: the speed boost 2.0 is still there in {a[0]}", o3.Ok, $"{Cm.ShownSpeed(me)}");
            if (a[0] == "space")
            {
                var offered = Cm.Offered();
                Check("CM-19 client: in Space the spawn menu offers the Space vehicles", offered.Count > 0, string.Join(", ", offered.Select(k => k.Key).ToArray()));
                yield return MenuRows(me);
                Check("CM-19 client: in Space the menu offers \"Back to the island\"", _rows.Any(t => t.StartsWith("Back to the island")), string.Join(" | ", _rows));
            }
        }

        private IEnumerator CCm19Spawn(ModPlayer me)
        {
            var offered = Cm.Offered();
            var ship = offered.FirstOrDefault(k => k.Key.IndexOf("Beginner", StringComparison.OrdinalIgnoreCase) >= 0);
            if (ship.Value == null && offered.Count > 0) ship = offered[0];
            if (ship.Value != null) Info("CM-19 spawn in Space: " + ship.Key + " -> " + Cm.Spawn(me, ship.Value));
            yield return Wait(0.5f);
        }

        private IEnumerator CCm20(ModPlayer me)
        {
            var pc = G.Pc(me);
            string why = Cm.TravelRequest(me);
            Check("CM-20 client: a second trip request while a prompt is open is refused (\"Answer the prompt that is open first...\")", why != null && why.StartsWith("Answer the prompt that is open first"), why ?? "(accepted)");
            var o = new Outcome();
            yield return Until(() => { var p = BasicPrompt(pc); return p && p.IsShowing(); }, 15f, o);
            Check("CM-20 client: the vote prompt is showing on the client", o.Ok);
            var c = new Outcome();
            yield return ClickPrompt(pc, 1, c, 15f);
            Check("CM-20 client: No closes it", c.Ok);
        }

        // ---- CM-21 shop unlock ----

        private IEnumerator CCm21(ModPlayer me, string[] a)
        {
            var pc = G.Pc(me);
            var u = pc ? pc.GetPlayerControllerUnlocker() : null;
            if (!u) { Check("CM-21 client: the unlocker exists", false); yield break; }
            int l0 = _log.Count;
            if (a[0] == "clothes")
            {
                var found = Cm.UnlockFound(0);
                var items = found.Select(Cm.UnlockClothing).Cast<ClothingAssetReference>().ToList();
                int owned0 = items.Count(c => u.IsClothingUnlocked(c));
                Info($"CM-21 client: {items.Count} clothes pieces found, {owned0} owned");
                if (items.Count == owned0) { Skip("CM-21 client: clothes unlock", "this character already owns every shop clothes piece"); yield break; }
                Cmd("unlock clothes confirm");
                var o = new Outcome();
                yield return Until(() => items.All(c => u.IsClothingUnlocked(c)), 720f, o);
                Check("CM-21 client: every shop clothes piece is unlocked", o.Ok, $"{items.Count(c => u.IsClothingUnlocked(c))} of {items.Count} after {o.Seconds:F0} s");
                var line = Since(l0).FirstOrDefault(l => l.Contains("backed up to "));
                string path = line == null ? null : line.Substring(line.IndexOf("backed up to ", StringComparison.Ordinal) + "backed up to ".Length).Trim();
                Check("CM-21 client: the world was backed up first and the folder exists", path != null && Directory.Exists(path), path ?? "no backup line");
                Check("CM-21 client: no errors in the log", ErrorsSince(l0).Count == 0, string.Join(" | ", ErrorsSince(l0).Take(2).ToArray()));
            }
            else
            {
                Cmd("unlock vehicles confirm");
                Say("cm21-started", "1");
                var o = new Outcome();
                yield return Until(() => !Cm.On("UnlockShopItems"), 60f, o);
                yield return Wait(15f);
                Check("CM-21 client: with the rule switched off mid-run the client sees it off and the log has no errors", o.Ok && ErrorsSince(l0).Count == 0, string.Join(" | ", ErrorsSince(l0).Take(2).ToArray()));
            }
        }

        // ---- CM-22 map icons ----

        private IEnumerator CCm22(ModPlayer me)
        {
            yield return Wait(3f);
            var pc = G.Pc(me);
            int expect = 0;
            try
            {
                var misc = pc.GetPlayerPersistentData()?.MiscData;
                var seen = new HashSet<string>();
                foreach (var d in UnityEngine.Object.FindObjectsOfType<WizardPresentData>())
                    foreach (var wp in (d ? d.GetWizardPresents() : null) ?? new WizardPresent[0])
                        if (wp != null && seen.Add(wp.presentGuidStr ?? "") && wp.bShowOnMap && System.Guid.TryParse(wp.presentGuidStr, out var g) && !misc.IsPresentUnlocked(g.ToGame())) expect++;
            }
            catch (Exception e) { Info("CM-22 expected count failed: " + e.Message); expect = -1; }
            int shown = Cm.ShownPresents(me);
            if (expect < 0) Skip("CM-22 client: the icon count", "the save couldn't be read");
            else Check("CM-22 client: the present icons shown equal the presents in this client's own save that aren't yet found", shown == expect, $"shown {shown}, own save {expect}");
        }

        // ---- CM-30 (B), CM-31 (B): a client with the toolkit and no Cheats Menu ----

        private IEnumerator CCm30Pre(ModPlayer me)
        {
            var pc = G.Pc(me);
            if (G.Money(pc) < 1000) { pc.GetPlayerControllerEmployment().UpdateMoney(2000); yield return Wait(1f); }
            _m0 = G.Money(pc); _l0 = _log.Count;
            Check("CM-30 client: this client has no Cheats Menu", !Cm.Present);
        }

        private IEnumerator CCm30Post(ModPlayer me, string arg)
        {
            var pc = G.Pc(me);
            yield return Wait(2f);
            Check("CM-30 client: the host's charge of 500 took the money (no Cheats Menu here to refuse it)", G.Money(pc) == _m0 - int.Parse(arg), $"{_m0} -> {G.Money(pc)}");
            Check("CM-30 client: no errors in the log", ErrorsSince(_l0).Count == 0, string.Join(" | ", ErrorsSince(_l0).Take(2).ToArray()));
        }

        private int _c31;
        private IEnumerator CCm31(string arg)
        {
            if (arg == "mark") { _c31 = _log.Count; yield break; }
            yield return Wait(1f);
            Check("CM-31 client: no errors and no warnings from the host's traffic", Since(_c31).All(l => !IsError(l) && !l.StartsWith("[Warning")), string.Join(" | ", Since(_c31).Where(l => IsError(l) || l.StartsWith("[Warning")).Take(3).ToArray()));
        }

        // ---- CM-40 (D) and CM-41 (E) ----

        private IEnumerator CCm40(ModPlayer me)
        {
            yield return Wait(2f);
            Check("CM-40 client: the world values are the defaults and loaded here", Cm.Loaded && !Cm.Activated && Cm.Bits().All(c => c == '0'), $"loaded {Cm.Loaded}, activated {Cm.Activated}, on {Cm.Bits()}");
            yield return MenuRows(me);
            Check("CM-40 client: the Mods menu doesn't list Cheats (the host hasn't got it) and says \"No mods are on in this world\"", _rows.Contains("No mods are on in this world"), string.Join(" | ", _rows));
            int s0 = Cm.Shown.Count; int l0 = _log.Count;
            Cm.RequestCoords(me, NearSpots[0]);
            yield return Wait(2f);
            Check("CM-40 client: a teleport request goes nowhere, quietly (no notice, no error, no move)", Cm.Shown.Count == s0 && ErrorsSince(l0).Count == 0 && G.Flat(G.Pos(me), NearSpots[0]) > 20f, $"{Texts(ShownSince(s0))}; at {G.Show(G.Pos(me))}");
            int l1 = _log.Count;
            Cmd("tp 100 0 100");
            yield return Wait(1f);
            Check("CM-40 client: `tp` is refused: \"Teleporting isn't allowed in this world.\"", Since(l1).Any(l => l.Contains("Teleporting isn't allowed in this world.")), string.Join(" | ", Since(l1).Take(3).ToArray()));
            Check("CM-40 client: nothing marked this client's world", !Since(0).Any(l => l.Contains("Client mark")));
        }

        private IEnumerator Cm41()
        {
            const string id = "CM-41";
            yield return Wait(5f);
            var me = G.Local(0);
            if (ModWorld.Kind != WorldKind.Island || !ModWorld.IsFreeRoam) { Check($"{id} client: this machine starts on the island in free roam", false, $"{ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}. Nothing else was run."); yield break; }
            Check($"{id} client: the host has no toolkit", Net.HostToolkit == PeerState.Absent, $"{Net.HostToolkit}");
            if (!Cm.Present) { Skip($"{id} client: the mod's checks", "Cheats Menu isn't installed on this machine"); yield break; }
            Check($"{id} client: the world's rules aren't loaded and cheats are off", !Cm.Loaded && !Cm.Activated && Cm.Bits().All(c => c == '0'), $"loaded {Cm.Loaded}, on {Cm.Bits()}");
            yield return MenuRows(me);
            Check($"{id} client: the Mods menu doesn't list Cheats (it's off in this world) and says \"No mods are on in this world\"", _rows.Contains("No mods are on in this world"), string.Join(" | ", _rows));
            int l0 = _log.Count; int s0 = Cm.Shown.Count;
            Cmd("tp 100 0 100");
            yield return Wait(1f);
            Check($"{id} client: `tp` says the cheat rules haven't arrived", Since(l0).Any(l => l.Contains("This world's cheat rules haven't arrived")), string.Join(" | ", Since(l0).Take(3).ToArray()));
            var pc = G.Pc(me); int b0 = G.Money(pc);
            Cmd("money +1000");
            yield return Wait(1f);
            Check($"{id} client: `money +1000` says the host has no toolkit", Since(l0).Any(l => l.Contains("This host doesn't have ModdingToolkit, so cheats are off.")), string.Join(" | ", Since(l0).Take(3).ToArray()));
            Check($"{id} client: no money was added and nothing was marked", G.Money(pc) == b0 && !Since(l0).Any(l => l.Contains("Client mark")), $"{b0} -> {G.Money(pc)}");
            Check($"{id} client: no errors from the mod's own code", !Since(l0).Any(l => IsError(l) && l.Contains("heats")), string.Join(" | ", ErrorsSince(l0).Take(2).ToArray()));
        }
    }
}
