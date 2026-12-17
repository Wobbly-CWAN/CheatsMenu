using System.Collections.Generic;
using System.IO;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Short messages for one player ("Teleport: nothing to stand on there"). They show in that player's own view, in the feed at
    /// the left above the minimap (split-screen too), and in the console. The last one also stays as a line at the top of their
    /// Cheats page for 15 s, for when the menu is open over the feed. The host calls <see cref="Send"/>; remote players get it over
    /// the channel (not through ModNotify, so a client without toolkit 0.4.5 or on Cheats Menu 0.4.x still works with this host).
    /// Nothing here fires per frame; the feed also merges a repeated line into one.
    /// </summary>
    internal static class Notice
    {
        private const byte Msg = 1;
        private const float ShowFor = 15f;
        private const float FeedFor = 6f;
        private static readonly Dictionary<uint, KeyValuePair<string, float>> last = new Dictionary<uint, KeyValuePair<string, float>>();
        private static readonly ModNotifyOptions feedOptions = new ModNotifyOptions { Seconds = FeedFor };

        internal static void Init() => Channel.On(Msg, OnMessage);

        /// <summary>Host side: tell this player something. Works for local and remote players.</summary>
        internal static void Send(ModPlayer player, string text)
        {
            if (player == null || string.IsNullOrEmpty(text)) return;
            if (player.IsLocal) { Display(player.NetworkId, text); return; }
            // A remote player whose machine is gone (left mid-request) or not ready gets nothing, rather than the host's own screen.
            uint id = player.NetworkId;
            Channel.ToPlayer(player, Msg, w => { w.Write(id); w.Write(text); });
        }

        private static void OnMessage(ModPeer from, BinaryReader r)
        {
            if (!Channel.FromHost(from)) return;
            Display(r.ReadUInt32(), r.ReadString());
        }

        /// <summary>Shows a notice to a local player of this machine, with no host involved (things a player does to their own save).</summary>
        internal static void Show(ModPlayer player, string text)
        {
            if (player == null || !player.IsLocal || string.IsNullOrEmpty(text)) return;
            Display(player.NetworkId, text);
        }

        private static void Display(uint id, string text)
        {
            last[id] = new KeyValuePair<string, float>(text, Time.unscaledTime);
            Plugin.L.LogInfo($"[notice] {text}");
            bool shown = false;
            foreach (var p in Net.LocalPlayers)
            {
                if (p.NetworkId != id) continue;
                // The feed echoes the line to the console itself. If it can't show (no UI yet), the console gets it here.
                var r = ModNotify.Show(Plugin.Instance, p, ModNotifyPlace.Feed, text, feedOptions);
                shown = r == ModSendResult.RanHere;
                ModMenu.Refresh(p);
            }
            if (!shown) ModConsole.Print(text);
        }

        /// <summary>Adds the player's recent notice, if any, as a text row.</summary>
        internal static void AddRows(MenuPage menu)
        {
            if (menu.Player == null || !last.TryGetValue(menu.Player.NetworkId, out var n)) return;
            if (Time.unscaledTime - n.Value <= ShowFor) menu.Text(n.Key);
        }
    }
}
