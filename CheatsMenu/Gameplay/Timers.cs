using System;
using System.Collections;
using System.Reflection;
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
        // JobMissionTimerPlayerData is internal to Game.dll, so it is only ever held as object here.
        private static FieldInfo playersData, remaining, jobMissionField, localControllers, runningField;
        private static MethodInfo hasRanOut, isValid, getController;
        private static bool loggedUpdate, loggedShow, loggedChange, loggedDone;

        internal static void Init(Harmony harmony)
        {
            var timer = typeof(JobMissionTimer);
            var dataType = timer.Assembly.GetType("JobMissionTimerPlayerData") ?? throw new MissingMemberException("JobMissionTimerPlayerData");
            playersData = AccessTools.Field(timer, "playersData") ?? throw new MissingFieldException("JobMissionTimer.playersData");
            runningField = AccessTools.Field(timer, "bRunning") ?? throw new MissingFieldException("JobMissionTimer.bRunning");
            jobMissionField = AccessTools.Field(typeof(JobMissionComponent), "jobMission") ?? throw new MissingFieldException("JobMissionComponent.jobMission");
            localControllers = AccessTools.Field(typeof(JobMissionComponent), "localControllers") ?? throw new MissingFieldException("JobMissionComponent.localControllers");
            remaining = AccessTools.Field(dataType, "timeRemaining") ?? throw new MissingFieldException("JobMissionTimerPlayerData.timeRemaining");
            hasRanOut = AccessTools.Method(dataType, "HasRanOutOfTime") ?? throw new MissingMethodException("JobMissionTimerPlayerData.HasRanOutOfTime");
            isValid = AccessTools.Method(dataType, "IsValid") ?? throw new MissingMethodException("JobMissionTimerPlayerData.IsValid");
            getController = AccessTools.Method(dataType, "GetPlayerController") ?? throw new MissingMethodException("JobMissionTimerPlayerData.GetPlayerController");

            harmony.Patch(AccessTools.Method(timer, "OnServerUpdate", Type.EmptyTypes) ?? throw new MissingMethodException("JobMissionTimer.OnServerUpdate()"),
                prefix: new HarmonyMethod(typeof(Timers), nameof(ServerUpdatePrefix)));
            harmony.Patch(AccessTools.Method(timer, "Show", new[] { typeof(PlayerController) }) ?? throw new MissingMethodException("JobMissionTimer.Show(PlayerController)"),
                prefix: new HarmonyMethod(typeof(Timers), nameof(ShowPrefix)));

            // The client-side end of a job (runs on the player's own machine, from the host's RPC).
            harmony.Patch(AccessTools.Method(typeof(JobMission), "OnClientJobCompleted", new[] { typeof(PlayerController) }) ?? throw new MissingMethodException("JobMission.OnClientJobCompleted(PlayerController)"),
                postfix: new HarmonyMethod(typeof(Timers), nameof(JobCompletedPostfix)));

            Rules.Changed += OnRuleChanged;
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
        private static bool ServerUpdatePrefix(JobMissionTimer __instance, bool ___bRunning)
        {
            try
            {
                if (!Rules.On(Rule.NoTimeLimits)) return true;
                if (!___bRunning) return false;
                var list = (IList)playersData.GetValue(__instance);
                var mission = (JobMission)jobMissionField.GetValue(__instance);
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var d = list[i];
                    if (!(bool)isValid.Invoke(d, null)) { list.RemoveAt(i); continue; }
                    if (!(bool)hasRanOut.Invoke(d, null)) continue;
                    if (!mission) { list.RemoveAt(i); continue; }
                    var pc = (PlayerController)getController.Invoke(d, null);
                    var ok = __instance.onTimerFinishedShouldJobSuccess;
                    if (ok != null && ok(pc))
                    {
                        list.RemoveAt(i);
                        mission.ServerJobCompleted(pc);
                    }
                    // else: the job would fail on time, so the entry stays.
                }
                return false;
            }
            catch (Exception e)
            {
                if (!loggedUpdate) { loggedUpdate = true; Plugin.L.LogError($"Timers: OnServerUpdate prefix failed, vanilla runs: {e}"); }
                return true;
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
                foreach (var timer in UnityEngine.Object.FindObjectsOfType<JobMissionTimer>())
                {
                    var locals = (System.Collections.Generic.List<PlayerController>)localControllers.GetValue(timer);
                    if (on)
                    {
                        foreach (var pc in locals.ToArray()) if (pc) timer.Hide(pc);
                        continue;
                    }
                    // Off: show the countdown again, and restart the entries that were kept at 0 with a full timer.
                    if (!(bool)runningField.GetValue(timer)) continue;
                    foreach (var pc in locals.ToArray()) if (pc) timer.Show(pc);
                    ulong seconds = timer.GetJobTimerInSeconds();
                    if (seconds == 0) continue;
                    ulong now = HawkNetworkManager.DefaultInstance.GetTimestep();
                    var list = (IList)playersData.GetValue(timer);
                    foreach (var d in list)
                    {
                        if (!(bool)isValid.Invoke(d, null) || !(bool)hasRanOut.Invoke(d, null)) continue;
                        remaining.SetValue(d, seconds * 1000UL);   // the entry's Update() skips itself while this is 0
                        timer.SetStartTimestep((PlayerController)getController.Invoke(d, null), now);   // also tells a remote player's client
                    }
                }
            }
            catch (Exception e)
            {
                if (!loggedChange) { loggedChange = true; Plugin.L.LogError($"Timers: handling the rule change failed: {e}"); }
            }
        }
    }
}
