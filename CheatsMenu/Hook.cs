using System.Reflection;
using HarmonyLib;

namespace CheatsMenu
{
    /// <summary>Every Harmony patch on a game method goes through here, so each target is checked for the edition first.</summary>
    internal static class Hook
    {
        /// <summary>
        /// Harmony.Patch, after <see cref="Edition.NeedBody"/>: on Game Pass a method whose native body is empty can't be
        /// patched, and this throws, so the feature that wanted it is off (its patch group catches it).
        /// </summary>
        internal static MethodInfo Patch(Harmony harmony, MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null,
            HarmonyMethod finalizer = null)
        {
            Edition.NeedBody(original);
            return harmony.Patch(original, prefix: prefix, postfix: postfix, finalizer: finalizer);
        }
    }
}
