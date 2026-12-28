using System;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using System.Linq;
using ModdingToolkit;
using UnityEngine.AddressableAssets;

namespace CheatsMenu
{
    /// <summary>
    /// Vanilla <c>ServerSpawnProp</c> vanishes every vehicle overlapping a newly spawned one. That runs in the spawn's
    /// Addressables callback, after the handler has returned. The handler hands that callback to
    /// <c>NetworkPrefab.SpawnNetworkPrefab</c> synchronously, so for a request the gate let through, a prefix there wraps
    /// it. While a wrapped callback runs, <c>VanishAndDestroy</c> keeps vehicles that are in use: occupied, personal, or
    /// spawned by a delivery job. If one was kept, the new vehicle is removed instead (it would sit inside the kept one
    /// and could fling it), and the requester is told. Otherwise <see cref="SpawnPlacement"/> moves a big one to a free spot.
    /// Other vanishes, and every arcade spawn, are untouched.
    /// </summary>
    internal static class SpawnProtection
    {
        private const float WaitHeight = 60f;   // m above the game's spot, until the callback

        private static int depth;   // > 0 while a wrapped spawn callback runs
        private static int kept;    // vehicles kept during the innermost one

        internal static bool Enabled { get; private set; }

        internal static void Patch(Harmony harmony)
        {
            // The spawn takes Vector3? and Quaternion?, which a patch hands back to the game broken on Game Pass: every network
            // spawn would get garbage. Off there; spawning keeps the vanilla overlap vanish.
            if (Edition.NoNullableArgs != null) throw new NotSupportedException(Edition.NoNullableArgs);
            // (AssetReference, Action<HawkNetworkBehaviour>, Vector3?, Quaternion?, HawkConnection, bool, bool, bool, bool): matched by
            // shape, because on Game Pass the callback and the nullables are IL2CPP types.
            var spawn = AccessTools.GetDeclaredMethods(typeof(NetworkPrefab)).FirstOrDefault(m =>
            {
                if (m.Name != nameof(NetworkPrefab.SpawnNetworkPrefab) || m.IsGenericMethod) return false;
                var ps = m.GetParameters();
                return ps.Length == 9 && ps[0].ParameterType == typeof(AssetReference) && ps[1].ParameterType == typeof(SpawnDone)
                    && ps[4].ParameterType == typeof(HawkConnection) && ps.Skip(5).All(p => p.ParameterType == typeof(bool));
            });
            if (spawn == null) throw new MissingMethodException(nameof(NetworkPrefab), "SpawnNetworkPrefab(AssetReference, Action<HawkNetworkBehaviour>, ...)");
            var vanish = AccessTools.Method(typeof(VanishComponent), nameof(VanishComponent.VanishAndDestroy), new[] { typeof(GameObject) });
            if (vanish == null) throw new MissingMethodException(nameof(VanishComponent), "VanishAndDestroy(GameObject)");
            Hook.Patch(harmony, spawn, prefix: new HarmonyMethod(typeof(SpawnProtection), nameof(SpawnPrefix)));
            Hook.Patch(harmony, vanish, prefix: new HarmonyMethod(typeof(SpawnProtection), nameof(VanishPrefix)));
            Enabled = true;
        }

        // Runs for every network spawn on the host: one static check unless it's a spawn this mod let through.
        // The game instantiates it at once but calls back a frame or so later, and physics runs in between: a long boat 6 m
        // ahead would already be inside the player and knock them out. So it starts high above, and goes back for the callback.
        private static void SpawnPrefix(ref SpawnDone onComplete, ref Vector3? position)
        {
            if (!SandboxGate.SpawnOpened) return;
            var at = position;
            if (at.HasValue) position = at.Value + Vector3.up * WaitHeight;
            var inner = onComplete;
            var requester = SandboxGate.Requester;
            onComplete = Edition.Wrap(x => RunGuarded(inner, x, requester, at));
        }

        private static void RunGuarded(SpawnDone inner, HawkNetworkBehaviour spawned, PlayerController requester, Vector3? at)
        {
            if (spawned && at.HasValue) SpawnPlacement.Move(spawned.transform, at.Value, spawned.transform.rotation);
            int outer = kept, mine;
            kept = 0;
            depth++;
            try { inner?.Invoke(spawned); }
            finally { depth--; mine = kept; kept = outer; }
            if (mine > 0) { RemoveNew(spawned, requester); return; }
            try
            {
                if (!SpawnPlacement.Place(spawned, requester))
                    Notice.Send(SandboxState.PlayerOf(requester), "Spawn: there isn't enough room here, so it may land on something.");
            }
            catch (Exception e) { SandboxGate.Once("placement", "Sandbox: couldn't find a free spot for a spawn, so it stays at the game's own: " + e); }
        }

        private static void RemoveNew(HawkNetworkBehaviour spawned, PlayerController requester)
        {
            try
            {
                if (spawned && spawned.networkObject != null) VanishComponent.VanishAndDestroy(spawned.gameObject);
                Notice.Send(SandboxState.PlayerOf(requester), "Spawn: a vehicle someone is using is in the way, so the new one was removed.");
            }
            catch (Exception e) { SandboxGate.Once("protect remove", "Sandbox: couldn't remove a vehicle spawned on top of one in use: " + e); }
        }

        private static bool VanishPrefix(GameObject gameObject)
        {
            if (depth == 0) return true;
            try
            {
                if (!gameObject) return true;
                var v = gameObject.GetComponent<PlayerVehicle>();
                if (!v) return true;
                string why = InUse(v);
                if (why == null) return true;
                kept++;
                Plugin.L.LogInfo($"Spawn: kept {gameObject.name} ({why}) out of the overlap vanish");
                return false;
            }
            catch (Exception e)
            {
                SandboxGate.Once("protect vanish", "Sandbox: the vehicle protection check failed, keeping vanilla behaviour: " + e);
                return true;
            }
        }

        /// <summary>Why this vehicle mustn't be vanished, or null.</summary>
        private static string InUse(PlayerVehicle v)
        {
            // Every seat group: GetActionEnterExitInteract() is only the first one found, and some vehicles have more
            // (the Wizard Camper ship: driver, toilet, back seats; the small cargo ship: three single seats).
            if (Occupied(v.GetActionEnterExitInteract())) return "someone is in it";
            foreach (var interact in v.GetComponentsInChildren<ActionEnterExitInteract>(true))
                if (Occupied(interact)) return "someone is in it";
            if (v.IsPersonalVehicle() || IsSomeonesPersonal(v)) return "a personal vehicle";
            if (IsDeliveryJobVehicle(v)) return "a job vehicle";
            return null;
        }

        // Traffic drivers and taxi passengers are NPCs and don't take seats; anyone in a seat is a player.
        private static bool Occupied(ActionEnterExitInteract interact)
        {
            var seats = interact ? interact.GetSeats() : null;
            if (seats == null) return false;
            foreach (var seat in seats)
                if (seat && seat.IsVehicleSeatOccupied()) return true;
            return false;
        }

        private static bool IsSomeonesPersonal(PlayerVehicle v)
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            var all = gi ? gi.GetPlayerControllers() : null;
            if (all == null) return false;
            foreach (var pc in all)
            {
                if (!pc) continue;
                var e = pc.GetPlayerControllerEmployment();
                if (e && e.GetPersonalVehicle() == v) return true;
            }
            return false;
        }

        // Delivery jobs (pizza, hospital, furniture, jelly) spawn their vans through a PlayerVehicleLimitSpawner on the
        // job, which tags each van with an extra GUIDComponent holding the job's GUID. Race, taxi and weather-research
        // vehicles have no public marker; their drivers are seated, which the occupied check covers.
        private static bool IsDeliveryJobVehicle(PlayerVehicle v)
        {
            var manager = UnitySingleton<GUIDComponentManager>.GetRawInstance();
            if (!manager) return false;
            foreach (var tag in v.GetComponents<GUIDComponent>())
            {
                if (!tag) continue;
                var guid = tag.GetGUID();
                if (guid.ToGuid() == Guid.Empty) continue;
                var same = manager.GetGUIDComponents(guid);
                if (same == null) continue;
                foreach (var other in same)
                    if (other && other.gameObject != v.gameObject && other.GetComponent<PlayerVehicleLimitSpawner>()) return true;
            }
            return false;
        }
    }
}
