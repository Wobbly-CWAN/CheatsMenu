using System;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>No knockout: skips RagdollController.Knockout() (server side). The voluntary ragdoll and death are separate paths.</summary>
    internal static class Knockout
    {
        private static bool logged;

        internal static void Init(Harmony harmony)
        {
            Hook.Patch(harmony, AccessTools.Method(typeof(RagdollController), "Knockout", Type.EmptyTypes) ?? throw new MissingMethodException("RagdollController.Knockout()"),
                prefix: new HarmonyMethod(typeof(Knockout), nameof(Prefix)));
        }

        private static bool Prefix()
        {
            try { return !Rules.On(Rule.NoKnockout); }
            catch (Exception e)
            {
                if (!logged) { logged = true; Plugin.L.LogError($"Knockout: prefix failed: {e}"); }
                return true;
            }
        }
    }
}
