using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

namespace CheatsMenu
{
    /// <summary>
    /// No job time limits. While the rule is on, an expired timer entry whose job would fail stays (at 0, not removed); one
    /// whose onTimerFinishedShouldJobSuccess passes still completes. When the rule turns off, the stuck entries restart with a
    /// full timer. The countdown is hidden on every modded machine while the rule is on. Quiz Master has its own timer and is untouched.
    /// </summary>
    internal static class Timers
    {
        private static bool loggedUpdate, loggedShow, loggedChange, loggedDone;

        internal static void Init(Harmony harmony)
        {
            var timer = typeof(JobMissionTimer);
            // The private fields and the entry's methods, plain C# in their own methods: a build without them fails here.
            Touch(null);

            Hook.Patch(harmony, AccessTools.Method(timer, "OnServerUpdate", Type.EmptyTypes) ?? throw new MissingMethodException("JobMissionTimer.OnServerUpdate()"),
                prefix: new HarmonyMethod(typeof(Timers), nameof(ServerUpdatePrefix)));
            Hook.Patch(harmony, AccessTools.Method(timer, "Show", new[] { typeof(PlayerController) }) ?? throw new MissingMethodException("JobMissionTimer.Show(PlayerController)"),
                prefix: new HarmonyMethod(typeof(Timers), nameof(ShowPrefix)));

            // The client-side end of a job (runs on the player's own machine, from the host's RPC).
            Hook.Patch(harmony, AccessTools.Method(typeof(JobMission), "OnClientJobCompleted", new[] { typeof(PlayerController) }) ?? throw new MissingMethodException("JobMission.OnClientJobCompleted(PlayerController)"),
                postfix: new HarmonyMethod(typeof(Timers), nameof(JobCompletedPostfix)));

            Rules.Changed += OnRuleChanged;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Touch(JobMissionTimer t)
        {
            if (t == null) return;
            _ = t.bRunning; _ = t.playersData; _ = t.jobMission; _ = t.localControllers;
            var d = t.playersData.Count > 0 ? t.playersData[0] : null;
            if (d != null) { _ = d.timeRemaining; d.IsValid(); d.HasRanOutOfTime(); d.GetPlayerController(); }
        }

        /// <summary>A job finished for a local player while jobs have no time limit: on an online client, that's progress in their own world.</summary>
        private static void JobCompletedPostfix(PlayerController playerController)
        {
            try
            {
                if (playerController && playerController.IsLocal() && Rules.On(Rule.NoTimeLimits))
                    ClientMark.Note("a job finished with Cheats Menu's no time limits");
            }
            catch (Exception e)
            {
                if (!loggedDone) { loggedDone = true; Plugin.L.LogError($"Timers: the job-completed postfix failed: {e}"); }
            }
        }

        /// <summary>Replaces the vanilla loop while the rule is on (JobMissionComponent.OnServerUpdate, the base, is empty).</summary>
        private static bool ServerUpdatePrefix(JobMissionTimer __instance)
        {
            try
            {
                if (!Rules.On(Rule.NoTimeLimits)) return true;
                ServerUpdate(__instance);
                return false;
            }
            catch (Exception e)
            {
                if (!loggedUpdate) { loggedUpdate = true; Plugin.L.LogError($"Timers: OnServerUpdate prefix failed, vanilla runs: {e}"); }
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ServerUpdate(JobMissionTimer timer)
        {
            if (!timer.bRunning) return;
            var list = timer.playersData;
            var mission = timer.jobMission;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var d = list[i];
                if (!d.IsValid()) { list.RemoveAt(i); continue; }
                if (!d.HasRanOutOfTime()) continue;
                if (!mission) { list.RemoveAt(i); continue; }
                var pc = d.GetPlayerController();
                var ok = timer.onTimerFinishedShouldJobSuccess;
                if (ok != null && ok.Invoke(pc))
                {
                    list.RemoveAt(i);
                    mission.ServerJobCompleted(pc);
                }
                // else: the job would fail on time, so the entry stays.
            }
        }

        private static bool ShowPrefix()
        {
            try { return !Rules.On(Rule.NoTimeLimits); }
            catch (Exception e)
            {
                if (!loggedShow) { loggedShow = true; Plugin.L.LogError($"Timers: Show prefix failed: {e}"); }
                return true;
            }
        }

        private static void OnRuleChanged(Rule rule, bool on)
        {
            if (rule != Rule.NoTimeLimits) return;
            try
            {
                foreach (var timer in UnityEngine.Object.FindObjectsOfType<JobMissionTimer>()) Changed(timer, on);
            }
            catch (Exception e)
            {
                if (!loggedChange) { loggedChange = true; Plugin.L.LogError($"Timers: handling the rule change failed: {e}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Changed(JobMissionTimer timer, bool on)
        {
            var locals = new List<PlayerController>();
            var src = timer.localControllers;
            for (int i = 0; i < src.Count; i++) locals.Add(src[i]);
            if (on)
            {
                foreach (var pc in locals) if (pc) timer.Hide(pc);
                return;
            }
            // Off: show the countdown again, and restart the entries that were kept at 0 with a full timer.
            if (!timer.bRunning) return;
            foreach (var pc in locals) if (pc) timer.Show(pc);
            ulong seconds = timer.GetJobTimerInSeconds();
            if (seconds == 0) return;
            ulong now = HawkNetworkManager.DefaultInstance.GetTimestep();
            var list = timer.playersData;
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (!d.IsValid() || !d.HasRanOutOfTime()) continue;
                d.timeRemaining = seconds * 1000UL;   // the entry's Update() skips itself while this is 0
                timer.SetStartTimestep(d.GetPlayerController(), now);   // also tells a remote player's client
            }
        }
    }
}
