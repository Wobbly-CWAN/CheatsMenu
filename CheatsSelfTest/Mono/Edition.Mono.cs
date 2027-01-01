// The Steam (Mono) side of the few calls whose shape differs between the editions. Il2Cpp/Edition.Il2Cpp.cs has the same names.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;

namespace CheatsSelfTest
{
    internal static class Edition
    {
        /// <summary>A game list as a sequence for LINQ (a plain List here, an Il2CppSystem one on Game Pass).</summary>
        internal static IEnumerable<T> Seq<T>(List<T> l) => l ?? Enumerable.Empty<T>();

        /// <summary>A cast that gives null when the object isn't a T.</summary>
        internal static T As<T>(object o) where T : class => o as T;

        internal static void OnPreSave(Action a) => SaveGameManager.onPreSave += a;

        /// <summary>Hooks Unity's log (where the console's replies go); returns what <see cref="UnhookUnityLog"/> takes.</summary>
        internal static object HookUnityLog(Action<string> line)
        {
            Application.LogCallback cb = (msg, stack, type) => line(msg);
            Application.logMessageReceived += cb;
            return cb;
        }

        internal static void UnhookUnityLog(object token) => Application.logMessageReceived -= (Application.LogCallback)token;

        /// <summary>A game component seen as its real type (Game Pass wraps it as the declared type, so it needs the interop's Cast).</summary>
        internal static T Cast<T>(Component c) where T : Component => (T)c;

        internal static Component AddComponent(GameObject go, Type t) => go.AddComponent(t);

        /// <summary>Where <paramref name="cur"/> is in the weather list, or -1.</summary>
        internal static int IndexOf(WeatherData[] all, WeatherData cur) => Array.IndexOf(all, cur);

        /// <summary>The game's own weather call, as the mod makes it; the test puts the weather back with it.</summary>
        internal static void SetWeather(WeatherSystem w, int index) => w.ServerSetWeatherByIndex(index, true);

        /// <summary>The owner a FishingAwaitingCatchable keeps (any object; only compared, never called).</summary>
        internal static object Owner(object self) => self;

        /// <summary>A game object made without its constructor, for a call whose body a patch keeps from running; null where that can't be done.</summary>
        internal static T Uninitialized<T>() where T : class => (T)FormatterServices.GetUninitializedObject(typeof(T));
    }
}
