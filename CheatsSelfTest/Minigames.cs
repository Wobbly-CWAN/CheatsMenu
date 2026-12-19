// Easy mini-games checks (ST_MINIGAMES=1 -> config key Minigames). Nothing here writes to the save: the rules are per-world config like
// in every other check, the fish and the disco floor are only poked in memory, and the Plumbers water is a throwaway object.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace CheatsSelfTest
{
    public partial class SelfTest
    {
        private static readonly List<float> DiscoSeen = new List<float>();

        // Runs after the mod's own prefix (Priority.Last) and records what it was left with; false keeps the real method from running
        // (it divides by the number of dancers, and a positive step sends RPCs).
        private static bool DiscoProbe(float interval) { DiscoSeen.Add(interval); return false; }

        private static Type FindGameType(string assembly, string type)
        {
            try
            {
                var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assembly) ?? Assembly.Load(assembly);
                return asm?.GetType(type, false);
            }
            catch (Exception) { return null; }
        }

        private static bool PatchedByMod(MethodBase m)
        {
            var info = m == null ? null : Harmony.GetPatchInfo(m);
            if (info == null) return false;
            // The mod's patch groups use Harmony ids "<GUID>.<group>"; the patch method's own assembly is the id-independent proof.
            return info.Prefixes.Concat(info.Postfixes).Any(p => (p.owner != null && p.owner.StartsWith(ModGuid)) || p.PatchMethod?.DeclaringType?.Assembly.GetName().Name == "CheatsMenu");
        }

        private IEnumerator MinigameChecks()
        {
            _wc.Activation.Value = true;
            yield return Settle();
            RulesAllOff();
            yield return Settle();

            // ---- 1. each patch is applied (Harmony's own report) ----
            var targets = new List<KeyValuePair<string, MethodBase>>
            {
                new KeyValuePair<string, MethodBase>("FishingRod.OnCatchableReady", AccessTools.Method(typeof(FishingRod), "OnCatchableReady")),
                new KeyValuePair<string, MethodBase>("FishingRod.DriverUpdateCatching", AccessTools.Method(typeof(FishingRod), "DriverUpdateCatching")),
                new KeyValuePair<string, MethodBase>("FishingSystem.UpdateAwaitCatchable", AccessTools.Method(typeof(FishingSystem), "UpdateAwaitCatchable")),
                new KeyValuePair<string, MethodBase>("DiscoJobMission.ServerUpdateSuccessInterval", AccessTools.Method(typeof(DiscoJobMission), "ServerUpdateSuccessInterval")),
            };
            var speedway = FindGameType("Space", "SpeedwayArcadeGame");
            var worms = FindGameType("Space", "WormBoppersArcade");
            var plumbersType = FindGameType("ArcadeMachine-Plumbers", "PlumbersWater");
            if (speedway != null)
            {
                targets.Add(new KeyValuePair<string, MethodBase>("SpeedwayArcadeGame.ClientRequestExit", AccessTools.Method(speedway, "ClientRequestExit")));
                targets.Add(new KeyValuePair<string, MethodBase>("SpeedwayArcadeGame.OnServerPlayerEntered", AccessTools.Method(speedway, "OnServerPlayerEntered")));
            }
            else Skip("minigames: Speedway patches", "this game version has no Space (before 1.0)");
            if (worms != null)
            {
                targets.Add(new KeyValuePair<string, MethodBase>("WormBoppersArcade.OnFailedHit", AccessTools.Method(worms, "OnFailedHit")));
                targets.Add(new KeyValuePair<string, MethodBase>("WormBoppersArcade.OnSuccessHit", AccessTools.Method(worms, "OnSuccessHit")));
                targets.Add(new KeyValuePair<string, MethodBase>("WormBoppersArcade.OnPlayerEntered", AccessTools.Method(worms, "OnPlayerEntered")));
            }
            else Skip("minigames: Worm Boppers patches", "this game version has no Space (before 1.0)");
            if (plumbersType != null) targets.Add(new KeyValuePair<string, MethodBase>("PlumbersWater.StartWaterGrowing", AccessTools.Method(plumbersType, "StartWaterGrowing")));
            else Check("minigames: the Plumbers cabinet's assembly loads", false, "ArcadeMachine-Plumbers.PlumbersWater not found");
            foreach (var t in targets) Check($"minigames: {t.Key} is patched by the mod", PatchedByMod(t.Value));

            // ---- 2. fishing ----
            Rule("EasyFishing", true);
            yield return Settle();
            FishingChecks(true);
            Rule("EasyFishing", false);
            yield return Settle();
            FishingChecks(false);

            // ---- 3. disco ----
            Rule("EasyDisco", true);
            yield return Settle();
            DiscoChecks(true);
            Rule("EasyDisco", false);
            yield return Settle();
            DiscoChecks(false);

            // ---- 4. Plumbers ----
            if (plumbersType != null)
            {
                var go = new GameObject("selftest-plumbers-water");
                Component water = null;
                try { water = Edition.AddComponent(go, plumbersType); } catch (Exception e) { Skip("minigames: Plumbers water speed", "the water component couldn't be made: " + e.Message); }
                if (water != null)
                {
                    float vanilla = PlumbersSpeed(water);
                    Rule("EasyArcade", false);
                    yield return Settle();
                    PlumbersStart(water);
                    Check("minigames: Plumbers, rule off, a game start leaves the speed alone", Mathf.Approximately(PlumbersSpeed(water), vanilla), $"{PlumbersSpeed(water)} (scene value {vanilla})");
                    Rule("EasyArcade", true);
                    yield return Settle();
                    PlumbersStart(water);
                    Check("minigames: Plumbers, rule on, a game start halves the water speed", Mathf.Approximately(PlumbersSpeed(water), vanilla * 0.5f), $"{PlumbersSpeed(water)} (scene value {vanilla})");
                    Rule("EasyArcade", false);
                    yield return Settle();
                    Check("minigames: Plumbers, rule turned off, the speed is put back at once", Mathf.Approximately(PlumbersSpeed(water), vanilla), $"{PlumbersSpeed(water)}");
                }
                UnityEngine.Object.Destroy(go);
            }
            // ---- 5. Worm Boppers lives: the mod's own prefixes, called directly on a throwaway component (no game is played) ----
            if (worms != null)
            {
                var go = new GameObject("selftest-worm-boppers");
                Component cabinet = null;
                try { cabinet = Edition.AddComponent(go, worms); } catch (Exception e) { Skip("minigames: Worm Boppers lives", "the cabinet component couldn't be made: " + e.Message); }
                var arcade = Type.GetType("CheatsMenu.EasyArcade, CheatsMenu");
                var failed = arcade == null ? null : AccessTools.Method(arcade, "WormFailedPrefix");
                var entered = arcade == null ? null : AccessTools.Method(arcade, "WormEnteredPrefix");
                if (cabinet != null && (failed == null || entered == null)) Check("minigames: Worm Boppers lives, the mod's prefixes are found", false, "EasyArcade.WormFailedPrefix / WormEnteredPrefix");
                else if (cabinet != null)
                {
                    Func<int, bool> miss = score => (bool)failed.Invoke(null, new object[] { cabinet, score });
                    Rule("EasyArcade", true);
                    yield return Settle();
                    entered.Invoke(null, new object[] { cabinet, null });
                    var run = new List<bool>();
                    for (int i = 0; i < 5; i++) run.Add(miss(3));
                    Check("minigames: Worm Boppers, rule on, the first 4 misses are forgiven and the 5th runs the game's code", !run[0] && !run[1] && !run[2] && !run[3] && run[4], string.Join(",", run));
                    entered.Invoke(null, new object[] { cabinet, null });
                    Check("minigames: Worm Boppers, a new game gives the lives back", !miss(3));
                    Check("minigames: Worm Boppers, at the mission's score a miss runs the game's code", miss(25));
                    Rule("EasyArcade", false);
                    yield return Settle();
                    entered.Invoke(null, new object[] { cabinet, null });
                    Check("minigames: Worm Boppers, rule off, a miss runs the game's code", miss(3));
                }
                UnityEngine.Object.Destroy(go);
            }
            if (speedway != null)
                Skip("minigames: Speedway lives and acceleration", "the cabinet is a network object in Space; the patches are checked above, play is a hands-on test");

            RulesAllOff();
            yield return Settle();
            _wc.Activation.Value = false;
            yield return Settle();
        }

        // Private game members are plain C# (the SDK's IgnoresAccessChecksTo on Steam; public interop properties on Game Pass). The
        // Plumbers ones sit in their own methods so a build without the cabinet's assembly fails only when they're called.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float PlumbersSpeed(Component water) => Edition.Cast<PlumbersWater>(water).waterGrowingSpeed;
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlumbersStart(Component water) { var w = Edition.Cast<PlumbersWater>(water); w.StartWaterGrowing(); w.ResetWater(); }

        /// <summary>The rod fields the fishing checks change, to put back after.</summary>
        private sealed class RodState
        {
            private FishCatchableScriptableObject _catchable; private FishAreaScriptableObject _area; private FishDifficultyScriptableObject _difficulty;
            private float _readyTime, _pulling, _target, _time, _seconds; private bool _reeling;
            internal RodState(FishingRod r)
            {
                _catchable = r.readyCatchable; _area = r.readyFishArea; _difficulty = r.readyCatchable_Difficulty; _readyTime = r.readyCatchableTime;
                _pulling = r.fishPullingValue; _reeling = r.bRealingInClicked; _target = r.fishTargetSpeed; _time = r.fishTime; _seconds = r.fishTimeSeconds;
            }
            internal void Restore(FishingRod r)
            {
                r.readyCatchable = _catchable; r.readyFishArea = _area; r.readyCatchable_Difficulty = _difficulty; r.readyCatchableTime = _readyTime;
                r.fishPullingValue = _pulling; r.bRealingInClicked = _reeling; r.fishTargetSpeed = _target; r.fishTime = _time; r.fishTimeSeconds = _seconds;
            }
        }

        private void FishingChecks(bool on)
        {
            string tag = $"minigames: fishing, rule {(on ? "on" : "off")}";
            // The bite timer: a direct call on a fresh waiting entry, no rod needed.
            try
            {
                var sys = UnitySingleton<FishingSystem>.InstanceExists ? UnitySingleton<FishingSystem>.Instance : Edition.Uninitialized<FishingSystem>();
                if (sys == null) { Skip($"{tag}: the bite timer", "no FishingSystem in this scene, and Game Pass can't make one without the game"); goto rod; }
                float now = Time.time;
                var searching = new FishingAwaitingCatchable(Edition.Owner(this), null, null, null) { secondsTillNextFind = 10f, timeSinceEvent = now };
                sys.UpdateAwaitCatchable(now, searching);
                Check($"{tag}: the wait for a bite is {(on ? "capped at 2 s" : "left at 10 s")}", on ? searching.secondsTillNextFind <= 2f : Mathf.Approximately(searching.secondsTillNextFind, 10f), $"{searching.secondsTillNextFind}");
                var biting = new FishingAwaitingCatchable(Edition.Owner(this), null, null, null) { bFoundCatchable = true, timeSinceEvent = now - 10f };
                sys.UpdateAwaitCatchable(now, biting);
                Check($"{tag}: a bite {(on ? "waits" : "is missed after 3 s")}", biting.bFoundCatchable == on, $"bFoundCatchable {biting.bFoundCatchable}");
            }
            catch (Exception e) { Check($"{tag}: the bite timer can be called", false, e.ToString()); }

            rod:
            // A forced bite and a forced catching frame on a rod that exists in a loaded scene (inactive ones count), if there is one.
            FishingRod rod = null;
            foreach (var r in Resources.FindObjectsOfTypeAll<FishingRod>()) if (r && r.gameObject.scene.IsValid()) { rod = r; break; }
            if (!rod) { Skip($"{tag}: easy difficulty after OnCatchableReady, meter floor and reel latch", "no FishingRod in a loaded scene (not made until a player fishes, and the test doesn't spawn one); the timers above ran"); return; }
            var vanillaDiff = ScriptableObject.CreateInstance<FishDifficultyScriptableObject>();   // the defaults: speed 2 to 5
            var catchable = ScriptableObject.CreateInstance<FishCatchableScriptableObject>();
            catchable.fishDifficulty = vanillaDiff;
            var saved = new RodState(rod);
            try
            {
                bool forced = true;
                try { rod.OnCatchableReady(null, catchable); }
                catch (Exception e) { forced = false; Skip($"{tag}: easy difficulty after OnCatchableReady", "the forced call threw before the mod's postfix could run: " + (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message); }
                if (forced)
                {
                    var d = rod.readyCatchable_Difficulty;
                    if (on)
                        Check($"{tag}: the rod got an easy copy (speed 0, no reset), the asset is untouched",
                            d && d != vanillaDiff && d.minSpeed == 0f && d.maxSpeed == 0f && d.minResetTime >= 1e5f && d.maxResetTime >= 1e5f
                            && vanillaDiff.minSpeed == 2f && vanillaDiff.maxSpeed == 5f && Mathf.Approximately(d.pullingSpeed, vanillaDiff.pullingSpeed),
                            d ? $"speed {d.minSpeed}-{d.maxSpeed}, reset {d.minResetTime}-{d.maxResetTime}; asset speed {vanillaDiff.minSpeed}-{vanillaDiff.maxSpeed}" : "null");
                    else
                        Check($"{tag}: the rod keeps the fish's own difficulty", d == vanillaDiff);
                }
                rod.fishPullingValue = -5f; rod.bRealingInClicked = false; rod.fishTargetSpeed = 3f;
                rod.fishTime = Time.time; rod.fishTimeSeconds = 1e6f;
                try { rod.DriverUpdateCatching(out _, out _, null); }
                catch (Exception) { /* expected: the Rewired player is null. The mod's prefix has run by now, and the fail check comes after the input read. */ }
                float meter = rod.fishPullingValue; bool latch = rod.bRealingInClicked; float fish = rod.fishTargetSpeed;
                if (on) Check($"{tag}: the meter is lifted to 0.1, the latch is set, the fish isn't pulling", meter >= 0.1f && latch && fish == 0f, $"meter {meter}, latch {latch}, fish speed {fish}");
                else Check($"{tag}: the meter and the latch are left alone", meter <= -4.9f && !latch, $"meter {meter}, latch {latch}");
            }
            finally { saved.Restore(rod); }
        }

        private void DiscoChecks(bool on)
        {
            string tag = $"minigames: disco, rule {(on ? "on" : "off")}";
            var method = AccessTools.Method(typeof(DiscoJobMission), "ServerUpdateSuccessInterval");
            var h = new Harmony("cwan.cheatsselftest.minigames");
            try
            {
                h.Patch(method, prefix: new HarmonyMethod(typeof(SelfTest).GetMethod(nameof(DiscoProbe), BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.Last });
                var job = UnityEngine.Object.FindObjectOfType<DiscoJobMission>() ?? Edition.Uninitialized<DiscoJobMission>();
                if (job == null) { Skip($"{tag}: wrong steps", "no disco floor in this scene, and Game Pass can't make one without the game"); return; }
                DiscoSeen.Clear();
                foreach (var x in new[] { -0.3f, -0.6f, 0.3f }) job.ServerUpdateSuccessInterval(x);
                var s = DiscoSeen.ToArray();
                float k = on ? 0.5f : 1f;
                Check($"{tag}: wrong steps {(on ? "are halved" : "are unchanged")}, right steps are not", s.Length == 3 && Mathf.Approximately(s[0], -0.3f * k) && Mathf.Approximately(s[1], -0.6f * k) && Mathf.Approximately(s[2], 0.3f),
                    string.Join(", ", s.Select(x => x.ToString("0.###"))));
            }
            catch (Exception e) { Check($"{tag}: the interval can be probed", false, e.ToString()); }
            finally { h.UnpatchSelf(); }
        }
    }
}
