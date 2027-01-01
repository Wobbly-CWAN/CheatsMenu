// The Game Pass (IL2CPP) side of the few calls whose shape differs between the editions. Mono/Edition.Mono.cs has the same names.
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace CheatsSelfTest
{
    internal static class Edition
    {
        /// <summary>A game list as a sequence for LINQ (an Il2CppSystem list here, a plain List on Steam).</summary>
        internal static IEnumerable<T> Seq<T>(Il2CppSystem.Collections.Generic.List<T> l)
        {
            if (l == null) yield break;
            foreach (var x in l) yield return x;
        }

        /// <summary>A cast that gives null when the object isn't a T (an interop object's own type is the game's, so `as` can't see it).</summary>
        internal static T As<T>(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => o?.TryCast<T>();

        internal static void OnPreSave(Action a) => SaveGameManager.onPreSave += DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(a);

        /// <summary>Hooks Unity's log (where the console's replies go); returns what <see cref="UnhookUnityLog"/> takes.</summary>
        internal static object HookUnityLog(Action<string> line)
        {
            var cb = DelegateSupport.ConvertDelegate<Application.LogCallback>(new Action<string, string, LogType>((msg, stack, type) => line(msg)));
            Application.add_logMessageReceived(cb);
            return cb;
        }

        internal static void UnhookUnityLog(object token) => Application.remove_logMessageReceived((Application.LogCallback)token);

        /// <summary>A game component seen as its real type (Game Pass wraps it as the declared type, so it needs the interop's Cast).</summary>
        internal static T Cast<T>(Component c) where T : Component => c.Cast<T>();

        internal static Component AddComponent(GameObject go, Type t) => go.AddComponent(Il2CppType.From(t));

        /// <summary>Where <paramref name="cur"/> is in the weather list, or -1 (compared by pointer: each read makes a new wrapper).</summary>
        internal static int IndexOf(WeatherData[] all, WeatherData cur) => cur == null ? -1 : Array.FindIndex(all, w => w != null && w.Pointer == cur.Pointer);

        private static readonly System.Reflection.MethodInfo SetWeatherMethod = ModdingToolkit.ModInterop.Method(typeof(WeatherSystem), "ServerSetWeatherByIndex", typeof(int), typeof(bool));

        /// <summary>The game's own weather call, as the mod makes it; the test puts the weather back with it.</summary>
        internal static void SetWeather(WeatherSystem w, int index) => ModdingToolkit.ModInterop.Call(SetWeatherMethod, w, index, true);

        /// <summary>The owner a FishingAwaitingCatchable keeps: it has to be a game object here.</summary>
        internal static Il2CppSystem.Object Owner(object self) => new Il2CppSystem.Object();

        /// <summary>An interop object needs a game object behind it: there is no uninitialized one on Game Pass.</summary>
        internal static T Uninitialized<T>() where T : class => null;
    }
}
