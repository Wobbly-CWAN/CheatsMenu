// Host side of CM-01 to CM-09 and CM-24 (pairing A, and the parts F and G reuse). Each case does the host's part, has the client act or
// assert with Step, and checks what the plan puts on the host.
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
        // ---- CM-01 late join: rules ----

        private IEnumerator Cm01()
        {
            string forAll = "For everyone: " + string.Join(", ", Cm.ForEveryone.Where(Cm.On).Select(Cm.RuleName).ToArray());
            if (Cm.ForEveryone.All(r => !Cm.On(r))) forAll = "For everyone: no rules on";
            yield return Step("cm01", Cm.Bits() + "|" + forAll, 90f);
        }

        // ---- CM-14 late join: everything that isn't a rule ----

        private IEnumerator Cm14()
        {
            var me = HostMe;
            float deg = G.TimeOfDay;
            yield return Step("cm14", string.Join("|", me.NetworkId.ToString(), G.N(G.Move(me) ? G.Move(me).GetSpeedMultiplier() : _lateSpeed), _lateWeather.ToString(), _lateIds, G.N(deg)), 90f);
        }

        // ---- CM-02 live rule changes ----

        private IEnumerator Cm02()
        {
            // The change is made while the step runs, so the client's clock starts when the value does.
            bool done = false;
            yield return Step("cm02", "Teleport|0", 30f, () => { if (done) return; done = true; SetRule("Teleport", false); });
            done = false;
            yield return Step("cm02", "Teleport|1", 30f, () => { if (done) return; done = true; SetRule("Teleport", true); });
            done = false;
            yield return Step("cm02", "activation|0", 30f, () => { if (done) return; done = true; SetActive(false); });
            done = false;
            yield return Step("cm02", "activation|1", 30f, () => { if (done) return; done = true; SetActive(true); });
            yield return Step("sync", "CM-02|" + Cm.Bits(), 30f);
        }

        // ---- CM-03 client teleport by coordinates ----

        private IEnumerator Cm03()
        {
            var cli = Cli(); var target = Near(G.Pos(cli));
            var host0 = G.Pos(HostMe);
            int sent0 = Cm.Sent.Count, shown0 = Cm.Shown.Count, log0 = _log.Count;
            Forget("cm03-pos");
            yield return Step("cm03", G.V(target), 90f);
            var at = G.Pos(cli);
            Check("CM-03 host: the client's character moved to within 7.5 m of the target (x/z)", G.Flat(at, target) <= 7.5f, $"{G.Show(at)} vs {G.Show(target)}");
            yield return Hear("cm03-pos", 8f);
            string said = Heard("cm03-pos");
            Vector3 theirs = said != null ? G.PV(said) : Vector3.zero;
            Check("CM-03 host: the host's view of the client's position is within 3 m (x/z) of where the client says it is", said != null && G.Flat(at, theirs) <= 3f,
                $"host sees {G.Show(at)}, client says {(said != null ? G.Show(theirs) : "nothing")}");
            Check("CM-03 host: the host's own player didn't move", G.Flat(G.Pos(HostMe), host0) < 2f, $"{G.Show(host0)} -> {G.Show(G.Pos(HostMe))}");
            var toClient = Cm.Sent.Skip(sent0).Where(n => n.Id == cli.NetworkId).Select(n => n.Text).ToList();
            Check("CM-03 host: exactly one \"Teleported.\" was sent to that player", toClient.Count(t => t == "Teleported.") == 1, string.Join(" | ", toClient));
            Check("CM-03 host: nothing was shown on the host's own screen", Cm.Shown.Count == shown0 && !G.Feed(G.Pc(HostMe)).Any(t => t.Contains("Teleported")),
                $"{Cm.Shown.Count - shown0} notices shown, feed [{string.Join(" | ", G.Feed(G.Pc(HostMe)))}]");
        }

        // ---- CM-04 client teleport to its map marker ----

        private IEnumerator Cm04()
        {
            var cli = Cli(); var target = NearSpots[1];
            if (G.Flat(G.Pos(cli), target) < 40f) target = NearSpots[2];
            yield return Step("cm04-mark", G.V(target), 60f);
            Vector3 m = default;
            yield return Expect("CM-04 host: Teleport.Markers holds the client's controller with that x/z before the request lands",
                () => Cm.Marker(CliPc(), out m) && G.Flat(m, target) < 1f, 8f, () => $"marker {G.Show(m)}, wanted {G.Show(target)}");
            int sent0 = Cm.Sent.Count;
            yield return Step("cm04-go", G.V(target), 90f);
            var at = G.Pos(cli);
            Check("CM-04 host: the client ended within 7.5 m of the marker", G.Flat(at, target) <= 7.5f, $"{G.Show(at)} vs {G.Show(target)}");
            Check("CM-04 host: one \"Teleported.\" was sent to the client", Cm.Sent.Skip(sent0).Count(n => n.Id == cli.NetworkId && n.Text == "Teleported.") == 1);
        }

        // ---- CM-26 teleport right after moving the marker ----

        private IEnumerator Cm26()
        {
            var cli = Cli();
            var a = NearSpots[0]; var b = NearSpots[1] + new Vector3(60f, 0f, 0f);   // 120 m apart: the two landings can't be mixed up
            yield return Step("cm04-mark", G.V(a), 60f);
            yield return Step("cm26", G.V(a) + "|" + G.V(b), 120f);
            var at = G.Pos(cli);
            Check("CM-26 host: the client is not at the old marker (it landed at the new one, or was told to put a marker first)", G.Flat(at, a) > 20f || G.Flat(at, b) <= 7.5f,
                $"{G.Show(at)}; old {G.Show(a)}, new {G.Show(b)}");
        }

        // ---- CM-05 refusals reach only the asker ----

        private IEnumerator Cm05()
        {
            var cli = Cli(); var target = Near(G.Pos(cli));
            int shown0 = Cm.Shown.Count;

            // Teleport off: the host refuses with a notice for the asker only.
            SetRule("Teleport", false);
            yield return Wait(0.8f);
            yield return Step("sync", "CM-05|" + Cm.Bits(), 30f);
            var before = G.Pos(cli); int sent0 = Cm.Sent.Count;
            yield return Step("cm05", "tp|" + G.V(target), 30f);
            Check("CM-05 host: the teleport refusal went to the client only, and the client didn't move",
                Cm.Sent.Skip(sent0).Count(n => n.Id == cli.NetworkId && n.Text == "Teleporting isn't allowed in this world.") == 1 && G.Flat(G.Pos(cli), before) < 5f,
                string.Join(" | ", Cm.Sent.Skip(sent0).Select(n => n.Id + ": " + n.Text).ToArray()));
            SetRule("Teleport", true);

            // Time off.
            SetRule("TimeOfDay", false);
            yield return Wait(0.8f);
            yield return Step("sync", "CM-05|" + Cm.Bits(), 30f);
            float t0 = G.TimeOfDay; sent0 = Cm.Sent.Count;
            yield return Step("cm05", "time|12", 30f);
            Check("CM-05 host: the time refusal went to the client only, and the time wasn't set to 12:00",
                Cm.Sent.Skip(sent0).Count(n => n.Id == cli.NetworkId && n.Text == "Changing the time isn't allowed in this world.") == 1 && G.Angle(G.TimeOfDay, 90f) > 5f,
                $"time {G.TimeOfDay:F1} deg (was {t0:F1})");
            SetRule("TimeOfDay", true);

            // Weather off.
            SetRule("Weather", false);
            yield return Wait(0.8f);
            yield return Step("sync", "CM-05|" + Cm.Bits(), 30f);
            int w0 = G.WeatherIndex(); sent0 = Cm.Sent.Count;
            yield return Step("cm05", "weather|" + ((w0 + 1) % Math.Max(1, G.WeatherCount)), 30f);
            Check("CM-05 host: the weather refusal went to the client only, and the weather didn't change",
                Cm.Sent.Skip(sent0).Count(n => n.Id == cli.NetworkId && n.Text == "Changing the weather isn't allowed in this world.") == 1 && G.WeatherIndex() == w0,
                $"weather {w0} -> {G.WeatherIndex()}");
            SetRule("Weather", true);

            // Two teleport requests in one frame: the second is told to wait, and runs nothing.
            yield return Wait(0.8f);
            yield return Step("sync", "CM-05|" + Cm.Bits(), 30f);
            sent0 = Cm.Sent.Count;
            yield return Step("cm05", "busy|" + G.V(target), 60f);
            var toClient = Cm.Sent.Skip(sent0).Where(n => n.Id == cli.NetworkId).Select(n => n.Text).ToList();
            Check("CM-05 host: of two teleport requests in one frame the second got \"Wait, you are still teleporting.\" and only one teleport ran",
                toClient.Count(t => t == "Wait, you are still teleporting.") == 1 && toClient.Count(t => t == "Teleported.") == 1, string.Join(" | ", toClient));
            var refusals = new[] { "Teleporting isn't allowed in this world.", "Changing the time isn't allowed in this world.", "Changing the weather isn't allowed in this world.", "Wait, you are still teleporting." };
            var onHost = Cm.Shown.Skip(shown0).Where(n => refusals.Contains(n.Text)).ToList();
            Check("CM-05 host: none of those refusals was shown on the host's own screen", onHost.Count == 0 && !G.Feed(G.Pc(HostMe)).Any(t => refusals.Contains(t)),
                $"{onHost.Count} shown, feed [{string.Join(" | ", G.Feed(G.Pc(HostMe)))}]");
        }

        // ---- CM-06 a forged player id is ignored ----

        private IEnumerator Cm06()
        {
            var host = HostMe; var p0 = G.Pos(host);
            float t0 = G.TimeOfDay; int d0 = G.Day;
            int sent0 = Cm.Sent.Count, log0 = _log.Count;
            yield return Step("cm06", G.V(Near(p0)), 60f);
            yield return Wait(1f);
            Check("CM-06 host: the host's player didn't move", G.Flat(G.Pos(host), p0) < 2f, $"{G.Show(p0)} -> {G.Show(G.Pos(host))}");
            Check("CM-06 host: the time is unchanged", G.Angle(G.TimeOfDay, t0) < 3f && G.Day == d0, $"{t0:F1} deg day {d0} -> {G.TimeOfDay:F1} deg day {G.Day}");
            Check("CM-06 host: no notice was sent to anyone", Cm.Sent.Count == sent0, string.Join(" | ", Cm.Sent.Skip(sent0).Select(n => n.Id + ": " + n.Text).ToArray()));
            var errs = ErrorsSince(log0);
            Check("CM-06 host: no error or exception in the log", errs.Count == 0, string.Join(" | ", errs.Take(3).ToArray()));
        }

        // ---- CM-07 time of day from the client ----

        private IEnumerator Cm07()
        {
            // Noon first, so 22:00 is later (same day) and 08:00 is earlier (the next day).
            DayNightCycle.Instance.SetTimeOfDay(90f);
            yield return Wait(1.5f);
            int d0 = G.Day;
            yield return Step("cm07-req", "22", 30f);
            yield return Expect("CM-07 host: after 22:00 the time of day is 240 degrees (within 3), same day", () => G.Angle(G.TimeOfDay, 240f) < 3f && G.Day == d0, 8f, () => $"{G.TimeOfDay:F1} deg, day {G.Day} (was {d0})");
            yield return Step("cm07-verify", string.Join("|", G.N(G.TimeOfDay), G.Day.ToString(), "22"), 30f);
            yield return Step("cm07-req", "8", 30f);
            yield return Expect("CM-07 host: after 08:00 the time of day is 30 degrees (within 3) and the day number is one more", () => G.Angle(G.TimeOfDay, 30f) < 3f && G.Day == d0 + 1, 8f, () => $"{G.TimeOfDay:F1} deg, day {G.Day} (was {d0})");
            yield return Step("cm07-verify", string.Join("|", G.N(G.TimeOfDay), G.Day.ToString(), "8"), 30f);
        }

        // ---- CM-08 weather from the client ----

        private IEnumerator Cm08()
        {
            int n = G.WeatherCount;
            if (n < 2) { Skip("CM-08 weather from the client", $"{n} weather(s) on this world"); yield break; }
            int idx = (G.WeatherIndex() + 1) % n;
            yield return Step("cm08-req", idx.ToString(), 30f);
            yield return Expect("CM-08 host: the current weather is the requested one", () => G.WeatherIndex() == idx, 8f, () => $"index {G.WeatherIndex()}, wanted {idx}");
            yield return Step("cm08-verify", idx.ToString(), 30f);
        }

        // ---- CM-09 noclip, speed and jump from the client ----

        private IEnumerator Cm09()
        {
            var cli = Cli();
            yield return Step("cm09-set", "", 60f);
            yield return Expect("CM-09 host: the client's character has noclip on, speed 2.0 and jump 1.5",
                () => { var m = G.Move(cli); return m && m.IsNoClipEnabled() && Mathf.Abs(m.GetSpeedMultiplier() - 2f) < 0.01f && Mathf.Abs(m.GetJumpMultiplier() - 1.5f) < 0.01f; }, 8f,
                () => { var m = G.Move(cli); return m ? $"noclip {m.IsNoClipEnabled()}, speed {m.GetSpeedMultiplier()}, jump {m.GetJumpMultiplier()}" : "no character"; });
            yield return Step("cm09-five", "", 60f);
            yield return Expect("CM-09 host: after the request for speed 5 the client's speed is 3.0 (clamped)", () => { var m = G.Move(cli); return m && Mathf.Abs(m.GetSpeedMultiplier() - 3f) < 0.01f; }, 8f,
                () => { var m = G.Move(cli); return m ? $"speed {m.GetSpeedMultiplier()}" : "no character"; });
            yield return Step("cm09-shown", "", 60f);

            // The host turns the rule off while the client waits for it.
            bool done = false;
            yield return Step("cm09-off", "", 30f, () => { if (done) return; done = true; SetRule("SpeedBoost", false); });
            yield return Expect("CM-09 host: with SpeedBoost off the client's speed is 1.0", () => { var m = G.Move(cli); return m && Mathf.Abs(m.GetSpeedMultiplier() - 1f) < 0.01f; }, 5f,
                () => { var m = G.Move(cli); return m ? $"speed {m.GetSpeedMultiplier()}" : "no character"; });
            bool kept = Cm.Chosen(cli, out float cs, out _) && Mathf.Abs(cs - 1f) > 0.01f;
            Check("CM-09 host: the stored speed boost for the client is dropped", !kept, kept ? $"still stored: speed {cs}" : "");
            // Put it back for the next cases: rule on, noclip off (switching the rule resets it).
            SetRule("Noclip", false); yield return Wait(0.5f); SetRule("Noclip", true); SetRule("SpeedBoost", true);
            yield return Wait(0.8f);
        }

        // ---- CM-24 rapid boost steps (S-CM2) ----

        private IEnumerator Cm24()
        {
            var cli = Cli();
            yield return Step("cm24", "reset", 60f);
            Forget("cm24-fast"); Forget("cm24-slow");
            yield return Step("cm24", "fast", 60f);
            yield return Hear("cm24-fast", 8f);
            float fast = G.Move(cli) ? G.Move(cli).GetSpeedMultiplier() : -1f;
            Check("CM-24 host: five speed steps of +0.5 in five frames end at 3.0 on the host (no overshoot, no stall below)", Mathf.Abs(fast - 3f) < 0.01f, $"host speed {fast}, client's last shown {Heard("cm24-fast")}");
            yield return Step("cm24", "reset", 60f);
            yield return Step("cm24", "slow", 60f);
            yield return Hear("cm24-slow", 8f);
            float slow = G.Move(cli) ? G.Move(cli).GetSpeedMultiplier() : -1f;
            float shown = Heard("cm24-slow") != null ? G.PF(Heard("cm24-slow")) : -99f;
            Check("CM-24 host: five steps 300 ms apart end where the client's last shown value says", Mathf.Abs(slow - shown) < 0.01f, $"host speed {slow}, client's last shown {shown}");
            yield return Step("cm24", "reset", 60f);
        }
    }
}
