using System;
using System.IO;
using System.Linq;
using BepInEx;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// The mod's one channel, with a type byte in front of every message (the toolkit's typed messages: [type][payload], the same
    /// bytes Cheats Menu 0.4.0 sent, so old and new machines still talk). Each feature owns a range of type bytes:
    /// 1-9 shared (Notice), 10-19 Teleport, 20-29 TimeWeather, 30-39 SandboxCheats.
    /// Rules themselves never go over it: the toolkit sends the host's per-world values to modded clients.
    /// </summary>
    internal static class Channel
    {
        private static ModChannel ch;

        internal static void Init(BaseUnityPlugin mod) => ch = Net.Channel(mod);

        /// <summary>Handles one message type. <c>from</c> is null when the message came from this machine (see <see cref="Request"/>).</summary>
        internal static void On(byte type, Action<ModPeer, BinaryReader> handler) => ch?.On(type, m => handler(m.From, m.Reader));

        /// <summary>Fires on the host when a modded client's channel is ready (send it its current state).</summary>
        internal static event Action<ModPeer> PeerJoined { add { if (ch != null) ch.PeerJoined += value; } remove { if (ch != null) ch.PeerJoined -= value; } }

        /// <summary>
        /// A request to the host. On the authority (host or offline) the handler runs right away, with <c>from</c> null
        /// (by the next frame when sent from inside a handler); on a client it goes over the wire.
        /// </summary>
        internal static void Request(byte type, Action<BinaryWriter> write) => Log(type, "the host", ch?.ToHost(type, write) ?? ModSendResult.NoChannel);

        /// <summary>Host to one machine.</summary>
        internal static void To(ModPeer to, byte type, Action<BinaryWriter> write) => Log(type, to?.ToString() ?? "a machine", ch?.To(to, type, write) ?? ModSendResult.NoChannel);

        /// <summary>Host to the machine a player is on; runs here for this machine's own players.</summary>
        internal static void ToPlayer(ModPlayer player, byte type, Action<BinaryWriter> write) => Log(type, player?.ToString() ?? "a player", ch?.ToPlayer(player, type, write) ?? ModSendResult.NoChannel);

        /// <summary>Host to every modded client. Nothing is sent offline.</summary>
        internal static void ToClients(byte type, Action<BinaryWriter> write)
        {
            if (ch == null || !Net.IsAuthority || Net.IsOffline) return;
            ch.ToClients(type, write);
        }

        /// <summary>Client side: a message really came from the host. Use in handlers of host-to-client messages.</summary>
        internal static bool FromHost(ModPeer from) => from == null ? Net.IsAuthority : from.IsHost && Net.IsOnlineClient;

        /// <summary>Host side: the player a request names belongs to the machine that sent it.</summary>
        internal static bool Owns(ModPeer from, ModPlayer player) =>
            player != null && (from == null ? player.IsLocal : !player.IsLocal && player.ConnectionId == from.ConnectionId);

        internal static ModPlayer Player(uint networkId) => Net.Players.FirstOrDefault(p => p.NetworkId == networkId);

        /// <summary>The usual outcomes (queued, ran here, no toolkit or channel on the other side) stay quiet; anything else is logged once per type and result.</summary>
        private static void Log(byte type, string to, ModSendResult r)
        {
            switch (r)
            {
                case ModSendResult.Queued:
                case ModSendResult.RanHere:
                case ModSendResult.NoSession:
                case ModSendResult.NoToolkit:
                case ModSendResult.NoChannel:
                case ModSendResult.NotReadyYet:
                    return;
            }
            Plugin.L.LogOnce($"channel send {type} {r}", $"Message type {type} to {to} wasn't sent: {r}");
        }
    }
}
