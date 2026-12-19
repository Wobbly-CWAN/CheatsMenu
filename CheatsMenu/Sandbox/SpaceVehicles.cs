using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace CheatsMenu
{
    /// <summary>
    /// Space vehicles for the spawn menu: the 14 ships, the three hovercraft, the moon buggy and the asteroid rover. The
    /// game's spawn catalog has none of them, and the game has no icon or title for any, so they're named text rows that
    /// spawn through the vanilla <c>ClientSpawnProp</c> with a prop object made here (it reads only the prefab's GUID).
    /// The host's <c>ServerSpawnProp</c> refuses a GUID that isn't in its manager's private <c>validSpawnables</c>, so the
    /// host adds them there the first time the gate lets a spawn through (<see cref="Accept"/>), once per manager (every
    /// scene has its own). A host that doesn't (Cheats Menu 0.1.2) would refuse them with only a log line on its side, so
    /// the host tells modded clients it accepts them, and a client offers them only after that.
    /// Only GUIDs the game registered as network prefabs are offered: a game without Space (0.9.6.5) offers none.
    /// Nothing here names a Space.dll type, only GUID strings, so this loads on every game version.
    /// </summary>
    internal static class SpaceVehicles
    {
        private const byte AcceptsMsg = 31;
        private const byte InSpaceFlag = 1, OnIslandFlag = 2;

        /// <summary>
        /// Offer them on the island too. Off until an in-game check is clean: ship sound events may live in Space.bank,
        /// which only Space loads, and a missing event throws on every machine (spawn, enter, gears up, boost, crash).
        /// </summary>
        internal static readonly bool SpaceVehiclesOnIsland = false;

        /// <summary>The submenu's label, and the group in <c>spawn list</c>.</summary>
        internal const string Group = "Space vehicles";

        private sealed class Vehicle
        {
            internal string Name, Asset, AssetGuid;
            internal Guid Guid;
            internal SandboxMenuPropScriptableObject Prop;
        }

        // Menu and console name, prefab asset, Addressables GUID (from the 1.2 bundles; the same in 1.0.0.3 and 1.1.0.0).
        // The names are this mod's: the game has none. Ships are "Ship: ..." so they don't clash with the island's
        // Rocket Car, Delivery Truck and Estate (SpawnCatalog.Find takes an exact name first).
        private static readonly string[][] Table =
        {
            new[] { "Ship: Beginner", "Vehicle_SpaceShip_Beginner", "bab30788a1702f241a5279c3bd343c5a" },
            new[] { "Ship: Cheese Wedge", "Vehicle_SpaceShip_CheeseWedge", "2b467bd7874429848bdd1e5252df1257" },
            new[] { "Ship: Crystal", "Vehicle_SpaceShip_CrystalShip", "2e32f7453f7835c4eae37ec35904615d" },
            new[] { "Ship: Delivery Truck", "Vehicle_SpaceShip_DeliveryTruck", "a664bc3a2aa17b24897f32d074a2e795" },
            new[] { "Ship: Estate", "Vehicle_SpaceShip_Estate", "6f2838da6448f154882d2e1bb640da18" },
            new[] { "Ship: Racer", "Vehicle_SpaceShip_Racer", "f30ae336026c4d3449ccd34d4875a3ed" },
            new[] { "Ship: Rocket Car", "Vehicle_SpaceShip_RocketCar", "1c3d0c696278d15418e1f0463ceaf87d" },
            new[] { "Ship: Shuttle", "Vehicle_SpaceShip_Shuttle", "15ab436b7ab20dc459a01bd6bee23f61" },
            new[] { "Ship: Side Thruster", "Vehicle_SpaceShip_SideThruster", "b6eea29234923114cb4038f3bff5a3e7" },
            new[] { "Ship: Small Cargo", "Vehicle_SpaceShip_Cargo_Small", "80d9810b8e83e494ebdbe80835dd18bc" },
            new[] { "Ship: Space Cadet", "Vehicle_SpaceShip_SpaceCadet", "1d63dc347c906cb4db005a0a8c05745a" },
            new[] { "Ship: Speeder", "Vehicle_SpaceShip_Speeder", "6c419b69ac457e94b9ad6115a070a4c1" },
            new[] { "Ship: Training", "Vehicle_SpaceShip_SpaceCenterTrainingShip", "e5009d678feaa7b45acacdaa3e95ff1f" },
            new[] { "Ship: Wizard Camper", "Vehicle_SpaceShip_WizardCamper", "98df04f60a785fe4c9bed88b80f1a803" },
            new[] { "Hover bike", "Vehicle_HoverBike", "16cfe9f72716dac449754b7490c27a90" },
            new[] { "Hover single", "Vehicle_Hover Single", "dd6ff39f5d1b1d14f9823cb061efb4d9" },
            new[] { "Hover baggage carrier", "Vehicle_Hover Baggage Carrier", "bf145aa34464fe84998ce5578b0f16b2" },
            new[] { "Moon buggy", "Vehicle_MoonBuggy", "c570f13fc477bea49b8b46dc7fea19b0" },
            new[] { "Asteroid rover", "Vehicle_Asteroid Rover", "ca88ca9fbd1b7b84d9db04a4547dad5f" },
        };

        private static readonly List<Vehicle> vehicles = new List<Vehicle>();
        private static SandboxManager acceptedOn;   // host: the manager whose valid list has them
        private static byte hostFlags;              // client: where the host said it accepts them
        private static bool ready;

        /// <summary>Throws if the game renamed a private field; then the spawn menu is the game's catalog only, as before.</summary>
        internal static void Init()
        {
            // The two private fields this uses, read once here so a build without them fails now (plain C#, NoInlining).
            Touch(null, null);
            foreach (var row in Table)
                vehicles.Add(new Vehicle { Name = row[0], Asset = row[1], AssetGuid = row[2], Guid = new Guid(row[2]) });

            Channel.On(AcceptsMsg, OnAccepts);
            Channel.PeerJoined += peer =>
            {
                try { if (Net.IsAuthority && peer != null && Registered().Count > 0) Channel.To(peer, AcceptsMsg, w => w.Write(LocalFlags)); }
                catch (Exception e) { SandboxGate.Once("space announce", "Sandbox: couldn't tell a new client about Space vehicles: " + e); }
            };
            Net.SessionChanged += () => hostFlags = 0;
            ready = true;
        }

        // Where this machine accepts them as host: Space always, the island only with the flag.
        private static byte LocalFlags => (byte)(InSpaceFlag | (SpaceVehiclesOnIsland ? OnIslandFlag : 0));

        private static byte Here => Where.InSpace() ? InSpaceFlag : OnIslandFlag;

        /// <summary>
        /// The vehicles to offer here right now, in menu order (name, prop object), or none: where they're accepted (on a
        /// client, only once the host has said so) and registered on this game. The caller checks the Spawning rule.
        /// </summary>
        internal static List<KeyValuePair<string, SandboxMenuPropScriptableObject>> Offered()
        {
            var list = new List<KeyValuePair<string, SandboxMenuPropScriptableObject>>();
            if (!ready) return list;
            try
            {
                byte flags = Net.IsAuthority ? LocalFlags : hostFlags;
                if ((flags & Here) == 0) return list;
                foreach (var v in Registered()) list.Add(new KeyValuePair<string, SandboxMenuPropScriptableObject>(v.Name, PropOf(v)));
            }
            catch (Exception e)
            {
                SandboxGate.Once("space offered", "Sandbox: listing the Space vehicles failed, so they aren't offered: " + e);
                list.Clear();
            }
            return list;
        }

        /// <summary>
        /// Host: the gate let a spawn through on this manager. Where they're accepted, its valid list gets every registered
        /// Space vehicle, once per manager. Only reached for a request the gate opened, so the arcade Sandbox (which
        /// vanilla already allows) is never touched.
        /// </summary>
        internal static void Accept(SandboxManager sm)
        {
            if (!ready || !sm || ReferenceEquals(acceptedOn, sm)) return;
            try
            {
                if ((LocalFlags & Here) == 0) return;
                var registered = Registered();
                if (registered.Count == 0) return;
                int added = AddValid(sm, registered);
                if (added < 0) return;
                acceptedOn = sm;
                Plugin.L.LogInfo($"Spawn: {added} Space vehicle(s) added to this scene's spawnable list");
            }
            catch (Exception e) { SandboxGate.Once("space accept", "Sandbox: couldn't add the Space vehicles to the spawnable list: " + e); }
        }

        // The game registers every network prefab at startup, Space's too (on every version that has Space).
        // DefaultInstance would create a manager if none existed, hence InstanceExists first.
        private static List<Vehicle> Registered()
        {
            var list = new List<Vehicle>();
            if (!HawkNetworkManager.InstanceExists) return list;
            var nm = HawkNetworkManager.DefaultInstance;
            if (!nm) return list;
            foreach (var v in vehicles) if (nm.GetNetworkPrefab(v.Guid.ToGame()) != null) list.Add(v);
            return list;
        }

        // ClientSpawnProp reads only GetPropPrefab().AssetGUID (SandboxManager.ClientSpawnProp, the same on 0.9.6.5).
        private static SandboxMenuPropScriptableObject PropOf(Vehicle v)
        {
            if (v.Prop) return v.Prop;
            var so = ScriptableObject.CreateInstance<SandboxMenuPropScriptableObject>();
            so.name = v.Asset;
            so.hideFlags = HideFlags.DontUnloadUnusedAsset;   // a scene change unloads unused assets
            SetPrefab(so, v.AssetGuid);
            v.Prop = so;
            return so;
        }

        // ---- the private fields, plain C# (a missing one throws where the method is compiled, inside the caller's try) ----

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Touch(SandboxMenuPropScriptableObject so, SandboxManager sm)
        {
            if (so != null) _ = so.propPrefab;
            if (sm != null) _ = sm.validSpawnables;
        }

        /// <summary>Adds the vehicles to the manager's valid list; how many were new, or -1 when it has no list.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int AddValid(SandboxManager sm, List<Vehicle> registered)
        {
            var valid = sm.validSpawnables;
            if (valid == null) return -1;
            int added = 0;
            foreach (var v in registered) if (valid.Add(v.Guid.ToGame())) added++;
            return added;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SetPrefab(SandboxMenuPropScriptableObject so, string assetGuid) => so.propPrefab = new AssetReference(assetGuid);

        // Client: the host accepts them (in Space, and on the island if its flag says so).
        private static void OnAccepts(ModPeer from, BinaryReader r)
        {
            if (!Channel.FromHost(from) || Net.IsAuthority) return;
            byte flags = r.ReadByte();
            if (flags == hostFlags) return;
            hostFlags = flags;
            Plugin.L.LogInfo($"Spawn: the host accepts Space vehicles ({((flags & OnIslandFlag) != 0 ? "in Space and on the island" : "in Space")})");
            foreach (var p in Net.LocalPlayers) if (ModMenu.IsOpen(p)) ModMenu.Refresh(p);
        }
    }
}
