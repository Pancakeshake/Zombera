// GodotEnetCoopTransport.cs — Native Godot 4.7 ENetMultiplayerPeer listen-server and client
// transport for LAN co-op, dual-instance localhost playtesting, and headless CI fallback.
// Includes re-entrancy-safe Poll/Leave lifecycle so host disconnects never dispose native ENet peers mid-Poll.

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
        private bool _wasConnected;
        private bool _disconnectSignaled;
        private bool _isPolling;
        private bool _pendingLeave;
        private bool _pendingHostDrop;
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
        public event Action HostDisconnected;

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
            if (_isPolling)
            {
                _pendingLeave = true;
                return;
            }
            DisposePeerNow();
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
            if (_peer == null || _isPolling) return;

            _isPolling = true;
            try { _peer.Poll(); }
            finally { _isPolling = false; }

            if (_pendingLeave) { DisposePeerNow(); return; }
            if (_peer == null) return;

            while (_peer != null && !_pendingLeave && _peer.GetAvailablePacketCount() > 0)
            {
                var sender = _peer.GetPacketPeer();
                var data = _peer.GetPacket();
                if (data != null && data.Length > 0)
                    PacketReceived?.Invoke(sender, data);
            }

            if (_pendingLeave) { DisposePeerNow(); return; }
            CheckClientConnectionHealth();
        }

        public void Dispose() => Leave();

        private void DisposePeerNow()
        {
            _pendingLeave = false;
            _pendingHostDrop = false;
            if (_peer != null)
            {
                var peer = _peer;
                _peer = null;
                peer.PeerConnected -= OnPeerConnected;
                peer.PeerDisconnected -= OnPeerDisconnected;
                if (_isHost && _connectedPeers.Count > 0)
                {
                    for (var i = 0; i < _connectedPeers.Count; i++)
                    {
                        try { peer.DisconnectPeer(_connectedPeers[i], false); } catch { /* ignore */ }
                    }
                    try { peer.Poll(); } catch { /* ignore */ }
                }
                try { peer.Close(); } catch { /* ignore shutdown errors */ }
                peer.Dispose();
            }

            _isHost = false;
            _wasConnected = false;
            _disconnectSignaled = false;
            _activeEndpoint = "";
            _connectedPeers.Clear();
        }

        private void CheckClientConnectionHealth()
        {
            if (_isHost || _peer == null) return;
            var status = _peer.GetConnectionStatus();
            if (status == MultiplayerPeer.ConnectionStatus.Connected && !_pendingHostDrop)
            {
                _wasConnected = true;
                _disconnectSignaled = false;
                return;
            }
            if ((_pendingHostDrop || (_wasConnected && status == MultiplayerPeer.ConnectionStatus.Disconnected)) && !_disconnectSignaled)
            {
                _pendingHostDrop = false;
                _disconnectSignaled = true;
                _wasConnected = false;
                _connectedPeers.Clear();
                HostDisconnected?.Invoke();
            }
        }

        private void BindPeer(ENetMultiplayerPeer peer, bool isHost, string endpoint)
        {
            _peer = peer;
            _isHost = isHost;
            _wasConnected = false;
            _disconnectSignaled = false;
            _pendingLeave = false;
            _pendingHostDrop = false;
            _activeEndpoint = endpoint;
            _peer.PeerConnected += OnPeerConnected;
            _peer.PeerDisconnected += OnPeerDisconnected;
        }

        private void OnPeerConnected(long id)
        {
            var peerId = (int)id;
            if (!_connectedPeers.Contains(peerId))
                _connectedPeers.Add(peerId);
            if (!_isHost && peerId == 1)
            {
                _wasConnected = true;
                _disconnectSignaled = false;
                _pendingHostDrop = false;
            }
            PeerConnected?.Invoke(peerId);
        }

        private void OnPeerDisconnected(long id)
        {
            var peerId = (int)id;
            _connectedPeers.Remove(peerId);
            PeerDisconnected?.Invoke(peerId);
            if (!_isHost && peerId == 1 && !_disconnectSignaled)
                _pendingHostDrop = true;
        }
    }
}
