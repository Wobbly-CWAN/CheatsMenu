using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Easy arcade games: one rule, three games. The types are found by name (Easy.FindType) and patched only when they exist:
    /// Space doesn't exist before game 1.0. Their private fields are plain C# in <see cref="Fields"/>, which only a patched game's
    /// code reaches.
    /// - Speedway (Space, host, 1.0+): the first two bullet hits of a game are forgiven (ClientRequestExit, whose only caller is the
    ///   host's bullet hit), and the bike speeds up at a quarter of the rate (0.6 to 0.15 in the scene), so the 40 s run ends near speed 16.
    ///   maxSpeed stays: below the start speed it would flip the bullet-rate formula.
    /// - Worm Boppers (Space, the playing client, 1.0+): five lives. The first four misses of a game are forgiven (OnFailedHit is skipped),
    ///   the fifth runs the game's own code, which ends the game and steps the player off (that call is the cabinet's only exit: it
    ///   locks the interactor, so the exit button doesn't work). Once the score has reached the mission's 25 a miss always runs the
    ///   game's code, so a child who has won isn't kept in. The game speed stays at 1. The count restarts in OnPlayerEntered.
    /// - Plumbers cabinet (ArcadeMachine-Plumbers.dll, local, all versions): the water rises at half speed.
    /// Values that are changed on a scene object are remembered per object and put back when the rule goes off.
    /// </summary>
    internal static class EasyArcade
    {
        private const float SpeedwayAccelerationFactor = 0.25f, PlumbersFactor = 0.5f, WormSpeedCap = 1f;
        private const int SpeedwayLives = 3, WormLives = 5;
        // The target of MissionComponentWormBoppersBeatScore (a private, serialized field of a Space component that is only
        // there while the mission is, so it isn't read): the scene's value is 25.
        private const int WormMissionScore = 25;

        private class State { public Component Instance; public float Original; public int Hits; }
        private static readonly Dictionary<int, State> speedway = new Dictionary<int, State>(), plumbers = new Dictionary<int, State>(), worms = new Dictionary<int, State>();
        private static Func<Component, float> speedwayAcceleration, plumbersSpeed;
        private static Action<Component, float> setSpeedwayAcceleration, setPlumbersSpeed;
        private static bool loggedSpeedway, loggedWorm, loggedPlumbers;

        internal static void Init(Harmony harmony)
        {
            int applied = 0;
            var applyLog = new List<string>();

            // Space (1.0 and later): each game on its own, so one that changed in an update doesn't take the others down.
            var speedwayType = Easy.FindType("Space", "SpeedwayArcadeGame");
            var wormType = Easy.FindType("Space", "WormBoppersArcade");
            if (speedwayType == null && wormType == null)
                Plugin.L.LogInfo("Minigames: this game has no Space (before 1.0), so Speedway and Worm Boppers stay as they are.");
            else
            {
                if (Try("Speedway", () => PatchSpeedway(harmony, speedwayType))) { applied++; applyLog.Add("Speedway"); }
                if (Try("Worm Boppers", () => PatchWorms(harmony, wormType))) { applied++; applyLog.Add("Worm Boppers"); }
            }
            if (Try("Plumbers", () => PatchPlumbers(harmony))) { applied++; applyLog.Add("Plumbers"); }

            if (applied == 0) throw new MissingMemberException("none of the arcade games could be patched");
            Rules.Changed += OnRuleChanged;
            Plugin.L.LogInfo("Minigames: easy arcade patches applied for " + string.Join(", ", applyLog) + ".");
        }

        private static bool Try(string game, Action patch)
        {
            try { patch(); return true; }
            catch (Exception e) { Plugin.L.LogWarning($"Minigames: easy {game} isn't available on this game version ({e.GetType().Name}: {e.Message}); the other games keep working."); return false; }
        }

        private static MethodBase Need(Type t, string name, Type[] args = null)
        {
            if (t == null) throw new MissingMemberException("the game type is missing");
            return (MethodBase)AccessTools.Method(t, name, args) ?? throw new MissingMethodException(t.Name + "." + name);
        }


        // ---- Speedway ----

        private static void PatchSpeedway(Harmony harmony, Type t)
        {
            var exit = Need(t, "ClientRequestExit");
            var entered = Need(t, "OnServerPlayerEntered");
            Fields.TouchSpeedway();   // the field: a build without it fails here
            Hook.Patch(harmony, exit, prefix: new HarmonyMethod(typeof(EasyArcade), nameof(SpeedwayExitPrefix)));
            Hook.Patch(harmony, entered, prefix: new HarmonyMethod(typeof(EasyArcade), nameof(SpeedwayEnteredPrefix)));
            speedwayAcceleration = Fields.SpeedwayAcceleration;
            setSpeedwayAcceleration = Fields.SetSpeedwayAcceleration;
        }

        /// <summary>
        /// The remembered state of one scene object. <paramref name="field"/> is the float to remember (null: none, the table only counts).
        /// A new entry first drops the entries of destroyed objects, so the tables stay as small as the scene is across scene loads,
        /// also while the rule is off (the entered prefixes record every cabinet).
        /// </summary>
        private static State Of(Dictionary<int, State> table, Component c, Func<Component, float> field)
        {
            int id = c.GetInstanceID();
            if (!table.TryGetValue(id, out var s))
            {
                List<int> gone = null;
                foreach (var kv in table) if (!kv.Value.Instance) (gone ?? (gone = new List<int>())).Add(kv.Key);
                if (gone != null) foreach (var g in gone) table.Remove(g);
                table[id] = s = new State { Instance = c, Original = field == null ? 0f : field(c) };   // not changed by us yet: it's the scene's value
            }
            return s;
        }

        /// <summary>A new game: the lives are full again, and the bike's acceleration is the easy one (or the scene's own, with the rule off).</summary>
        private static void SpeedwayEnteredPrefix(Component __instance, PlayerController controller)
        {
            try
            {
                var s = Of(speedway, __instance, speedwayAcceleration);
                s.Hits = 0;
                if (Rules.On(Rule.EasyArcade))
                {
                    float easy = s.Original * SpeedwayAccelerationFactor;
                    setSpeedwayAcceleration(__instance, easy);
                    if (controller && controller.IsLocal()) ClientMark.Note("Cheats Menu's easy arcade games changed Speedway");   // runs on the host in practice, so a client never marks here
                    Easy.Kicked("speedway", $"easy Speedway (acceleration {s.Original:0.##} to {easy:0.##}, {SpeedwayLives} lives)");
                }
                else setSpeedwayAcceleration(__instance, s.Original);
            }
            catch (Exception e)
            {
                if (!loggedSpeedway) { loggedSpeedway = true; Plugin.L.LogError($"Easy Speedway: the entered prefix failed, vanilla game: {e}"); }
            }
        }

        /// <summary>Skips the exit for the first two hits of a game. The bullet is already gone, so the bike just carries on.</summary>
        private static bool SpeedwayExitPrefix(Component __instance)
        {
            try
            {
                if (!Rules.On(Rule.EasyArcade)) return true;
                var s = Of(speedway, __instance, speedwayAcceleration);
                if (++s.Hits >= SpeedwayLives) return true;
                return false;
            }
            catch (Exception e)
            {
                if (!loggedSpeedway) { loggedSpeedway = true; Plugin.L.LogError($"Easy Speedway: the exit prefix failed, vanilla game: {e}"); }
                return true;
            }
        }

        // ---- Worm Boppers ----

        private static void PatchWorms(Harmony harmony, Type t)
        {
            var failed = Need(t, "OnFailedHit");
            var success = Need(t, "OnSuccessHit");
            var entered = Need(t, "OnPlayerEntered");
            Fields.TouchWorms();   // the fields: a build without them fails here
            Hook.Patch(harmony, failed, prefix: new HarmonyMethod(typeof(EasyArcade), nameof(WormFailedPrefix)));
            Hook.Patch(harmony, entered, prefix: new HarmonyMethod(typeof(EasyArcade), nameof(WormEnteredPrefix)));
            Hook.Patch(harmony, success, postfix: new HarmonyMethod(typeof(EasyArcade), nameof(WormSuccessPostfix)));
        }

        /// <summary>A new game on this cabinet: the lives are full again. Entering with the rule on is a use of it (the client mark).</summary>
        private static void WormEnteredPrefix(Component __instance, PlayerController controller)
        {
            try
            {
                Of(worms, __instance, null).Hits = 0;
                if (Rules.On(Rule.EasyArcade) && controller && controller.IsLocal()) ClientMark.Note("Cheats Menu's easy arcade games changed Worm Boppers");
            }
            catch (Exception e)
            {
                if (!loggedWorm) { loggedWorm = true; Plugin.L.LogError($"Easy Worm Boppers: the entered prefix failed: {e}"); }
            }
        }

        /// <summary>Forgives the first four misses of a game. The fifth, or any miss once the score has reached the mission's, is the game's own.</summary>
        private static bool WormFailedPrefix(Component __instance)
        {
            try
            {
                if (!Rules.On(Rule.EasyArcade)) return true;
                if (Fields.WormScore(__instance) >= WormMissionScore) return true;
                var s = Of(worms, __instance, null);
                if (++s.Hits >= WormLives) return true;
                ClientMark.Note("Cheats Menu's easy arcade games forgave a Worm Boppers miss");   // OnFailedHit runs for the player at the cabinet
                Easy.Kicked("worms", $"easy Worm Boppers (the first {WormLives - 1} misses of a game are forgiven, speed stays at 1)");
                return false;
            }
            catch (Exception e)
            {
                if (!loggedWorm) { loggedWorm = true; Plugin.L.LogError($"Easy Worm Boppers: the failed-hit prefix failed, vanilla game: {e}"); }
                return true;
            }
        }

        private static void WormSuccessPostfix(Component __instance)
        {
            try { if (Rules.On(Rule.EasyArcade) && Fields.WormSpeed(__instance) > WormSpeedCap) Fields.SetWormSpeed(__instance, WormSpeedCap); }
            catch (Exception e)
            {
                if (!loggedWorm) { loggedWorm = true; Plugin.L.LogError($"Easy Worm Boppers: the success postfix failed: {e}"); }
            }
        }

        // ---- Plumbers ----

        /// <summary>
        /// Patches PlumbersWater.StartWaterGrowing, which ArcadeMachinePlumbers.PlayGame calls (its only caller) when a game starts.
        /// It carries the water object itself, so the cabinet doesn't have to be found.
        /// </summary>
        private static void PatchPlumbers(Harmony harmony)
        {
            var t = Easy.FindType("ArcadeMachine-Plumbers", "PlumbersWater") ?? throw new MissingMemberException("PlumbersWater");
            var start = Need(t, "StartWaterGrowing", Type.EmptyTypes);
            Fields.TouchPlumbers();   // the field: a build without it fails here
            plumbersSpeed = Fields.PlumbersSpeed;
            setPlumbersSpeed = Fields.SetPlumbersSpeed;
            Hook.Patch(harmony, start, prefix: new HarmonyMethod(typeof(EasyArcade), nameof(PlumbersStartPrefix)));
        }

        private static void PlumbersStartPrefix(Component __instance)
        {
            try
            {
                var s = Of(plumbers, __instance, plumbersSpeed);
                if (Rules.On(Rule.EasyArcade))
                {
                    float easy = s.Original * PlumbersFactor;
                    setPlumbersSpeed(__instance, easy);
                    Easy.Kicked("plumbers", $"easy Plumbers (water speed {s.Original:0.##} to {easy:0.##})");
                }
                else setPlumbersSpeed(__instance, s.Original);
            }
            catch (Exception e)
            {
                if (!loggedPlumbers) { loggedPlumbers = true; Plugin.L.LogError($"Easy Plumbers: the start prefix failed, vanilla game: {e}"); }
            }
        }

        // ---- the rule goes off: put every changed scene value back ----

        private static void OnRuleChanged(Rule rule, bool on)
        {
            if (rule != Rule.EasyArcade || on) return;
            try
            {
                Restore(speedway, setSpeedwayAcceleration);
                Restore(plumbers, setPlumbersSpeed);
            }
            catch (Exception e) { Plugin.L.LogOnce("easy arcade restore", "Easy arcade games: putting the values back failed: " + e); }
        }

        private static void Restore(Dictionary<int, State> table, Action<Component, float> set)
        {
            if (set == null) return;
            var gone = new List<int>();
            foreach (var kv in table)
            {
                if (!kv.Value.Instance) { gone.Add(kv.Key); continue; }
                set(kv.Value.Instance, kv.Value.Original);
            }
            foreach (var id in gone) table.Remove(id);
        }

        /// <summary>
        /// The games' private fields, plain C#. Each method is compiled on first use, so a game without Space (before 1.0) never
        /// compiles the Space ones: their types are found by name first, and nothing calls these unless they were.
        /// </summary>
        private static class Fields
        {
            [MethodImpl(MethodImplOptions.NoInlining)] internal static void TouchSpeedway() => SpeedwayAcceleration(null);
            [MethodImpl(MethodImplOptions.NoInlining)] internal static void TouchWorms() { WormScore(null); WormSpeed(null); }
            [MethodImpl(MethodImplOptions.NoInlining)] internal static void TouchPlumbers() => PlumbersSpeed(null);

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static float SpeedwayAcceleration(Component c) => c != null ? Edition.Cast<SpeedwayArcadeGame>(c).acceleration : 0f;
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void SetSpeedwayAcceleration(Component c, float v) => Edition.Cast<SpeedwayArcadeGame>(c).acceleration = v;

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static int WormScore(Component c) => c != null ? Edition.Cast<WormBoppersArcade>(c).score : 0;
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static float WormSpeed(Component c) => c != null ? Edition.Cast<WormBoppersArcade>(c).gameSpeed : 0f;
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void SetWormSpeed(Component c, float v) => Edition.Cast<WormBoppersArcade>(c).gameSpeed = v;

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static float PlumbersSpeed(Component c) => c != null ? Edition.Cast<PlumbersWater>(c).waterGrowingSpeed : 0f;
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal static void SetPlumbersSpeed(Component c, float v) => Edition.Cast<PlumbersWater>(c).waterGrowingSpeed = v;
        }
    }
}
