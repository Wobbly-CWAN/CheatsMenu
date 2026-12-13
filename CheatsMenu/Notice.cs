using System.Collections.Generic;
using System.IO;
using ModdingToolkit;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Short messages for one player ("Teleport: nothing to stand on there"). Shown at the top of their Cheats page for
    /// 15 s, and printed to the console. The host calls <see cref="Send"/>; remote players get it over the channel.
    /// </summary>
    internal static class Notice
    {
        private const byte Msg = 1;
        private const float ShowFor = 15f;
        private static readonly Dictionary<uint, KeyValuePair<string, float>> last = new Dictionary<uint, KeyValuePair<string, float>>();

        internal static void Init() => Channel.On(Msg, OnMessage);

        /// <summary>Host side: tell this player something. Works for local and remote players.</summary>
        internal static void Send(ModPlayer player, string text)
        {
            if (player == null || string.IsNullOrEmpty(text)) return;
            uint id = player.NetworkId;
            var peer = Channel.PeerOf(player);
            // A remote player whose peer is gone (left mid-request) or not ready gets nothing, rather than the host's own console.
            if (!player.IsLocal && peer == null) return;
            Channel.To(peer, Msg, w => { w.Write(id); w.Write(text); });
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
            ModConsole.Print(text);
            foreach (var p in Net.LocalPlayers) if (p.NetworkId == id) ModMenu.Refresh(p);
        }

        /// <summary>Adds the player's recent notice, if any, as a text row.</summary>
        internal static void AddRows(MenuPage menu)
        {
            if (menu.Player == null || !last.TryGetValue(menu.Player.NetworkId, out var n)) return;
            if (Time.unscaledTime - n.Value <= ShowFor) menu.Text(n.Key);
        }
    }
}
