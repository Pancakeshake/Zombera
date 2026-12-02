// GodotSteamBridge.cs — Runtime-safe dynamic GodotSteam GDExtension bridge.
// Probes Engine.HasSingleton("Steam") and ClassDB.ClassExists("SteamMultiplayerPeer") via
// cached StringName reflection so C# compiles cleanly with 0 warnings when GodotSteam is
// absent, and upgrades to Steamworks lobbies + SDR P2P relay the moment binaries are present.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike.Networking
{
    public sealed class SteamProbeSnapshot
    {
        public bool SteamSingletonPresent { get; init; }
        public bool SteamPeerClassPresent { get; init; }
        public bool SteamInitialized { get; init; }
        public ulong LocalSteamId { get; init; }
        public string PersonaName { get; init; } = "";
        public ulong ActiveLobbyId { get; init; }
        public string Detail { get; init; } = "";
    }

    public sealed class GodotSteamBridge : IGodotCoopTransport
    {
        private const int SafeUnreliableMtuBytes = 1300;

        private static readonly StringName SnSteam = new("Steam"), SnSteamPeer = new("SteamMultiplayerPeer");
        private static readonly StringName SnRunCallbacks = new("run_callbacks"), SnSteamInitEx = new("steamInitEx"), SnSteamInit = new("steamInit");
        private static readonly StringName SnGetSteamId = new("getSteamID"), SnGetPersonaName = new("getPersonaName");
        private static readonly StringName SnCreateLobby = new("createLobby"), SnJoinLobby = new("joinLobby"), SnLeaveLobby = new("leaveLobby"), SnSetLobbyData = new("setLobbyData");
        private static readonly StringName SnCreateHost = new("create_host"), SnCreateClient = new("create_client"), SnClose = new("close"), SnPoll = new("poll");

        private readonly List<int> _connectedPeers = new(8);
        private GodotObject _steam;
        private MultiplayerPeer _peer;
        private bool _steamReady, _isHost, _wasConnected, _disconnectSignaled, _isPolling, _pendingLeave, _pendingHostDrop;
        private ulong _localSteamId, _activeLobbyId;
        private string _personaName = "";

        public string BackendName => "GodotSteam";
        public bool IsSteamSingletonAvailable => Engine.HasSingleton(SnSteam);
        public bool IsSteamPeerAvailable => ClassDB.ClassExists(SnSteamPeer);
        public bool IsHost => _isHost && _peer != null;
        public bool IsConnected => _peer != null && _peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
        public int LocalPeerId => _peer != null ? _peer.GetUniqueId() : 0;
        public string ActiveEndpoint => _activeLobbyId > 0 ? $"steam://lobby/{_activeLobbyId}" : "";
        public IReadOnlyList<int> ConnectedPeers => _connectedPeers;

        public event Action<int> PeerConnected;
        public event Action<int> PeerDisconnected;
        public event Action<int, byte[]> PacketReceived;
        public event Action HostDisconnected;

        public SteamProbeSnapshot Probe()
        {
            var hasSingleton = IsSteamSingletonAvailable;
            var hasPeer = IsSteamPeerAvailable;
            if (!hasSingleton)
                return new SteamProbeSnapshot { SteamPeerClassPresent = hasPeer, Detail = "GodotSteam not installed; using ENet fallback." };

            TryInitSteam();
            return new SteamProbeSnapshot
            {
                SteamSingletonPresent = true,
                SteamPeerClassPresent = hasPeer,
                SteamInitialized = _steamReady,
                LocalSteamId = _localSteamId,
                PersonaName = _personaName,
                ActiveLobbyId = _activeLobbyId,
                Detail = _steamReady ? "Steamworks active" : "Steam singleton present; Steam client offline"
            };
        }

        public Task<CoopTransportResult> HostLobbyAsync(CoopHostOptions options)
        {
            options ??= new CoopHostOptions();
            if (!TryInitSteam() || !IsSteamPeerAvailable)
                return Task.FromResult(CoopTransportResult.Fail(BackendName, "GodotSteam runtime not present"));

            Leave();
            try
            {
                _steam.Call(SnCreateLobby, options.FriendsOnly ? 1 : 2, Math.Clamp(options.MaxPlayers, 2, 16));
                var peer = ClassDB.Instantiate(SnSteamPeer).AsGodotObject() as MultiplayerPeer;
                if (peer == null) return Task.FromResult(CoopTransportResult.Fail(BackendName, "SteamMultiplayerPeer instantiate failed"));
                var err = peer.Call(SnCreateHost, 0).As<Error>();
                if (err != Error.Ok) { peer.Dispose(); return Task.FromResult(CoopTransportResult.Fail(BackendName, $"create_host: {err}")); }
                AttachPeer(peer, true);
                ApplyLobbyMetadata(options);
                return Task.FromResult(CoopTransportResult.Success(BackendName, $"steam://sdr/{_localSteamId}"));
            }
            catch (Exception ex) { Leave(); return Task.FromResult(CoopTransportResult.Fail(BackendName, ex.Message)); }
        }

        public Task<CoopTransportResult> JoinLobbyAsync(CoopJoinOptions options)
        {
            options ??= new CoopJoinOptions();
            if (!TryInitSteam() || !IsSteamPeerAvailable)
                return Task.FromResult(CoopTransportResult.Fail(BackendName, "GodotSteam runtime not present"));

            Leave();
            try
            {
                _activeLobbyId = options.SteamLobbyId;
                if (_activeLobbyId > 0) _steam.Call(SnJoinLobby, _activeLobbyId);
                var peer = ClassDB.Instantiate(SnSteamPeer).AsGodotObject() as MultiplayerPeer;
                if (peer == null) return Task.FromResult(CoopTransportResult.Fail(BackendName, "SteamMultiplayerPeer instantiate failed"));
                var err = peer.Call(SnCreateClient, _activeLobbyId, 0).As<Error>();
                if (err != Error.Ok) { peer.Dispose(); return Task.FromResult(CoopTransportResult.Fail(BackendName, $"create_client: {err}")); }
                AttachPeer(peer, false);
                return Task.FromResult(CoopTransportResult.Success(BackendName, ActiveEndpoint));
            }
            catch (Exception ex) { Leave(); return Task.FromResult(CoopTransportResult.Fail(BackendName, ex.Message)); }
        }

        public void Leave()
        {
            if (_isPolling) { _pendingLeave = true; return; }
            _pendingLeave = false;
            _pendingHostDrop = false;
            if (_peer != null)
            {
                var peer = _peer;
                _peer = null;
                peer.PeerConnected -= OnPeerConnected;
                peer.PeerDisconnected -= OnPeerDisconnected;
                try { peer.Call(SnClose); } catch { /* ignore */ }
                peer.Dispose();
            }
            if (_steamReady && _steam != null && _activeLobbyId > 0)
            {
                try { _steam.Call(SnLeaveLobby, _activeLobbyId); } catch { /* ignore */ }
            }
            _activeLobbyId = 0;
            _isHost = false;
            _wasConnected = false;
            _disconnectSignaled = false;
            _connectedPeers.Clear();
        }

        public bool SendStatePacket(byte[] payload, int targetPeerId = 0, bool reliable = false)
        {
            var useReliable = reliable || (payload != null && payload.Length > SafeUnreliableMtuBytes);
            return SendInternal(payload, targetPeerId, 0, useReliable
                ? MultiplayerPeer.TransferModeEnum.Reliable
                : MultiplayerPeer.TransferModeEnum.UnreliableOrdered);
        }

        public bool SendActionPacket(byte[] payload, int targetPeerId = 1) =>
            SendInternal(payload, targetPeerId, 1, MultiplayerPeer.TransferModeEnum.Reliable);

        public void Poll()
        {
            if (_steamReady && _steam != null)
            {
                try { _steam.Call(SnRunCallbacks); } catch { /* ignore */ }
            }
            if (_peer == null || _isPolling) return;
            _isPolling = true;
            try { _peer.Call(SnPoll); }
            finally { _isPolling = false; }
            if (_pendingLeave) { Leave(); return; }
            if (_peer == null) return;

            while (_peer != null && !_pendingLeave && _peer.GetAvailablePacketCount() > 0)
            {
                var sender = _peer.GetPacketPeer();
                var data = _peer.GetPacket();
                if (data != null && data.Length > 0) PacketReceived?.Invoke(sender, data);
            }
            if (_pendingLeave) { Leave(); return; }
            if (!_isHost && _peer != null)
            {
                var status = _peer.GetConnectionStatus();
                if (status == MultiplayerPeer.ConnectionStatus.Connected && !_pendingHostDrop) { _wasConnected = true; _disconnectSignaled = false; }
                else if ((_pendingHostDrop || (_wasConnected && status == MultiplayerPeer.ConnectionStatus.Disconnected)) && !_disconnectSignaled)
                { _pendingHostDrop = false; _disconnectSignaled = true; _wasConnected = false; _connectedPeers.Clear(); HostDisconnected?.Invoke(); }
            }
        }

        public void Dispose() => Leave();

        private bool TryInitSteam()
        {
            if (_steamReady && _steam != null) return true;
            if (!IsSteamSingletonAvailable) return false;
            try
            {
                _steam = Engine.GetSingleton(SnSteam);
                if (_steam == null) return false;
                if (_steam.HasMethod(SnSteamInitEx)) _steam.Call(SnSteamInitEx, true);
                else if (_steam.HasMethod(SnSteamInit)) _steam.Call(SnSteamInit);
                _localSteamId = _steam.HasMethod(SnGetSteamId) ? _steam.Call(SnGetSteamId).AsUInt64() : 0UL;
                _personaName = _steam.HasMethod(SnGetPersonaName) ? _steam.Call(SnGetPersonaName).AsString() : "";
                _steamReady = _localSteamId > 0UL;
                return _steamReady;
            }
            catch { _steamReady = false; return false; }
        }

        private void AttachPeer(MultiplayerPeer peer, bool isHost)
        {
            _peer = peer;
            _isHost = isHost;
            _peer.PeerConnected += OnPeerConnected;
            _peer.PeerDisconnected += OnPeerDisconnected;
        }

        private void ApplyLobbyMetadata(CoopHostOptions o)
        {
            if (_activeLobbyId == 0 || _steam == null) return;
            _steam.Call(SnSetLobbyData, _activeLobbyId, "name", o.LobbyName ?? "Zombera Co-op");
            _steam.Call(SnSetLobbyData, _activeLobbyId, "seed", o.SeedLabel ?? "");
            _steam.Call(SnSetLobbyData, _activeLobbyId, "day", o.DayNumber.ToString());
            _steam.Call(SnSetLobbyData, _activeLobbyId, "outbreakStage", o.OutbreakPhase ?? "incipient");
        }

        private bool SendInternal(byte[] payload, int targetPeerId, int channel, MultiplayerPeer.TransferModeEnum mode)
        {
            if (_peer == null || !IsConnected || payload == null || payload.Length == 0) return false;
            _peer.TransferChannel = channel;
            _peer.TransferMode = mode;
            _peer.SetTargetPeer(targetPeerId);
            return _peer.PutPacket(payload) == Error.Ok;
        }

        private void OnPeerConnected(long id) { var p = (int)id; if (!_connectedPeers.Contains(p)) _connectedPeers.Add(p); if (!_isHost && p == 1) { _wasConnected = true; _disconnectSignaled = false; _pendingHostDrop = false; } PeerConnected?.Invoke(p); }
        private void OnPeerDisconnected(long id) { var p = (int)id; _connectedPeers.Remove(p); PeerDisconnected?.Invoke(p); if (!_isHost && p == 1 && !_disconnectSignaled) _pendingHostDrop = true; }
    }
}
