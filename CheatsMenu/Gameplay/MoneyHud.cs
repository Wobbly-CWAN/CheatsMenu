using ModdingToolkit;
using BepInEx.Logging;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// With infinite money on, the money counter at the top right shows ∞ for local players instead of their balance.
    /// The game writes the counter in UIPlayerBasedGameplayMoney.MoneyChanged(int); a postfix replaces the text. When the rule
    /// changes, every counter is rewritten at once. If the counter's font has no ∞, a sideways 8 in the game's own font stands in.
    /// </summary>
    internal static class MoneyHud
    {
        private const string Infinity = "∞";
        // The counter's font (Lavi SDF on 1.2) has ∞, but at its own size it's about half as tall as the digits.
        private const string BigInfinity = "<size=160%>∞</size>";
        private const string SidewaysEight = "<rotate=90>8</rotate>";

        private static MethodInfo MoneyChanged;
        private static readonly Dictionary<TMP_FontAsset, bool> HasInfinity = new Dictionary<TMP_FontAsset, bool>();

        internal static void Init(Harmony harmony)
        {
            var hud = typeof(UIPlayerBasedGameplayMoney);
            MoneyChanged = AccessTools.Method(hud, "MoneyChanged", new[] { typeof(int) }) ?? throw new MissingMethodException("UIPlayerBasedGameplayMoney.MoneyChanged(int)");
            TextOf(null); PlayerOf(null);   // the private fields: a build without them fails here
            Hook.Patch(harmony, MoneyChanged, postfix: new HarmonyMethod(typeof(MoneyHud), nameof(MoneyChangedPostfix)));
            Rules.Changed += (r, on) => { if (r == Rule.InfiniteMoney) RefreshAll(); };
        }

        private static void MoneyChangedPostfix(UIPlayerBasedGameplayMoney __instance)
        {
            try
            {
                var text = TextOf(__instance);
                if (!text) return;
                var pc = PlayerOf(__instance);
                if (!Rules.On(Rule.InfiniteMoney) || pc == null || !pc.IsLocal()) { RestoreSizing(text); return; }
                FixSize(text);
                text.text = Symbol(text);
            }
            catch (Exception e) { LogOnce(e); }
        }

        // If the counter shrinks its text to fit, a bigger ∞ is shrunk straight back. While ∞ shows, keep the size the digits had.
        private static readonly Dictionary<TMP_Text, bool> SavedAutoSizing = new Dictionary<TMP_Text, bool>();
        private static bool loggedSizing;

        private static void FixSize(TMP_Text text)
        {
            if (SavedAutoSizing.ContainsKey(text)) return;
            if (!loggedSizing)
            {
                loggedSizing = true;
                Plugin.L.LogInfo($"Money counter: auto size {text.enableAutoSizing} ({text.fontSizeMin}-{text.fontSizeMax}), size {text.fontSize}, rich text {text.richText}.");
            }
            SavedAutoSizing[text] = text.enableAutoSizing;
            if (!text.enableAutoSizing) return;
            float size = text.fontSize;
            text.enableAutoSizing = false;
            text.fontSize = size;
        }

        private static void RestoreSizing(TMP_Text text)
        {
            if (!SavedAutoSizing.TryGetValue(text, out bool auto)) return;
            SavedAutoSizing.Remove(text);
            text.enableAutoSizing = auto;
        }

        /// <summary>Rewrites every counter in the scene (the game's own MoneyChanged runs, then the postfix), and shows it for a moment.</summary>
        private static void RefreshAll()
        {
            try
            {
                foreach (var hud in Resources.FindObjectsOfTypeAll<UIPlayerBasedGameplayMoney>())
                {
                    if (!hud || !hud.gameObject.scene.IsValid()) continue;   // skip prefabs
                    var pc = PlayerOf(hud);
                    if (pc == null || !pc.IsLocal()) continue;
                    var emp = pc.GetPlayerControllerEmployment();
                    if (!emp) continue;
                    Rewrite(hud, emp.GetLocalMoney());
                    if (hud.isActiveAndEnabled) hud.Show();
                }
            }
            catch (Exception e) { LogOnce(e); }
        }

        // The counter's private members, plain C# in their own methods (D50: a build without them fails where they're compiled).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static TextMeshProUGUI TextOf(UIPlayerBasedGameplayMoney hud) => hud != null ? hud.moneyText : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerController PlayerOf(UIPlayerBasedGameplayMoney hud) => hud != null ? hud.playerController : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Rewrite(UIPlayerBasedGameplayMoney hud, int money) => hud.MoneyChanged(money);

        private static string Symbol(TMP_Text text)
        {
            var font = text.font;
            if (font == null) return Infinity;
            if (!HasInfinity.TryGetValue(font, out bool has))
            {
                try { has = FontHas(font, '∞'); }
                catch { has = false; }
                HasInfinity[font] = has;
                Plugin.L.LogInfo($"Money counter: font '{font.name}' {(has ? "has" : "has no")} ∞{(has ? "" : ", showing a sideways 8")}.");
            }
            if (!text.richText) return Infinity;
            return has ? BigInfinity : SidewaysEight;
        }

        // Its own method, so a TextMeshPro without this overload fails here, inside Symbol's try.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FontHas(TMP_FontAsset font, char c) => font.HasCharacter(c, true, true);

        private static void LogOnce(Exception e) => Plugin.L.LogOnce("money counter failed", "Money counter: " + e, LogLevel.Error);
    }
}
