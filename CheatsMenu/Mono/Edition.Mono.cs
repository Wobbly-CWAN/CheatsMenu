// Steam build of the mod's edition-specific calls (Mono: the game's events and delegates are .NET ones).
// Il2Cpp/Edition.Il2Cpp.cs has the same names for Game Pass.
global using SpawnDone = System.Action<HawkNetworking.HawkNetworkBehaviour>;

using System;
using HawkNetworking;

namespace CheatsMenu
{
    internal static class Edition
    {
        /// <summary>The caller the mod passes to the game's UnlockClothing: anything but a ClothesShop.</summary>
        internal static object UnlockCaller => Plugin.Instance;

        /// <summary>UnlockClothing's caller parameter type.</summary>
        internal static readonly Type CallerType = typeof(object);

        /// <summary>Runs <paramref name="a"/> for every character the game assigns (GameInstance.onAssignedPlayerCharacter).</summary>
        internal static void OnAssignedCharacter(Action<PlayerCharacter> a) => GameInstance.onAssignedPlayerCharacter += c => a(c);

        /// <summary>True when the game has the controller's save-loaded event (checked by name at start).</summary>
        internal static bool HasDataLoadedEvent => typeof(PlayerController).GetEvent("onPersistentDataLoaded") != null;

        /// <summary>Subscribes to the controller's save-loaded event; the handle goes to the matching Off method.</summary>
        internal static object OnDataLoaded(PlayerController pc, Action<PlayerController, SavePlayerPersistentData> a)
        {
            pc.onPersistentDataLoaded += a;
            return a;
        }

        /// <summary>Subscribes to the unlocker's present-collected event; the handle goes to the matching Off method.</summary>
        internal static object OnPresentCollected(PlayerControllerUnlocker u, Action<PlayerController, Guid> a)
        {
            PlayerControllerUnlocker.PlayerControllerUnlockerPresent d = (pc, g) => a(pc, g);
            u.onPresentCollected += d;
            return d;
        }

        internal static void OffDataLoaded(PlayerController pc, object handle) => pc.onPersistentDataLoaded -= (Action<PlayerController, SavePlayerPersistentData>)handle;
        internal static void OffPresentCollected(PlayerControllerUnlocker u, object handle) => u.onPresentCollected -= (PlayerControllerUnlocker.PlayerControllerUnlockerPresent)handle;

        /// <summary>A game component seen as its real type (a plain cast here; Game Pass needs the interop's Cast).</summary>
        internal static T Cast<T>(UnityEngine.Component c) where T : UnityEngine.Component => (T)c;

        /// <summary>A spawn callback that runs <paramref name="run"/> in place of the game's.</summary>
        internal static SpawnDone Wrap(Action<HawkNetworkBehaviour> run) => x => run(x);

        /// <summary>Adds one of the mod's own MonoBehaviours to the plugin's object.</summary>
        internal static T AddComponent<T>() where T : UnityEngine.MonoBehaviour => Plugin.Instance.gameObject.AddComponent<T>();

        /// <summary>Steam: every game method has a body of its own, so any can be patched.</summary>
        internal static void NeedBody(System.Reflection.MethodBase target) { }

        /// <summary>Whether this game has the call <see cref="SetWeather"/> makes.</summary>
        internal static bool CanSetWeather => true;

        /// <summary>Host: switches to the weather at <paramref name="index"/> of the WeatherSystem's list.</summary>
        internal static void SetWeather(WeatherSystem w, int index) => w.ServerSetWeatherByIndex(index, true);

        /// <summary>Why a game call that takes a Nullable argument can't be made on this edition, or null when it can.</summary>
        internal static readonly string NoNullableArgs = null;
    }
}
