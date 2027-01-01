// Game Pass build of the mod's edition-specific calls (IL2CPP: the game's events and delegates are IL2CPP delegates, added
// through the interop's add_/remove_ methods). Mono/Edition.Mono.cs has the same names for Steam.
global using SpawnDone = Il2CppSystem.Action<HawkNetworking.HawkNetworkBehaviour>;

using System;
using HawkNetworking;
using Il2CppInterop.Runtime;
using ModdingToolkit;

namespace CheatsMenu
{
    internal static class Edition
    {
        // The game keeps the caller it's given until the clothes piece has loaded, so it lives as long as the mod.
        private static Il2CppSystem.Object caller;

        /// <summary>The caller the mod passes to the game's UnlockClothing: anything but a ClothesShop.</summary>
        internal static Il2CppSystem.Object UnlockCaller => caller ?? (caller = new Il2CppSystem.Object());

        /// <summary>UnlockClothing's caller parameter type.</summary>
        internal static readonly Type CallerType = typeof(Il2CppSystem.Object);

        /// <summary>Runs <paramref name="a"/> for every character the game assigns (GameInstance.onAssignedPlayerCharacter).</summary>
        internal static void OnAssignedCharacter(Action<PlayerCharacter> a) =>
            GameInstance.add_onAssignedPlayerCharacter(DelegateSupport.ConvertDelegate<GameInstance.OnAssignedPlayerCharacter>(a));

        /// <summary>The interop has the event's add method on every Game Pass build.</summary>
        internal static bool HasDataLoadedEvent => true;

        /// <summary>Subscribes to the controller's save-loaded event; the handle (the IL2CPP delegate) goes to the matching Off method.</summary>
        internal static object OnDataLoaded(PlayerController pc, Action<PlayerController, SavePlayerPersistentData> a)
        {
            var d = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<PlayerController, SavePlayerPersistentData>>(a);
            pc.add_onPersistentDataLoaded(d);
            return d;
        }

        /// <summary>Subscribes to the unlocker's present-collected event; the handle goes to the matching Off method.</summary>
        internal static object OnPresentCollected(PlayerControllerUnlocker u, Action<PlayerController, Guid> a)
        {
            Action<PlayerController, Il2CppSystem.Guid> m = (pc, g) => a(pc, g.ToGuid());
            var d = DelegateSupport.ConvertDelegate<PlayerControllerUnlocker.PlayerControllerUnlockerPresent>(m);
            u.onPresentCollected += d;   // a field of the game's delegate type: the interop's operator combines
            return d;
        }

        internal static void OffDataLoaded(PlayerController pc, object handle) =>
            pc.remove_onPersistentDataLoaded((Il2CppSystem.Action<PlayerController, SavePlayerPersistentData>)handle);

        internal static void OffPresentCollected(PlayerControllerUnlocker u, object handle) =>
            u.onPresentCollected -= (PlayerControllerUnlocker.PlayerControllerUnlockerPresent)handle;

        /// <summary>
        /// A game component seen as its real type. A patch's __instance and GetComponent results come wrapped as the declared
        /// type, so a C# cast to the derived game type throws here; the interop's Cast checks the IL2CPP class instead.
        /// </summary>
        internal static T Cast<T>(UnityEngine.Component c) where T : UnityEngine.Component => c.Cast<T>();

        /// <summary>A spawn callback that runs <paramref name="run"/> in place of the game's.</summary>
        internal static SpawnDone Wrap(Action<HawkNetworkBehaviour> run) => DelegateSupport.ConvertDelegate<SpawnDone>(run);

        /// <summary>Adds one of the mod's own MonoBehaviours to the plugin's object, registering the class in IL2CPP first.</summary>
        internal static T AddComponent<T>() where T : UnityEngine.MonoBehaviour
        {
            if (!Il2CppInterop.Runtime.Injection.ClassInjector.IsTypeRegisteredInIl2Cpp<T>()) Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<T>();
            return Plugin.Instance.gameObject.AddComponent<T>();
        }

        /// <summary>
        /// Game Pass: IL2CPP shares one native body between identical methods, so a patch on an empty method (a lone ret) would
        /// hook every method with the same code (the toolkit's achievement prefix crashed the game this way). Throws for one,
        /// so the feature that wanted it is off. Same test as the toolkit's GameCalls.NativeBodyEmpty.
        /// </summary>
        internal static void NeedBody(System.Reflection.MethodBase target)
        {
            if (!(target is System.Reflection.MethodInfo m)) return;
            var f = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
            var info = f == null ? IntPtr.Zero : (IntPtr)f.GetValue(null);
            if (info == IntPtr.Zero) return;
            var code = System.Runtime.InteropServices.Marshal.ReadIntPtr(info);   // Il2CppMethodInfo.methodPointer, the first field
            if (code == IntPtr.Zero) return;
            var b0 = System.Runtime.InteropServices.Marshal.ReadByte(code);
            if (b0 == 0xC3 || (b0 == 0xC2 && System.Runtime.InteropServices.Marshal.ReadInt16(code, 1) == 0))
                throw new NotSupportedException($"{m.DeclaringType?.Name}.{m.Name} has an empty body on Game Pass, which IL2CPP shares with other methods: it can't be patched");
        }

        // The game's call has a trailing float? (the expiry override). ModInterop leaves it at its default.
        private static readonly System.Reflection.MethodInfo SetWeatherMethod = ModInterop.Method(typeof(WeatherSystem), "ServerSetWeatherByIndex", typeof(int), typeof(bool));

        /// <summary>Whether this game has the call <see cref="SetWeather"/> makes.</summary>
        internal static bool CanSetWeather => SetWeatherMethod != null;

        /// <summary>Host: switches to the weather at <paramref name="index"/> of the WeatherSystem's list.</summary>
        internal static void SetWeather(WeatherSystem w, int index) => ModInterop.Call(SetWeatherMethod, w, index, true);

        /// <summary>
        /// Why a game call that takes a Nullable argument can't be made on this edition, or null when it can. Il2CppInterop
        /// passes a Nullable as a pointer to its boxed value, and a null or boxed-T one reaches the game as garbage (#240);
        /// patching such a method has the same problem when the patch calls the original.
        /// </summary>
        internal static readonly string NoNullableArgs = "Game Pass: Il2CppInterop can't pass Nullable arguments to the game yet (#240)";
    }
}
