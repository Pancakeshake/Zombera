// GodotEnetCoopTransport.cs — Native Godot 4.7 ENetMultiplayerPeer listen-server and client
// transport for LAN co-op, dual-instance localhost playtesting, and headless CI fallback.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike.Networking
{
    public sealed class GodotEnetCoopTransport : IGodotCoopTransport
    {
        private const int MaxChannels = 4;
        private const int StateChannel = 0;
        private const int ActionChannel = 1;
        private const int SafeUnreliableMtuBytes = 1300;

        private readonly List<int> _connectedPeers = new(16);

        private ENetMultiplayerPeer _peer;
        private bool _isHost;
        private string _activeEndpoint = "";

        public string BackendName => "ENet";
        public bool IsHost => _isHost && _peer != null;
        public bool IsConnected => _peer != null
            && _peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
        public int LocalPeerId => _peer != null ? _peer.GetUniqueId() : 0;
        public string ActiveEndpoint => _activeEndpoint;
        public IReadOnlyList<int> ConnectedPeers => _connectedPeers;

        public event Action<int> PeerConnected;
        public event Action<int> PeerDisconnected;
        public event Action<int, byte[]> PacketReceived;

        public Task<CoopTransportResult> HostLobbyAsync(CoopHostOptions options)
        {
            options ??= new CoopHostOptions();
            Leave();

            var port = options.Port > 0 ? options.Port : 24777;
            var maxClients = Math.Clamp(options.MaxPlayers - 1, 1, 32);
            var peer = new ENetMultiplayerPeer();
            var err = peer.CreateServer(port, maxClients, MaxChannels);
            if (err != Error.Ok)
            {
                peer.Dispose();
                return Task.FromResult(CoopTransportResult.Fail(BackendName, $"ENet CreateServer({port}) failed: {err}"));
            }

            BindPeer(peer, isHost: true, endpoint: $"{options.BindAddress}:{port}");
            return Task.FromResult(CoopTransportResult.Success(BackendName, _activeEndpoint));
        }

        public Task<CoopTransportResult> JoinLobbyAsync(CoopJoinOptions options)
        {
            options ??= new CoopJoinOptions();
            Leave();

            var address = string.IsNullOrWhiteSpace(options.Address) ? "127.0.0.1" : options.Address.Trim();
            var port = options.Port > 0 ? options.Port : 24777;
            var peer = new ENetMultiplayerPeer();
            var err = peer.CreateClient(address, port, MaxChannels);
            if (err != Error.Ok)
            {
                peer.Dispose();
                return Task.FromResult(CoopTransportResult.Fail(BackendName, $"ENet CreateClient({address}:{port}) failed: {err}"));
            }

            BindPeer(peer, isHost: false, endpoint: $"{address}:{port}");
            return Task.FromResult(CoopTransportResult.Success(BackendName, _activeEndpoint));
        }

        public void Leave()
        {
            if (_peer != null)
            {
                _peer.PeerConnected -= OnPeerConnected;
                _peer.PeerDisconnected -= OnPeerDisconnected;
                try { _peer.Close(); } catch { /* ignore shutdown errors */ }
                _peer.Dispose();
                _peer = null;
            }

            _isHost = false;
            _activeEndpoint = "";
            _connectedPeers.Clear();
        }

        public bool SendStatePacket(byte[] payload, int targetPeerId = 0, bool reliable = false)
        {
            if (_peer == null || !IsConnected || payload == null || payload.Length == 0)
                return false;

            var useReliable = reliable || payload.Length > SafeUnreliableMtuBytes;
            _peer.TransferChannel = StateChannel;
            _peer.TransferMode = useReliable
                ? MultiplayerPeer.TransferModeEnum.Reliable
                : MultiplayerPeer.TransferModeEnum.UnreliableOrdered;
            _peer.SetTargetPeer(targetPeerId);
            return _peer.PutPacket(payload) == Error.Ok;
        }

        public bool SendActionPacket(byte[] payload, int targetPeerId = 1)
        {
            if (_peer == null || !IsConnected || payload == null || payload.Length == 0)
                return false;

            _peer.TransferChannel = ActionChannel;
            _peer.TransferMode = MultiplayerPeer.TransferModeEnum.Reliable;
            _peer.SetTargetPeer(targetPeerId);
            return _peer.PutPacket(payload) == Error.Ok;
        }

        public void Poll()
        {
            if (_peer == null) return;

            _peer.Poll();
            while (_peer != null && _peer.GetAvailablePacketCount() > 0)
            {
                var sender = _peer.GetPacketPeer();
                var data = _peer.GetPacket();
                if (data != null && data.Length > 0)
                    PacketReceived?.Invoke(sender, data);
            }
        }

        public void Dispose() => Leave();

        private void BindPeer(ENetMultiplayerPeer peer, bool isHost, string endpoint)
        {
            _peer = peer;
            _isHost = isHost;
            _activeEndpoint = endpoint;
            _peer.PeerConnected += OnPeerConnected;
            _peer.PeerDisconnected += OnPeerDisconnected;
        }

        private void OnPeerConnected(long id)
        {
            var peerId = (int)id;
            if (!_connectedPeers.Contains(peerId))
                _connectedPeers.Add(peerId);
            PeerConnected?.Invoke(peerId);
        }

        private void OnPeerDisconnected(long id)
        {
            var peerId = (int)id;
            _connectedPeers.Remove(peerId);
            PeerDisconnected?.Invoke(peerId);
        }
    }
}
