using System;
using System.Collections.Generic;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Host side of the five vanilla Sandbox requests (spawn, noclip, speed, jump, clear). Each handler calls the private
    /// <c>ValidateUser</c> first, which refuses everything in free roam (the controller isn't a ModdablePlayerController
    /// with Sandbox on). A prefix on each handler says which rule it needs; the postfix on <c>ValidateUser</c> turns a
    /// refusal into a yes only when that rule is on and the controller's owner is the sender. It never turns a yes into a
    /// no, so the arcade Sandbox is untouched. Speed and jump come as an unclamped delta, so the handler's finalizer clamps
    /// the result to 0.5x-3x. An opened spawn first makes sure the manager accepts Space vehicles (<see cref="SpaceVehicles"/>).
    /// </summary>
    internal static class SandboxGate
    {
        internal const float MinBoost = 0.5f, MaxBoost = 3f;

        private static readonly Type[] RpcArgs = { typeof(HawkNetReader), typeof(HawkRPCInfo) };

        /// <summary>The handler running now. Set by its prefix, put back by its finalizer.</summary>
        private struct Scope
        {
            internal bool Active, Opened;
            internal Rule Rule;
            internal PlayerController Requester;
            internal int SpawnedBefore;
        }

        private static Scope scope;

        private struct Snap { internal PlayerCharacter Character; internal PlayerCharacterMovement Movement; internal float Value; }
        private static readonly List<Snap> snaps = new List<Snap>();

        private static AccessTools.FieldRef<SandboxManager, LinkedList<HawkNetworkBehaviour>> spawnedRef;
        private static readonly HashSet<string> logged = new HashSet<string>();

        /// <summary>True while <c>ServerSpawnProp</c> runs for a request this gate let through.</summary>
        internal static bool SpawnOpened => scope.Active && scope.Opened && scope.Rule == Rule.Spawning;

        /// <summary>The controller of the request being handled, once the gate let it through.</summary>
        internal static PlayerController Requester => scope.Opened ? scope.Requester : null;

        internal static void Patch(Harmony harmony)
        {
            Handler(harmony, "ServerSpawnProp", nameof(SpawnPrefix));
            Handler(harmony, "ServerToggleNoClip", nameof(NoclipPrefix));
            Handler(harmony, "ServerIncreasePlayerSpeed", nameof(SpeedPrefix));
            Handler(harmony, "ServerIncreasePlayerJump", nameof(JumpPrefix));
            Handler(harmony, "ServerClearAllSpawnedObjects", nameof(ClearPrefix));

            var validate = AccessTools.Method(typeof(SandboxManager), "ValidateUser", new[] { typeof(PlayerController), typeof(HawkConnection) });
            if (validate == null || validate.ReturnType != typeof(bool))
                throw new MissingMethodException(nameof(SandboxManager), "ValidateUser(PlayerController, HawkConnection)");
            harmony.Patch(validate, postfix: new HarmonyMethod(typeof(SandboxGate), nameof(ValidatePostfix)));

            // Only for the "Cleared N things" notice: without it the notice leaves the number out.
            try { spawnedRef = AccessTools.FieldRefAccess<SandboxManager, LinkedList<HawkNetworkBehaviour>>("spawnedObjects"); }
            catch (Exception e) { spawnedRef = null; Plugin.L.LogWarning("Sandbox: can't read the spawned list, so Clear won't say how many it removed. " + e.Message); }
        }

        private static void Handler(Harmony harmony, string name, string prefix)
        {
            var m = AccessTools.Method(typeof(SandboxManager), name, RpcArgs);
            if (m == null) throw new MissingMethodException(nameof(SandboxManager), name + "(HawkNetReader, HawkRPCInfo)");
            harmony.Patch(m, prefix: new HarmonyMethod(typeof(SandboxGate), prefix), finalizer: new HarmonyMethod(typeof(SandboxGate), nameof(HandlerFinalizer)));
        }

        // ---- patches ----

        private static void SpawnPrefix(out Scope __state) => Enter(Rule.Spawning, out __state);
        private static void NoclipPrefix(out Scope __state) => Enter(Rule.Noclip, out __state);
        private static void SpeedPrefix(out Scope __state) => Enter(Rule.SpeedBoost, out __state);
        private static void JumpPrefix(out Scope __state) => Enter(Rule.JumpBoost, out __state);
        private static void ClearPrefix(out Scope __state) => Enter(Rule.ClearSpawned, out __state);

        private static void Enter(Rule rule, out Scope saved)
        {
            saved = scope;
            scope = new Scope { Active = true, Rule = rule };
        }

        private static void ValidatePostfix(SandboxManager __instance, PlayerController playerController, HawkConnection sender, ref bool __result)
        {
            // Cheap checks first. Never take a yes away: that's the arcade Sandbox.
            if (__result || !scope.Active || scope.Opened) return;
            try
            {
                if (!Rules.On(scope.Rule) || !playerController) return;
                var no = playerController.networkObject;
                // Rechecked here: spawn and clear have no owner check of their own after ValidateUser.
                if (no == null || !no.IsServer() || no.GetOwner() != sender) return;
                __result = true;
                scope.Opened = true;
                scope.Requester = playerController;
                if (scope.Rule == Rule.SpeedBoost || scope.Rule == Rule.JumpBoost) TakeSnaps(scope.Rule == Rule.SpeedBoost);
                else if (scope.Rule == Rule.ClearSpawned && spawnedRef != null && __instance) scope.SpawnedBefore = spawnedRef(__instance)?.Count ?? 0;
                // Before the handler's own valid-spawnable check, which runs right after this returns.
                else if (scope.Rule == Rule.Spawning) SpaceVehicles.Accept(__instance);
            }
            catch (Exception e) { Once("validate", "Sandbox: the request check failed: " + e); }
        }

        private static void HandlerFinalizer(SandboxManager __instance, Scope __state)
        {
            var s = scope;
            scope = __state;
            if (!s.Active || !s.Opened) return;
            try
            {
                switch (s.Rule)
                {
                    case Rule.SpeedBoost: Clamp(true); break;
                    case Rule.JumpBoost: Clamp(false); break;
                    case Rule.Noclip: SandboxState.Changed(); break;
                    case Rule.ClearSpawned: Cleared(s); break;
                }
            }
            catch (Exception e) { Once("after " + s.Rule, $"Sandbox: after a {Rules.Name(s.Rule)} request: {e}"); }
            finally { snaps.Clear(); }
        }

        // ---- speed and jump ----

        // The handler takes any character the sender owns (a split-screen client can name its second player's), so every
        // character is noted before and the ones that changed are clamped after.
        private static void TakeSnaps(bool speed)
        {
            snaps.Clear();
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            var all = gi ? gi.GetPlayerCharacters() : null;
            if (all == null) return;
            foreach (var ch in all)
            {
                if (!ch) continue;
                var m = ch.GetPlayerCharacterMovement();
                if (m) snaps.Add(new Snap { Character = ch, Movement = m, Value = speed ? m.GetSpeedMultiplier() : m.GetJumpMultiplier() });
            }
        }

        private static void Clamp(bool speed)
        {
            foreach (var s in snaps)
            {
                if (!s.Movement) continue;
                float now = speed ? s.Movement.GetSpeedMultiplier() : s.Movement.GetJumpMultiplier();
                if (now == s.Value) continue;
                float v = float.IsNaN(now) || float.IsInfinity(now) ? s.Value : now;
                v = Mathf.Clamp(Mathf.Round(v * 100f) / 100f, MinBoost, MaxBoost);
                if (v != now)
                {
                    if (speed) s.Movement.SetSpeedMultiplier(v); else s.Movement.SetJumpMultiplier(v);
                }
                SandboxState.Chose(s.Character, speed, v);
            }
        }

        // ---- clear ----

        private static void Cleared(Scope s)
        {
            var p = SandboxState.PlayerOf(s.Requester);
            if (p == null) return;
            if (spawnedRef == null) { Notice.Send(p, "Cleared the spawned things."); return; }
            int n = s.SpawnedBefore;
            Notice.Send(p, n == 0 ? "There was nothing spawned to clear." : n == 1 ? "Cleared 1 spawned thing." : $"Cleared {n} spawned things.");
        }

        internal static void Once(string key, string message)
        {
            if (logged.Add(key)) Plugin.L.LogWarning(message);
        }
    }
}
