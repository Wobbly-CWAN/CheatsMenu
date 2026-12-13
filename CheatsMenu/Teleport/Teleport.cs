using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Teleport to the map marker, or to x y z. Messages (client to host): 10 = marker (uint networkId),
    /// 11 = coordinates (uint networkId, float x, float y, float z). The host checks, loads the target, measures the
    /// ground and moves the player in place; every refusal comes back as a Notice.
    /// </summary>
    internal static class Teleport
    {
        private const byte MsgMarker = 10, MsgCoords = 11;
        private const float WaitTimeout = 20f, Radius = 0.35f, Height = 1.8f, Lift = 0.12f, WallMargin = 3f;
        private static readonly string[] FallbackLayers = { "Terrain", "World", "WorldLarge", "Default", "Vehicle", "DynamicObject" };

        // Marker x/z per controller, filled on every machine for everyone's markers.
        private static readonly Dictionary<PlayerController, Vector3> Markers = new Dictionary<PlayerController, Vector3>();
        private static readonly HashSet<uint> Busy = new HashSet<uint>();
        // Assigned in Init, so a renamed field fails inside StartFeature (feature off) instead of inside the game's CreateWaypoint.
        private static AccessTools.FieldRef<PlayerControllerInteractor, IActionEnterExitInteract> EnteredRef;
        private static int playerMask;
        private static bool failedLogged;

        internal static void Init(Harmony harmony)
        {
            EnteredRef = AccessTools.FieldRefAccess<PlayerControllerInteractor, IActionEnterExitInteract>("enteredAction");
            var create = AccessTools.Method(typeof(PlayerControllerWaypoint), "CreateWaypoint", new[] { typeof(Vector3) })
                ?? throw new MissingMethodException("PlayerControllerWaypoint.CreateWaypoint(Vector3)");
            var destroy = AccessTools.Method(typeof(PlayerControllerWaypoint), "DestroyWaypoint")
                ?? throw new MissingMethodException("PlayerControllerWaypoint.DestroyWaypoint");
            harmony.Patch(create, postfix: new HarmonyMethod(typeof(Teleport), nameof(CreatePostfix)));
            harmony.Patch(destroy, postfix: new HarmonyMethod(typeof(Teleport), nameof(DestroyPostfix)));

            Channel.On(MsgMarker, OnMarker);
            Channel.On(MsgCoords, OnCoords);
            ModConsole.Add(Plugin.Instance, "tp", "tp marker | tp <x> <y> <z>: teleport to your map marker or to a spot", TpCommand);
        }

        internal static void AddMenuItems(MenuPage menu)
        {
            if (!Rules.On(Rule.Teleport) || menu.Player == null) return;
            var player = menu.Player;
            menu.Button("Teleport to marker", () => RequestMarker(player));
        }

        private static IActionEnterExitInteract Entered(PlayerControllerInteractor inter) => EnteredRef != null ? EnteredRef(inter) : null;

        // ---- marker capture ----

        private static void CreatePostfix(PlayerControllerWaypoint __instance, Vector3 point)
        {
            try
            {
                var pc = __instance.GetComponent<PlayerController>();
                if (pc != null) Markers[pc] = point;
            }
            catch (Exception e) { LogOnce(e); }
        }

        private static void DestroyPostfix(PlayerControllerWaypoint __instance)
        {
            try
            {
                var pc = __instance.GetComponent<PlayerController>();
                if (pc != null) Markers.Remove(pc);
            }
            catch (Exception e) { LogOnce(e); }
        }

        // ---- requests ----

        private static void RequestMarker(ModPlayer player)
        {
            uint id = player.NetworkId;
            Channel.Request(MsgMarker, w => w.Write(id));
        }

        private static void RequestCoords(ModPlayer player, Vector3 v)
        {
            uint id = player.NetworkId;
            Channel.Request(MsgCoords, w => { w.Write(id); w.Write(v.x); w.Write(v.y); w.Write(v.z); });
        }

        private static void TpCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player to teleport."); return; }
            if (!Rules.On(Rule.Teleport)) { call.Error(Rules.Loaded ? "Teleporting isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?)."); return; }
            if (call.Args.Count == 1 && call.Args[0].Equals("marker", StringComparison.OrdinalIgnoreCase)) { RequestMarker(call.Player); return; }
            var parts = string.Join(" ", call.Args).Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            var f = new float[3];
            if (parts.Length != 3 || !parts.Select((s, i) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])).All(ok => ok))
            { call.Error("tp marker, or tp <x> <y> <z> (also tp x,y,z)."); return; }
            RequestCoords(call.Player, new Vector3(f[0], f[1], f[2]));
        }

        // ---- host side ----

        private static void OnMarker(ModPeer from, BinaryReader r)
        {
            var player = Channel.Player(r.ReadUInt32());
            if (!Allowed(from, player)) return;
            var pc = player.GameController as PlayerController;
            if (pc == null) { Notice.Send(player, "You can't teleport right now."); return; }
            if (!Markers.TryGetValue(pc, out var m)) { Notice.Send(player, "Put a marker on the map first."); return; }
            Start(player, pc, m.x, m.z, null);
        }

        private static void OnCoords(ModPeer from, BinaryReader r)
        {
            var player = Channel.Player(r.ReadUInt32());
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
            if (!Allowed(from, player)) return;
            var pc = player.GameController as PlayerController;
            if (pc == null) { Notice.Send(player, "You can't teleport right now."); return; }
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z))
            { Notice.Send(player, "Those numbers don't work."); return; }
            Start(player, pc, x, z, y);
        }

        /// <summary>Rule on, sender owns the player. A refused sender gets no reply unless the player is real and the rule is off.</summary>
        private static bool Allowed(ModPeer from, ModPlayer player)
        {
            if (!Net.IsAuthority || !Channel.Owns(from, player)) return false;
            if (!Rules.On(Rule.Teleport)) { Notice.Send(player, "Teleporting isn't allowed in this world."); return false; }
            return true;
        }

        private static void Start(ModPlayer player, PlayerController pc, float x, float z, float? hintY)
        {
            if (!Busy.Add(player.NetworkId)) { Notice.Send(player, "Wait, you are still teleporting."); return; }
            Plugin.Instance.StartCoroutine(Run(player, pc, x, z, hintY));
        }

        private static IEnumerator Run(ModPlayer player, PlayerController pc, float x, float z, float? hintY)
        {
            var holder = new GameObject[1];
            string result = null;
            var co = Go(pc, x, z, hintY, holder);
            while (true)
            {
                bool more;
                try { more = co.MoveNext(); }
                catch (Exception e) { LogOnce(e); result = "Something went wrong, so you stayed where you were."; break; }
                if (!more) break;
                if (co.Current is string s) { result = s; break; }
                yield return co.Current;
            }
            if (holder[0] != null) UnityEngine.Object.Destroy(holder[0], 2f);
            Busy.Remove(player.NetworkId);
            Notice.Send(player, result == "" ? "Teleported." : result);
        }

        // Yields null or Wait objects while working. A yielded string ends it: "" for success, otherwise the refusal.
        private static IEnumerator Go(PlayerController pc, float x, float z, float? hintY, GameObject[] holder)
        {
            string why = Blocked(pc);
            if (why != null) { yield return why; yield break; }
            ComputeMask(pc);
            var ch = pc.GetPlayerCharacter();

            var w = ReadWalls();
            float cx = Mathf.Clamp(x, w.MinX + WallMargin, w.MaxX - WallMargin);
            float cz = Mathf.Clamp(z, w.MinZ + WallMargin, w.MaxZ - WallMargin);

            var load = LoadAt(cx, cz, holder);
            while (load.MoveNext()) yield return load.Current;

            bool found = TryPick(cx, cz, hintY, w, out var pick);
            for (int i = 0; i < 3 && !found; i++)
            {
                yield return new WaitForSecondsRealtime(1f);
                found = TryPick(cx, cz, hintY, w, out pick);
            }
            if (!found) { yield return "Nothing to stand on there."; yield break; }

            // Things may have changed while the target loaded (up to WaitTimeout).
            why = Blocked(pc);
            if (why == null && !Rules.On(Rule.Teleport)) why = "Teleporting isn't allowed in this world.";
            if (why != null) { yield return why; yield break; }

            float chosen = pick.P.y;
            if (WaterAt(pick.P.x, pick.P.z, chosen + 0.1f, out float wy, out bool deep))
            {
                if (deep && !Rules.On(Rule.NoWaterDeath)) { yield return "That spot is deep water, you would drown."; yield break; }
                chosen = wy;
            }

            // Out of a seat first. On the host the exit usually lands at once; give it a few frames, then refuse if the seat is locked
            // (taxi, news and quiz jobs, the magic carpet and others lock theirs).
            var inter = pc.GetPlayerControllerInteractor();
            if (inter != null && Entered(inter) != null)
            {
                inter.ForceRequestExit();
                for (int f = 0; f < 15 && Entered(inter) != null; f++) yield return null;
                if (Entered(inter) != null) { yield return "You can't leave that seat right now."; yield break; }
                if (pc == null || ch == null) { yield return "You can't teleport right now."; yield break; }
            }

            // Noclip drags the hip back to its own body through a joint, so switch it off for the move and on again after:
            // switching on rebuilds that body at the new spot.
            var move = ch.GetPlayerCharacterMovement();
            bool noclip = move != null && move.IsNoClipEnabled();
            if (noclip) move.SetNoClipEnabled(false);
            NoLoadingDelay();
            ch.SetPlayerPositionAndRotation(new Vector3(pick.P.x, chosen + 0.15f, pick.P.z), ch.GetPlayerTransform().rotation, true);
            if (noclip) move.SetNoClipEnabled(true);
            yield return "";
        }

        /// <summary>Why this player can't teleport now, or null.</summary>
        private static string Blocked(PlayerController pc)
        {
            if (pc == null) return "You can't teleport right now.";
            var ch = pc.GetPlayerCharacter();
            if (ch == null || ch.IsDead()) return "You can't teleport while you are dead.";
            var rag = ch.GetRagdollController();
            if (rag != null && rag.IsKnockedout()) return "You can't teleport while you are knocked out.";
            if (InCutscene(ch) || !pc.IsAllowedToRespawn()) return "You can't teleport right now.";
            return null;
        }

        // Games before 1.0 have neither member: no cutscene check (respawn rules still apply) and no loading-delay skip.
        private static bool noCutsceneCheck, noLoadingDelay;

        internal static bool InCutscene(PlayerCharacter ch)
        {
            if (noCutsceneCheck) return false;
            try { return InCutsceneDirect(ch); }
            catch (MissingMethodException) { noCutsceneCheck = true; Plugin.L.LogInfo("Teleport: this game has no cutscene check (before 1.0); the respawn rule alone decides."); return false; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool InCutsceneDirect(PlayerCharacter ch) => ch.IsInCutscene();

        private static void NoLoadingDelay()
        {
            if (noLoadingDelay) return;
            try { NoLoadingDelayDirect(); }
            catch (MissingMethodException) { noLoadingDelay = true; Plugin.L.LogInfo("Teleport: this game can't skip the loading delay (before 1.0)."); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void NoLoadingDelayDirect() => UnitySingleton<GameInstance>.Instance.ForceNoLoadingDelay();

        // Ring offsets around the target, nearest first: a flat, open surface close by beats a roof slope at the exact spot.
        private static readonly Vector2[] Ring = BuildRing();

        private static Vector2[] BuildRing()
        {
            var list = new List<Vector2>();
            foreach (float r in new[] { 3f, 6f })
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI / 4f;
                    list.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
                }
            return list.ToArray();
        }

        /// <summary>
        /// Picks where to land. At the target column: the highest usable surface (at or below the hint plus 3 m when a height
        /// was given). If that isn't flat (normal y under 0.9), the nearest column in two rings (3 m, 6 m) whose pick is flat wins;
        /// with none, the target's own pick stays.
        /// </summary>
        private static bool TryPick(float cx, float cz, float? hintY, Walls w, out Surf pick)
        {
            bool atTarget = PickColumn(cx, cz, hintY, w, out pick);
            if (atTarget && pick.N.y >= 0.9f) return true;
            foreach (var o in Ring)
            {
                float x = Mathf.Clamp(cx + o.x, w.MinX + WallMargin, w.MaxX - WallMargin);
                float z = Mathf.Clamp(cz + o.y, w.MinZ + WallMargin, w.MaxZ - WallMargin);
                if (PickColumn(x, z, hintY, w, out var p) && p.N.y >= 0.9f) { pick = p; return true; }
            }
            return atTarget;
        }

        private static bool PickColumn(float x, float z, float? hintY, Walls w, out Surf pick)
        {
            pick = default;
            var usable = new List<Surf>();
            foreach (var s in Measure(x, z).OrderByDescending(s => s.P.y))
            {
                if (s.P.y >= w.Ceil - 2f || s.P.y <= w.Floor + 2f || s.N.y < 0.3f) continue;
                if (!CapsuleFree(s.P.x, s.P.y, s.P.z) || CoveredAbove(s.P.x, s.P.y, s.P.z)) continue;
                usable.Add(s);
            }
            if (usable.Count == 0) return false;
            pick = usable[0];
            if (hintY.HasValue)
                foreach (var s in usable) if (s.P.y <= hintY.Value + 3f) { pick = s; break; }
            // Land on the column's centre line, not on the sphere's contact point.
            pick.P = new Vector3(x, pick.P.y, z);
            return true;
        }

        // ---- world checks (ported from the probe) ----

        private struct Surf { public Vector3 P; public Vector3 N; }
        private struct Walls { public float MinX, MaxX, MinZ, MaxZ, Ceil, Floor; }

        private static int Mask => playerMask != 0 ? playerMask : LayerMask.GetMask(FallbackLayers);

        private static void ComputeMask(PlayerController pc)
        {
            var ch = pc.GetPlayerCharacter();
            if (ch == null) return;
            var layers = new SortedSet<int>();
            foreach (var c in ch.GetComponentsInChildren<Collider>()) if (!c.isTrigger) layers.Add(c.gameObject.layer);
            if (layers.Count == 0) return;
            int mask = 0;
            for (int l = 0; l < 32; l++)
                foreach (int pl in layers)
                    if (!Physics.GetIgnoreLayerCollision(pl, l)) { mask |= 1 << l; break; }
            playerMask = mask;
        }

        /// <summary>
        /// The play area from the scene's WorldBounds boxes. The island has one set. Space has a main area and a lower one stacked
        /// below it (its "top" boxes sit at y 750 and around -1000), so only the band around y 0 counts: the lowest ceiling above 0,
        /// the highest floor below 0, and the walls nearest that height.
        /// </summary>
        private static Walls ReadWalls()
        {
            var w = new Walls { MinX = -1495f, MaxX = 1495f, MinZ = -1495f, MaxZ = 1495f, Ceil = 495f, Floor = float.NegativeInfinity };
            var root = GameObject.Find("WorldBounds");
            if (root == null) return w;
            float ceil = float.PositiveInfinity, floor = float.NegativeInfinity;
            float dMinX = float.MaxValue, dMaxX = float.MaxValue, dMinZ = float.MaxValue, dMaxZ = float.MaxValue;
            foreach (var c in root.GetComponentsInChildren<Collider>())
            {
                var b = c.bounds; var n = c.name.ToLowerInvariant();
                // How far the box is from y 0 vertically: 0 when it spans it.
                float d = b.min.y > 0f ? b.min.y : b.max.y < 0f ? -b.max.y : 0f;
                if (n == "left" || n == "right")
                {
                    if (b.center.x < 0) { if (d < dMinX) { dMinX = d; w.MinX = b.max.x; } }
                    else if (d < dMaxX) { dMaxX = d; w.MaxX = b.min.x; }
                }
                else if (n == "forward" || n == "back")
                {
                    if (b.center.z < 0) { if (d < dMinZ) { dMinZ = d; w.MinZ = b.max.z; } }
                    else if (d < dMaxZ) { dMaxZ = d; w.MaxZ = b.min.z; }
                }
                else if (n == "top") { if (b.min.y > 0f && b.min.y < ceil) ceil = b.min.y; }
                else if (n == "bottom") { if (b.max.y < 0f && b.max.y > floor) floor = b.max.y; }
            }
            if (!float.IsInfinity(ceil)) w.Ceil = ceil;
            w.Floor = floor;
            return w;
        }

        private static bool IsIgnored(Collider c) =>
            c == null || InWorldBounds(c.transform) || c.GetComponentInParent<PlayerCharacter>() != null;

        private static bool InWorldBounds(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name == "WorldBounds") return true;
            return false;
        }

        private static List<Surf> Measure(float x, float z)
        {
            var list = new List<Surf>();
            foreach (var h in Physics.SphereCastAll(new Vector3(x, 10000f, z), Radius, Vector3.down, 20000f, Mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (IsIgnored(h.collider) || h.distance <= 0f) continue;
                list.Add(new Surf { P = h.point, N = h.normal });
            }
            return list;
        }

        private static bool CapsuleFree(float x, float y, float z)
        {
            var p1 = new Vector3(x, y + Radius + Lift, z);
            var p2 = new Vector3(x, y + Height - Radius, z);
            foreach (var c in Physics.OverlapCapsule(p1, p2, Radius, Mask, QueryTriggerInteraction.Ignore))
                if (!IsIgnored(c)) return false;
            return true;
        }

        private static bool CoveredAbove(float x, float y, float z)
        {
            bool old = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try
            {
                foreach (var h in Physics.RaycastAll(new Vector3(x, y + 0.05f, z), Vector3.up, 30f, Mask, QueryTriggerInteraction.Ignore))
                    if (!IsIgnored(h.collider)) return true;
            }
            finally { Physics.queriesHitBackfaces = old; }
            return false;
        }

        private static bool WaterAt(float x, float z, float minAbove, out float surfaceY, out bool deep)
        {
            surfaceY = float.NegativeInfinity; deep = false;
            bool found = false;
            foreach (var h in Physics.RaycastAll(new Vector3(x, 10000f, z), Vector3.down, 20000f, ~0, QueryTriggerInteraction.Collide))
            {
                if (!h.collider.isTrigger) continue;
                var water = h.collider.GetComponentInParent<global::Water>();
                if (h.collider.GetComponent<WaterTrigger>() == null && water == null) continue;
                float top = h.collider.bounds.max.y;
                if (top > surfaceY && top >= minAbove)
                {
                    surfaceY = top; found = true;
                    deep = water != null && water.IsDeep();
                }
            }
            return found;
        }

        private static IEnumerator LoadAt(float x, float z, GameObject[] holder)
        {
            var go = new GameObject("CheatsMenu teleport chunk loader");
            go.transform.position = new Vector3(x, 0f, z);
            go.AddComponent<WorldKeepChunkLoadedLock>();
            holder[0] = go;
            var wm = UnityEngine.Object.FindObjectOfType<WorldManager>();
            if (wm != null)
            {
                var chunk = WorldManager.WorldToChunkSpace(new Vector3(x, 0f, z));
                if (wm.IsChunkValid(chunk))
                {
                    float t0 = Time.realtimeSinceStartup;
                    while (!wm.IsSceneChunkLoaded(chunk) && Time.realtimeSinceStartup - t0 <= WaitTimeout) yield return null;
                }
            }
            var tm = UnityEngine.Object.FindObjectOfType<WobblyTerrainManager>();   // Instance would create one where none exists
            if (tm == null) yield break;
            yield return null;
            tm.UpdateTerrains();
            yield return null;
            float t1 = Time.realtimeSinceStartup;
            while (!tm.HasFinishedLoadingTerrain() && Time.realtimeSinceStartup - t1 <= WaitTimeout) yield return null;
            yield return null;
        }

        private static void LogOnce(Exception e)
        {
            if (failedLogged) return;
            failedLogged = true;
            Plugin.L.LogError("Teleport failed: " + e);
        }
    }
}
