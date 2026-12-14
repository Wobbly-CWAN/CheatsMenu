using System;
using System.Linq;
using System.Reflection;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>Small helpers shared by the easy mini-game features.</summary>
    internal static class Easy
    {
        private static bool hooked;

        /// <summary>
        /// Logs <paramref name="what"/> once per game session ("Minigames: easy fish ..."), so a patch that runs every frame doesn't spam.
        /// A new session (the toolkit's Net.SessionChanged) logs again.
        /// </summary>
        internal static void Kicked(string key, string what)
        {
            if (!hooked)
            {
                hooked = true;
                Net.SessionChanged += () => { foreach (var k in Keys) Plugin.L.ResetOnce("minigames " + k); };
            }
            Plugin.L.LogOnce("minigames " + key, "Minigames: " + what, BepInEx.Logging.LogLevel.Info);
        }

        private static readonly string[] Keys = { "fish", "disco", "speedway", "worms", "plumbers" };

        /// <summary>
        /// A type from a game assembly that may not exist on this game version (Space before 1.0), found by name so nothing in this
        /// mod references it at compile time. Null when the assembly or the type is missing.
        /// </summary>
        internal static Type FindType(string assembly, string typeName)
        {
            try
            {
                Assembly asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assembly);
                if (asm == null) asm = Assembly.Load(assembly);
                return asm?.GetType(typeName, false);
            }
            catch (Exception) { return null; }
        }
    }
}
