using BepInEx.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// Time of day and weather, set on the host. Messages (client to host): 20 = time (uint networkId, float hour 0-24),
    /// 21 = weather (uint networkId, int index into the WeatherSystem's list).
    /// </summary>
    internal static class TimeWeather
    {
        private const byte MsgTime = 20, MsgWeather = 21;

        private static readonly string[] PresetNames = { "Morning (8 am)", "Noon", "Evening (6 pm)", "Night (10 pm)" };
        private static readonly float[] PresetHours = { 8f, 12f, 18f, 22f };

        internal static void Init(Harmony harmony)
        {
            // Nothing to patch: only public game calls. Fail early if the types are gone.
            if (typeof(DayNightCycle).GetMethod("SetTimeOfDay") == null) throw new MissingMethodException("DayNightCycle.SetTimeOfDay");
            if (typeof(WeatherSystem).GetMethod("ServerSetWeatherByIndex") == null) throw new MissingMethodException("WeatherSystem.ServerSetWeatherByIndex");
            // The weather call takes a float? (the expiry override), which can't be passed on Game Pass yet: weather is off there.
            if (Edition.NoNullableArgs != null) Rules.MarkUnavailable(Rule.Weather, "not available on Game Pass yet");
            Channel.On(MsgTime, OnTime);
            Channel.On(MsgWeather, OnWeather);
            ModConsole.Add(Plugin.Instance, "time", "time <hour 0-24>: set the time of day (an earlier time starts the next day)", TimeCommand);
            ModConsole.Add(Plugin.Instance, "weather", "weather <name or number>: set the weather (no argument lists them)", WeatherCommand);
        }

        internal static void AddMenuItems(MenuPage menu)
        {
            var player = menu.Player;
            if (player == null) return;
            // Space looks the same at every time (its time only moves asteroid showers and the day count), so the item stays out there.
            if (Rules.On(Rule.TimeOfDay) && !Where.InSpace())
                menu.AddSubMenu("Time of day", Icons.Time, page =>
                {
                    page.Info("An earlier time starts the next day, like sleeping.");
                    for (int i = 0; i < PresetNames.Length; i++)
                    {
                        float hour = PresetHours[i];
                        page.Button(PresetNames[i], () => RequestTime(player, hour));
                    }
                });
            // Space has a single weather; a list of one is no choice.
            if (Rules.On(Rule.Weather) && WeatherNames().Count >= 2)
                menu.AddSubMenu("Weather", Icons.Weather, page =>
                {
                    var names = WeatherNames();
                    if (names.Count == 0) { page.Text("No weather found."); return; }
                    for (int i = 0; i < names.Count; i++)
                    {
                        int index = i;
                        page.AddButton(names[i], Icons.ForWeather(names[i]), () => RequestWeather(player, index));
                    }
                });
        }

        // ---- time ----

        private static void RequestTime(ModPlayer player, float hour)
        {
            uint id = player.NetworkId;
            Channel.Request(MsgTime, w => { w.Write(id); w.Write(hour); });
        }

        private static void TimeCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player."); return; }
            if (!Rules.On(Rule.TimeOfDay)) { call.Error(Rules.Loaded ? "Changing the time isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?)."); return; }
            if (Where.InSpace()) { call.Error(SpaceTime); return; }
            if (!call.TryFloat(0, out float hour) || hour < 0f || hour > 24f) { call.Error("time <hour 0-24>, for example time 8."); return; }
            RequestTime(call.Player, hour);
        }

        private const string SpaceTime = "Space looks the same at every time of day, so the time can't be changed here.";

        // 0 degrees = 6 am, 90 = noon, 180 = 6 pm, 270 = midnight.
        private static float HourToDegrees(float hour) => ((hour - 6f) % 24f + 24f) % 24f * 15f;

        private static void OnTime(ModPeer from, BinaryReader r)
        {
            var player = Channel.Player(r.ReadUInt32());
            float hour = r.ReadSingle();
            if (!Net.IsAuthority || !Channel.Owns(from, player)) return;
            if (!Rules.On(Rule.TimeOfDay)) { Notice.Send(player, "Changing the time isn't allowed in this world."); return; }
            if (Where.InSpace()) { Notice.Send(player, SpaceTime); return; }
            if (float.IsNaN(hour) || hour < 0f || hour > 24f) { Notice.Send(player, "Pick an hour from 0 to 24."); return; }
            try
            {
                var d = DayNightCycle.Instance;
                if (!d) { Notice.Send(player, "There is no clock here."); return; }
                float degrees = HourToDegrees(hour);
                d.SetTimeOfDay(degrees);
                // GetTimeString is refreshed later by a worker thread; compute the new time's text directly.
                Notice.Send(player, "The time is now " + DayNightCycle.CalculateTimeString(degrees) + ".");
            }
            catch (Exception e) { LogOnce(e); Notice.Send(player, "That didn't work."); }
        }

        // ---- weather ----

        private static List<string> WeatherNames()
        {
            var list = new List<string>();
            try
            {
                if (!UnitySingleton<WeatherSystem>.InstanceExists) return list;
                var all = UnitySingleton<WeatherSystem>.Instance.GetAllWeatherData();
                if (all == null) return list;
                for (int i = 0; i < all.Length; i++)
                {
                    var so = all[i]?.data;
                    string n = so == null ? null : !string.IsNullOrEmpty(so.title) && so.title != "Unknown" ? so.title : so.name;
                    list.Add(string.IsNullOrEmpty(n) ? "Weather " + i : n);
                }
            }
            catch (Exception e) { LogOnce(e); }
            return list;
        }

        private static void RequestWeather(ModPlayer player, int index)
        {
            uint id = player.NetworkId;
            Channel.Request(MsgWeather, w => { w.Write(id); w.Write(index); });
        }

        private static void WeatherCommand(ConsoleCall call)
        {
            if (call.Player == null) { call.Error("No player."); return; }
            if (!Rules.On(Rule.Weather)) { call.Error(Rules.Loaded ? "Changing the weather isn't allowed in this world." : "This world's cheat rules haven't arrived (does the host have Cheats Menu?)."); return; }
            var names = WeatherNames();
            if (names.Count == 0) { call.Error("No weather found."); return; }
            string list = string.Join(", ", names.Select((n, i) => $"{i} {n}"));
            if (call.Args.Count == 0) { call.Reply("Weather: " + list); return; }
            string arg = string.Join(" ", call.Args).Trim();
            int index = -1;
            if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < names.Count) index = n;
            else
            {
                var exact = Enumerable.Range(0, names.Count).Where(i => names[i].Equals(arg, StringComparison.OrdinalIgnoreCase)).ToList();
                var part = Enumerable.Range(0, names.Count).Where(i => names[i].IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (exact.Count == 1) index = exact[0]; else if (part.Count == 1) index = part[0];
            }
            if (index < 0) { call.Error($"No single weather matches '{arg}'. Choose from: {list}"); return; }
            RequestWeather(call.Player, index);
        }

        private static void OnWeather(ModPeer from, BinaryReader r)
        {
            var player = Channel.Player(r.ReadUInt32());
            int index = r.ReadInt32();
            if (!Net.IsAuthority || !Channel.Owns(from, player)) return;
            if (!Rules.On(Rule.Weather)) { Notice.Send(player, "Changing the weather isn't allowed in this world."); return; }
            if (Edition.NoNullableArgs != null) { Notice.Send(player, "Changing the weather isn't available on Game Pass yet."); return; }
            try
            {
                var names = WeatherNames();
                if (index < 0 || index >= names.Count) { Notice.Send(player, "There is no such weather."); return; }
                UnitySingleton<WeatherSystem>.Instance.ServerSetWeatherByIndex(index, true);
                Notice.Send(player, "The weather is now " + names[index] + ".");
            }
            catch (Exception e) { LogOnce(e); Notice.Send(player, "That didn't work."); }
        }

        private static void LogOnce(Exception e) => Plugin.L.LogOnce("time/weather failed", "Time/weather failed: " + e, LogLevel.Error);
    }
}
