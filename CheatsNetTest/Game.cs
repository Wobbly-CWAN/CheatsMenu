// Small readers of the game's state, shared by the host's cases and the client's steps.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;
using TMPro;
using UnityEngine;

namespace CheatsNetTest
{
    internal static class G
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Vectors travel in step arguments as "x;y;z" (step arguments themselves are split at "|").
        internal static string V(Vector3 v) => string.Join(";", v.x.ToString("R", Inv), v.y.ToString("R", Inv), v.z.ToString("R", Inv));
        internal static Vector3 PV(string s) { var a = s.Split(';'); return new Vector3(float.Parse(a[0], Inv), float.Parse(a[1], Inv), float.Parse(a[2], Inv)); }
        internal static string Show(Vector3 v) => string.Format(Inv, "({0:F1}, {1:F1}, {2:F1})", v.x, v.y, v.z);
        internal static string N(float f) => f.ToString("R", Inv);
        internal static float PF(string s) => float.Parse(s, Inv);
        internal static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        internal static PlayerController Pc(ModPlayer p) => p?.GameController as PlayerController;
        internal static PlayerCharacter Ch(ModPlayer p) { var pc = Pc(p); return pc ? pc.GetPlayerCharacter() : null; }
        internal static PlayerCharacterMovement Move(ModPlayer p) { var c = Ch(p); return c ? c.GetPlayerCharacterMovement() : null; }
        internal static Vector3 Pos(ModPlayer p) { var c = Ch(p); return c ? c.GetPlayerPosition() : Vector3.zero; }
        internal static ModPlayer Local(int index) => Net.LocalPlayers.FirstOrDefault(p => p.LocalIndex == index);
        internal static ModPlayer Remote => Net.Players.FirstOrDefault(p => !p.IsLocal);

        /// <summary>Real balance of a player (what is saved), not the shown one.</summary>
        internal static int Money(PlayerController pc)
        {
            var misc = pc ? pc.GetPlayerPersistentData()?.MiscData : null;
            return misc != null ? misc.money : -1;
        }

        internal static float Angle(float a, float b) { float d = Mathf.Abs(a - b) % 360f; return d > 180f ? 360f - d : d; }

        // ---- the player's feed (the toolkit's ModNotify view), read by transform names ----

        internal static List<string> Feed(PlayerController pc)
        {
            var list = new List<string>();
            var ext = pc ? pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas() : null;
            var view = ext ? ext.transform.Find($"ModNotify P{pc.GetLocalPlayerid() + 1} (ModdingToolkit)") : null;
            if (!view) return list;
            for (int i = 0; i < 16; i++)
            {
                var t = view.Find("Feed " + i);
                if (!t) break;
                if (!t.gameObject.activeSelf) continue;
                var tx = t.GetComponent<TMP_Text>();
                if (tx && tx.color.a > 0.01f) list.Add(tx.text);
            }
            return list;
        }

        // ---- spawned things ----

        internal static SandboxManager Sandbox => UnityEngine.Object.FindObjectOfType<SandboxManager>();

        internal static HashSet<uint> SpawnedIds()
        {
            var ids = new HashSet<uint>();
            var sm = Sandbox;
            var list = sm ? HarmonyLib.AccessTools.FieldRefAccess<SandboxManager, LinkedList<HawkNetworkBehaviour>>("spawnedObjects")(sm) : null;
            if (list != null)
                foreach (var b in list)
                    if (b && b.networkObject != null) ids.Add(b.networkObject.GetNetworkID());
            return ids;
        }

        internal static bool Exists(uint networkId) => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance.FindNetworkObject(networkId) != null;

        // ---- clock and weather ----

        internal static float TimeOfDay => DayNightCycle.InstanceExists ? DayNightCycle.Instance.GetTimeOfDay() : -1f;
        internal static int Day => DayNightCycle.InstanceExists ? DayNightCycle.Instance.GetDayNum() : -1;

        internal static int WeatherIndex()
        {
            if (!UnitySingleton<WeatherSystem>.InstanceExists) return -1;
            var ws = UnitySingleton<WeatherSystem>.Instance;
            return Array.IndexOf(ws.GetAllWeatherData(), ws.GetCurrentWeatherData());
        }

        internal static int WeatherCount => UnitySingleton<WeatherSystem>.InstanceExists ? UnitySingleton<WeatherSystem>.Instance.GetAllWeatherData().Length : 0;

        // ---- deep water (the self-test's raycast, for a character the host moved there) ----

        internal struct Spot { public float x, z, surfaceY, seabedY; public Water water; public float Depth => surfaceY - seabedY; }

        internal static bool TrySpot(float x, float z, float refY, out Spot s)
        {
            s = default;
            if (Mathf.Abs(x) > 1400f || Mathf.Abs(z) > 1400f) return false;
            var hits = Physics.RaycastAll(new Vector3(x, refY + 60f, z), Vector3.down, 500f, ~0, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            Water water = null; float surf = 0f;
            foreach (var h in hits)
            {
                if (water == null)
                {
                    var w = h.collider.GetComponentInParent<Water>();
                    if (w != null && w.IsDeep() && h.collider.isTrigger) { water = w; surf = h.point.y; continue; }
                }
                if (h.collider.isTrigger) continue;
                if (h.collider.attachedRigidbody != null || h.collider.GetComponentInParent<PlayerCharacter>() != null) continue;
                if (water == null) return false;
                s = new Spot { x = x, z = z, surfaceY = surf, seabedY = h.point.y, water = water };
                return s.Depth >= 4f;
            }
            return false;
        }

        internal static float HeadDepth(PlayerCharacterMovement m, Water w)
        {
            if (!m || !m.head || !w) return float.NaN;
            var a = w.GetWaterAnchorTransform();
            return a ? a.position.y - m.head.transform.position.y : float.NaN;
        }

        internal static void PlaceUnderwater(PlayerCharacter ch, Spot s, float headDepth)
        {
            var m = ch.GetPlayerCharacterMovement();
            float feetY = m ? m.GetCenterFeetPosition().y : ch.transform.position.y;
            float off = m && m.head ? m.head.transform.position.y - feetY : 1.6f;
            ch.SetPlayerPositionAndRotation(new Vector3(s.x, s.surfaceY - headDepth - off, s.z), ch.transform.rotation);
        }
    }
}
