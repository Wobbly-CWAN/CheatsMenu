using System;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>
    /// No water death: resets the private bDrowning before SimulateWater, so its 3 s timer restarts every call and never completes.
    /// A player who sinks stays on the sea floor; there is no lift back to the surface.
    /// </summary>
    internal static class Water
    {
        private static bool logged;

        internal static void Init(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(PlayerCharacterMovement), "SimulateWater", Type.EmptyTypes) ?? throw new MissingMethodException("PlayerCharacterMovement.SimulateWater()"),
                prefix: new HarmonyMethod(typeof(Water), nameof(Prefix)));
        }

        private static void Prefix(ref bool ___bDrowning)
        {
            try { if (Rules.On(Rule.NoWaterDeath)) ___bDrowning = false; }
            catch (Exception e)
            {
                if (!logged) { logged = true; Plugin.L.LogError($"Water: prefix failed: {e}"); }
            }
        }
    }
}
