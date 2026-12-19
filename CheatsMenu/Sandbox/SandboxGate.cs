using ModdingToolkit;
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
    /// with Sandbox on). A <see cref="ModRpc"/> guard on each handler says which rule it needs (never a Harmony patch on the
    /// handler: it takes HawkRPCInfo, which Game Pass's detour corrupts); the postfix on <c>ValidateUser</c> turns a
    /// refusal into a yes only when that rule is on and the controller's owner is the sender. It never turns a yes into a
    /// no, so the arcade Sandbox is untouched. Speed and jump come as an unclamped delta, so the call's After clamps
    /// the result to 0.5x-3x. An opened spawn first makes sure the manager accepts Space vehicles (<see cref="SpaceVehicles"/>).
    /// </summary>
    internal static class SandboxGate
    {
        internal const float MinBoost = 0.5f, MaxBoost = 3f;

        /// <summary>The handler running now. Set by its guard, put back by the call's After.</summary>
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

        private static bool canCount;   // the manager's private spawned list can be read (for the "Cleared N things" notice)

        /// <summary>True while <c>ServerSpawnProp</c> runs for a request this gate let through.</summary>
        internal static bool SpawnOpened => scope.Active && scope.Opened && scope.Rule == Rule.Spawning;

        /// <summary>The controller of the request being handled, once the gate let it through.</summary>
        internal static PlayerController Requester => scope.Opened ? scope.Requester : null;

        internal static void Patch(Harmony harmony)
        {
            Handler("ServerSpawnProp", Rule.Spawning);
            Handler("ServerToggleNoClip", Rule.Noclip);
            Handler("ServerIncreasePlayerSpeed", Rule.SpeedBoost);
            Handler("ServerIncreasePlayerJump", Rule.JumpBoost);
            Handler("ServerClearAllSpawnedObjects", Rule.ClearSpawned);

            var validate = AccessTools.Method(typeof(SandboxManager), "ValidateUser", new[] { typeof(PlayerController), typeof(HawkConnection) });
            if (validate == null || validate.ReturnType != typeof(bool))
                throw new MissingMethodException(nameof(SandboxManager), "ValidateUser(PlayerController, HawkConnection)");
            Hook.Patch(harmony, validate, postfix: new HarmonyMethod(typeof(SandboxGate), nameof(ValidatePostfix)));

            // Only for the "Cleared N things" notice: without it the notice leaves the number out.
            try { SpawnedCount(null); canCount = true; }
            catch (Exception e) { canCount = false; Plugin.L.LogWarning("Sandbox: can't read the spawned list, so Clear won't say how many it removed. " + e.Message); }
        }

        /// <summary>Guards one RPC handler. Throws when it can't (the handler is gone, or ModRpc can't hook this game), so the feature is off.</summary>
        private static void Handler(string name, Rule rule)
        {
            if (!ModRpc.Guard<SandboxManager>(name, (sm, call) => { Enter(rule, call); return true; }))
                throw new MissingMethodException(nameof(SandboxManager), name + " (an RPC handler ModRpc.Guard can watch)");
        }

        /// <summary>The manager's private spawned list's length (plain C#, its own method), 0 without a manager.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int SpawnedCount(SandboxManager sm) => sm != null ? sm.spawnedObjects?.Count ?? 0 : 0;

        // ---- the guard and the validate postfix ----

        // Before the handler: say which rule it needs. The call's After (also when another guard drops it) puts the outer scope back.
        private static void Enter(Rule rule, ModRpcCall call)
        {
            var saved = scope;
            scope = new Scope { Active = true, Rule = rule };
            call.After(c => Exit(saved));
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
                else if (scope.Rule == Rule.ClearSpawned && canCount && __instance) scope.SpawnedBefore = SpawnedCount(__instance);
                // Before the handler's own valid-spawnable check, which runs right after this returns.
                else if (scope.Rule == Rule.Spawning) SpaceVehicles.Accept(__instance);
            }
            catch (Exception e) { Once("validate", "Sandbox: the request check failed: " + e); }
        }

        private static void Exit(Scope outer)
        {
            var s = scope;
            scope = outer;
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
            if (!canCount) { Notice.Send(p, "Cleared the spawned things."); return; }
            int n = s.SpawnedBefore;
            Notice.Send(p, n == 0 ? "There was nothing spawned to clear." : n == 1 ? "Cleared 1 spawned thing." : $"Cleared {n} spawned things.");
        }

        internal static void Once(string key, string message)
        {
            Plugin.L.LogOnce("sandbox " + key, message);
        }
    }
}
