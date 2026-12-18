// The Cheats Menu, reached by name. Nothing here is compiled against the mod: its types are internal, and this one DLL has to
// run beside 0.5.0, beside 0.4.0 (pairings F and G) and with no Cheats Menu at all (pairings D and E). Every member used
// here exists with the same name and signature in 0.4.0 and 0.5.0, except Travel.Request (see TravelRequest).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using ModdingToolkit;
using UnityEngine;

namespace CheatsNetTest
{
    internal static class Cm
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static BaseUnityPlugin Plugin { get; private set; }
        internal static Assembly Asm { get; private set; }
        internal static Version Version { get; private set; }
        internal static bool Present => Plugin != null;
        /// <summary>0.5.0 and later: notices go to the feed, travel goes through the toolkit's ModWorld.Travel.</summary>
        internal const string Guid = "cwan.cheatsmenu";
        internal static int ShownPresents(ModPlayer p) => (int)Call("Presents", "ShownCount", p);
        internal static bool IsNew => Present && Version >= new Version(0, 5, 0);
        internal static string[] RuleNames = new string[0];

        // Notices the mod showed on this machine (Notice.Display) and sent from this one, the host (Notice.Send).
        internal struct Note { internal uint Id; internal string Text; internal float At; }
        internal static readonly List<Note> Shown = new List<Note>();
        internal static readonly List<Note> Sent = new List<Note>();

        internal static void Init()
        {
            if (Present || !Chainloader.PluginInfos.TryGetValue(Guid, out var pi) || pi.Instance == null) return;
            Plugin = pi.Instance;
            Asm = Plugin.GetType().Assembly;
            Version = pi.Metadata.Version;
            RuleNames = Enum.GetNames(T("Rule"));
        }

        internal static Type T(string name) => Asm?.GetType("CheatsMenu." + name) ?? throw new MissingMemberException("CheatsMenu." + name);

        private static MethodInfo M(string type, string name, int? args = null)
        {
            foreach (var m in T(type).GetMethods(S))
                if (m.Name == name && (args == null || m.GetParameters().Length == args)) return m;
            throw new MissingMethodException("CheatsMenu." + type + "." + name);
        }

        private static object Call(string type, string name, params object[] args) => M(type, name, args.Length).Invoke(null, args);

        private static object Prop(string type, string name) =>
            (T(type).GetProperty(name, S) ?? throw new MissingMemberException(type + "." + name)).GetValue(null);

        private static object Field(string type, string name) =>
            (T(type).GetField(name, S) ?? throw new MissingFieldException(type, name)).GetValue(null);

        /// <summary>Records every notice the mod sends (host) and shows (this machine), so a case can say "none" or "exactly one".</summary>
        internal static void Patch(Harmony h)
        {
            if (!Present) return;
            var pre = new HarmonyMethod(typeof(Cm), nameof(SendPrefix));
            h.Patch(AccessTools.Method(T("Notice"), "Send"), prefix: pre);
            h.Patch(AccessTools.Method(T("Notice"), "Display"), prefix: new HarmonyMethod(typeof(Cm), nameof(DisplayPrefix)));
        }

        private static void SendPrefix(ModPlayer __0, string __1) =>
            Sent.Add(new Note { Id = __0 != null ? __0.NetworkId : 0, Text = __1, At = Time.realtimeSinceStartup });

        private static void DisplayPrefix(uint __0, string __1) =>
            Shown.Add(new Note { Id = __0, Text = __1, At = Time.realtimeSinceStartup });

        // ---- rules ----

        internal static object RuleOf(string name) => Enum.Parse(T("Rule"), name);
        internal static bool On(string rule) => (bool)Call("Rules", "On", RuleOf(rule));
        internal static bool Loaded => Present && (bool)Prop("Rules", "Loaded");
        internal static bool Activated => Present && (bool)Prop("Rules", "Activated");
        internal static WorldConfigFile File => Present ? (WorldConfigFile)Prop("Rules", "File") : null;
        internal static WorldSetting<bool> Setting(string rule) => (WorldSetting<bool>)Call("Rules", "Setting", RuleOf(rule));
        internal static bool IsAllowRule(string rule) => (bool)Call("Rules", "IsAllowRule", RuleOf(rule));
        internal static string RuleName(string rule) => (string)Call("Rules", "Name", RuleOf(rule));
        internal static string Unavailable(string rule) => (string)Call("Rules", "Unavailable", RuleOf(rule));
        internal static string Bits() => string.Concat(RuleNames.Select(r => On(r) ? '1' : '0'));
        internal static string SettingBits() => string.Concat(RuleNames.Select(r => Setting(r)?.Value == true ? '1' : '0'));

        internal static string[] Allowed => ((IEnumerable)Field("Rules", "Allowed")).Cast<object>().Select(o => o.ToString()).ToArray();
        internal static string[] ForEveryone => ((IEnumerable)Field("Rules", "ForEveryone")).Cast<object>().Select(o => o.ToString()).ToArray();

        // ---- requests (the same calls the menu and the console make) ----

        internal static void RequestCoords(ModPlayer p, Vector3 v) => Call("Teleport", "RequestCoords", p, v);
        internal static void RequestMarker(ModPlayer p) => Call("Teleport", "RequestMarker", p);
        internal static void RequestTime(ModPlayer p, float hour) => Call("TimeWeather", "RequestTime", p, hour);
        internal static void RequestWeather(ModPlayer p, int index) => Call("TimeWeather", "RequestWeather", p, index);
        internal static List<string> WeatherNames() => (List<string>)Call("TimeWeather", "WeatherNames");
        internal static string SetBoost(ModPlayer p, bool speed, float target) => (string)Call("SandboxCheats", "SetBoost", p, speed, target);
        internal static string ToggleNoclip(ModPlayer p) => (string)Call("SandboxCheats", "ToggleNoclip", p);
        internal static string Clear(ModPlayer p) => (string)Call("SandboxCheats", "Clear", p);
        internal static string Spawn(ModPlayer p, object prop) => (string)Call("SandboxCheats", "Spawn", p, prop);
        internal static string Give(ModPlayer p, int amount) => (string)Call("AddMoney", "Give", p, amount);
        internal static void NoticeShow(ModPlayer p, string text) => Call("Notice", "Show", p, text);
        internal static void NoticeSend(ModPlayer p, string text) => Call("Notice", "Send", p, text);
        internal static float ShownSpeed(ModPlayer p) => (float)Call("SandboxState", "ShownSpeed", p);
        internal static float ShownJump(ModPlayer p) => (float)Call("SandboxState", "ShownJump", p);
        internal static bool ShownNoclip(ModPlayer p) => (bool)Call("SandboxState", "ShownNoclip", p);

        /// <summary>Travel.Request(player): 0.5.0 has (player, out asked); 0.4.0 has (player). Returns why not, or null.</summary>
        internal static string TravelRequest(ModPlayer p)
        {
            var m = M("Travel", "Request");
            var args = m.GetParameters().Length == 2 ? new object[] { p, false } : new object[] { p };
            return (string)m.Invoke(null, args);
        }

        // ---- the mod's tables ----

        /// <summary>Sandbox state as the mod holds it: the live speed, jump and noclip it has for a player id (the host's table on a client).</summary>
        internal static bool ViewOf(uint networkId, out float speed, out float jump, out bool noclip)
        {
            speed = jump = 1f; noclip = false;
            IDictionary d;
            try { d = (IDictionary)Field("SandboxState", "view"); } catch (MissingMemberException) { return false; }
            if (!d.Contains(networkId)) return false;
            object v = d[networkId];
            var t = v.GetType();
            speed = (float)t.GetField("Speed", I).GetValue(v);
            jump = (float)t.GetField("Jump", I).GetValue(v);
            noclip = (bool)t.GetField("Noclip", I).GetValue(v);
            return true;
        }

        /// <summary>The host's stored boosts: how many entries exist for this machine and local player, and the speed stored.</summary>
        internal static int ChosenCount => ((IDictionary)Field("SandboxState", "chosen")).Count;

        internal static bool Chosen(ModPlayer p, out float speed, out float jump)
        {
            speed = jump = 1f;
            IDictionary d;
            try { d = (IDictionary)Field("SandboxState", "chosen"); } catch (MissingMemberException) { return false; }   // the old release keeps no such table
            long key = ((long)p.ConnectionId << 32) | (uint)p.LocalPlayerId;
            if (!d.Contains(key)) return false;
            object c = d[key];
            speed = (float)c.GetType().GetField("Speed", I).GetValue(c);
            jump = (float)c.GetType().GetField("Jump", I).GetValue(c);
            return true;
        }

        /// <summary>Teleport.Markers: the marker x/z the mod has for a controller.</summary>
        internal static bool Marker(object controller, out Vector3 at)
        {
            at = default;
            var d = (IDictionary)Field("Teleport", "Markers");
            if (controller == null || !d.Contains(controller)) return false;
            at = (Vector3)d[controller];
            return true;
        }

        internal static int BusyCount => ((IEnumerable)Field("Teleport", "Busy")).Cast<object>().Count();

        internal struct Thing { internal string Group, Name, Key; internal object Prop; }

        internal static List<Thing> SpawnEntries()
        {
            var list = new List<Thing>();
            foreach (var e in (IEnumerable)Call("SpawnCatalog", "Entries"))
            {
                var t = e.GetType();
                list.Add(new Thing
                {
                    Group = t.GetField("Group", I).GetValue(e) as string ?? "",
                    Name = t.GetField("Name", I).GetValue(e) as string,
                    Key = t.GetField("Key", I).GetValue(e) as string,
                    Prop = t.GetField("Prop", I).GetValue(e),
                });
            }
            return list;
        }

        /// <summary>SpaceVehicles.Offered(): the names offered here now (empty when the host hasn't said it accepts them, or not in Space).</summary>
        internal static List<KeyValuePair<string, object>> Offered()
        {
            var list = new List<KeyValuePair<string, object>>();
            foreach (var kv in (IEnumerable)Call("SpaceVehicles", "Offered"))
            {
                var t = kv.GetType();
                list.Add(new KeyValuePair<string, object>((string)t.GetProperty("Key").GetValue(kv), t.GetProperty("Value").GetValue(kv)));
            }
            return list;
        }

        // ---- shop unlocks (private catalog of the mod) ----

        /// <summary>Entries of ShopUnlocks.Match(kind): clothes assets (kind 0 = clothes, 1 = vehicles) the game has and the shops sell.</summary>
        internal static List<object> UnlockFound(int kind)
        {
            var match = M("ShopUnlocks", "Match", 1);
            object cat = match.Invoke(null, new object[] { Enum.ToObject(match.GetParameters()[0].ParameterType, kind) });
            var found = (IEnumerable)cat.GetType().GetField("Found", I).GetValue(cat);
            return found.Cast<object>().ToList();
        }

        internal static object UnlockClothing(object entry) => entry.GetType().GetField("Clothing", I).GetValue(entry);
    }
}
