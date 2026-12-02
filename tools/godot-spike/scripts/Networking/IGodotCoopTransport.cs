// IGodotCoopTransport.cs — Thin backend-agnostic transport contract for Zombera G9 co-op.
// Implemented by GodotEnetCoopTransport (native Godot 4.7 ENet LAN/loopback) and
// GodotSteamBridge (runtime-detected GodotSteam SteamNetworkingSockets SDR relay).

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Zombera.GodotSpike.Networking
{
    public sealed class CoopHostOptions
    {
        public string BindAddress { get; set; } = "0.0.0.0";
        public int Port { get; set; } = 24777;
        public int MaxPlayers { get; set; } = 4;
        public string LobbyName { get; set; } = "Zombera Co-op";
        public string SeedLabel { get; set; } = "";
        public int DayNumber { get; set; } = 1;
        public string OutbreakPhase { get; set; } = "incipient";
        public bool FriendsOnly { get; set; } = true;
    }

    public sealed class CoopJoinOptions
    {
        public string Address { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 24777;
        public ulong SteamLobbyId { get; set; }
    }

    public sealed class CoopTransportResult
    {
        public bool Ok { get; init; }
        public string Backend { get; init; } = "";
        public string Endpoint { get; init; } = "";
        public string Error { get; init; } = "";

        public static CoopTransportResult Success(string backend, string endpoint) =>
            new() { Ok = true, Backend = backend, Endpoint = endpoint };

        public static CoopTransportResult Fail(string backend, string error) =>
            new() { Ok = false, Backend = backend, Error = error ?? "unknown transport error" };
    }

    public interface IGodotCoopTransport : IDisposable
    {
        string BackendName { get; }
        bool IsHost { get; }
        bool IsConnected { get; }
        int LocalPeerId { get; }
        string ActiveEndpoint { get; }
        IReadOnlyList<int> ConnectedPeers { get; }

        event Action<int> PeerConnected;
        event Action<int> PeerDisconnected;
        event Action<int, byte[]> PacketReceived;
        event Action HostDisconnected;

        Task<CoopTransportResult> HostLobbyAsync(CoopHostOptions options);
        Task<CoopTransportResult> JoinLobbyAsync(CoopJoinOptions options);
        void Leave();
        bool SendStatePacket(byte[] payload, int targetPeerId = 0, bool reliable = false);
        bool SendActionPacket(byte[] payload, int targetPeerId = 1);
        void Poll();
    }
}
