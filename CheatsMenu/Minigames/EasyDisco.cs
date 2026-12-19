using System;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>
    /// Easy disco job, on the host (the job runs there): a negative success interval (a wrong or missed step) is halved. The shake
    /// and the "miss" message on the player's screen stay, so a wrong move is still visible. Right steps count as before.
    /// </summary>
    internal static class EasyDisco
    {
        private static bool logged, loggedDone;

        internal static void Init(Harmony harmony)
        {
            Hook.Patch(harmony, AccessTools.Method(typeof(DiscoJobMission), "ServerUpdateSuccessInterval", new[] { typeof(float) }) ?? throw new MissingMethodException("DiscoJobMission.ServerUpdateSuccessInterval(float)"),
                prefix: new HarmonyMethod(typeof(EasyDisco), nameof(IntervalPrefix)));
            // The client-side end of a job: on an online client a finished disco job is progress in their own world.
            Hook.Patch(harmony, AccessTools.Method(typeof(JobMission), "OnClientJobCompleted", new[] { typeof(PlayerController) }) ?? throw new MissingMethodException("JobMission.OnClientJobCompleted(PlayerController)"),
                postfix: new HarmonyMethod(typeof(EasyDisco), nameof(JobCompletedPostfix)));
            Plugin.L.LogInfo("Minigames: easy disco job patch applied (ServerUpdateSuccessInterval, OnClientJobCompleted).");
        }

        private static void JobCompletedPostfix(JobMission __instance, PlayerController playerController)
        {
            try
            {
                if (__instance is DiscoJobMission && playerController && playerController.IsLocal() && Rules.On(Rule.EasyDisco))
                    ClientMark.Note("a job finished with Cheats Menu's easy disco job");
            }
            catch (Exception e)
            {
                if (!loggedDone) { loggedDone = true; Plugin.L.LogError($"Easy disco: the job-completed postfix failed: {e}"); }
            }
        }

        private static void IntervalPrefix(ref float interval)
        {
            try
            {
                if (interval >= 0f || !Rules.On(Rule.EasyDisco)) return;
                interval *= 0.5f;
                Easy.Kicked("disco", "easy disco job (wrong steps cost half)");
            }
            catch (Exception e)
            {
                if (!logged) { logged = true; Plugin.L.LogError($"Easy disco: the interval prefix failed, vanilla job: {e}"); }
            }
        }
    }
}
