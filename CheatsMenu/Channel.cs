using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// The mod's one channel, with a type byte in front of every message. Each feature owns a range of type bytes:
    /// 1-9 shared (Notice), 10-19 Teleport, 20-29 TimeWeather, 30-39 SandboxCheats.
    /// Rules themselves never go over it: the toolkit sends the host's per-world values to modded clients.
    /// </summary>
    internal static class Channel
    {
        private static ModChannel ch;
        private static readonly Dictionary<byte, Action<ModPeer, BinaryReader>> handlers = new Dictionary<byte, Action<ModPeer, BinaryReader>>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static void Init(BaseUnityPlugin mod)
        {
            ch = Net.Channel(mod);
            ch.Received += (from, data) => Dispatch(from, data);
        }

        /// <summary>Handles one message type. <c>from</c> is null when the message came from this machine (see <see cref="Request"/>).</summary>
        internal static void On(byte type, Action<ModPeer, BinaryReader> handler) => handlers[type] = handler;

        /// <summary>Fires on the host when a modded client's channel is ready (send it its current state).</summary>
        internal static event Action<ModPeer> PeerJoined { add { if (ch != null) ch.PeerJoined += value; } remove { if (ch != null) ch.PeerJoined -= value; } }

        /// <summary>
        /// A request to the host. On the authority (host or offline) the handler runs right away, with <c>from</c> null;
        /// on a client it goes over the wire.
        /// </summary>
        internal static void Request(byte type, Action<BinaryWriter> write)
        {
            var data = Build(type, write);
            if (Net.IsAuthority) Dispatch(null, data);
            else ch?.SendToHost(data);
        }

        /// <summary>Host to one machine. <c>to</c> null means this machine: the handler runs right away.</summary>
        internal static void To(ModPeer to, byte type, Action<BinaryWriter> write)
        {
            var data = Build(type, write);
            if (to == null) Dispatch(null, data);
            else ch?.SendTo(to, data);
        }

        /// <summary>Host to every modded client. Nothing is sent offline.</summary>
        internal static void ToClients(byte type, Action<BinaryWriter> write)
        {
            if (ch == null || !Net.IsAuthority || Net.IsOffline) return;
            ch.SendToClients(Build(type, write));
        }

        /// <summary>Client side: a message really came from the host. Use in handlers of host-to-client messages.</summary>
        internal static bool FromHost(ModPeer from) => from == null ? Net.IsAuthority : from.IsHost && Net.IsOnlineClient;

        /// <summary>Host side: the player a request names belongs to the machine that sent it.</summary>
        internal static bool Owns(ModPeer from, ModPlayer player) =>
            player != null && (from == null ? player.IsLocal : !player.IsLocal && player.ConnectionId == from.ConnectionId);

        /// <summary>The machine a player is on, for replies: null for this machine's players.</summary>
        internal static ModPeer PeerOf(ModPlayer player) =>
            player == null || player.IsLocal ? null : Net.Peers.FirstOrDefault(p => p.ConnectionId == player.ConnectionId);

        internal static ModPlayer Player(uint networkId) => Net.Players.FirstOrDefault(p => p.NetworkId == networkId);

        private static byte[] Build(byte type, Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(type);
                write?.Invoke(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        private static void Dispatch(ModPeer from, byte[] data)
        {
            if (data == null || data.Length == 0) return;
            if (!handlers.TryGetValue(data[0], out var h)) { Once("type " + data[0], $"Ignored a message of unknown type {data[0]} from {(from == null ? "this machine" : from.ToString())}"); return; }
            try
            {
                using (var ms = new MemoryStream(data, 1, data.Length - 1))
                using (var r = new BinaryReader(ms, Encoding.UTF8))
                    h(from, r);
            }
            catch (Exception e) { Once("fail " + data[0], $"Message type {data[0]} from {(from == null ? "this machine" : from.ToString())} failed: {e}"); }
        }

        private static void Once(string key, string message) { if (logged.Add(key)) Plugin.L.LogWarning(message); }
    }
}
