// GodotCoopSessionManager.cs — Host-authoritative co-op session coordinator synchronizing
// Tier-1 PlaytestHost & GameSimFrame deltas over IGodotCoopTransport (GodotSteam SDR or ENet),
// with drop-in full snapshots and sequence-numbered stale-packet rejection.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike.Networking
{
    public sealed partial class GodotCoopSessionManager : IDisposable
    {
        private const float DeltaSyncIntervalSec = 0.10f;
        private const int MaxChatHistory = 32;

        private readonly GodotSteamBridge _steamBridge = new();
        private readonly List<CoopChatPingDto> _chatHistory = new(MaxChatHistory);

        private IGodotCoopTransport _transport;
        private GameSimWorldHost _simHost;
        private GameSimFrame _latestFrame;

        private uint _outgoingSeq;
        private uint _nextActionRequestId;
        private uint _lastStateSeq;
        private int _droppedStalePackets;
        private float _syncAccum;
        private double _lastRttMs;
        private string _lastActionSummary = "";
        private CoopWorldStatePacket _lastReceivedState;
        private CoopActionAckPacket _lastActionAck;

        public bool IsActive => _transport != null && (_transport.IsHost || _transport.IsConnected);
        public event Action<int> PeerJoined;
        public event Action<int> PeerLeft;
        public CoopWorldStatePacket LastReceivedState => _lastReceivedState;
        public CoopActionAckPacket LastActionAck => _lastActionAck;
        public int DroppedStalePackets => _droppedStalePackets;
        public double LastRttMs => _lastRttMs;
        public IReadOnlyList<CoopChatPingDto> ChatHistory => _chatHistory;
        public SteamProbeSnapshot ProbeSteam() => _steamBridge.Probe();
        public CoopModCatalogSnapshot ScanMods() => GodotWorkshopModCatalog.Scan(_steamBridge);

        public void Initialize(GameSimWorldHost simHost) => _simHost = simHost;

        public async Task<CoopTransportResult> HostAsync(CoopHostOptions options, bool preferSteam = true)
        {
            Leave();
            options ??= new CoopHostOptions();
            var transport = SelectTransport(preferSteam);
            var res = await transport.HostLobbyAsync(options);
            if (!res.Ok && transport is GodotSteamBridge)
            {
                transport = new GodotEnetCoopTransport();
                res = await transport.HostLobbyAsync(options);
            }
            if (res.Ok) AttachTransport(transport);
            else if (!ReferenceEquals(transport, _steamBridge)) transport.Dispose();
            return res;
        }

        public async Task<CoopTransportResult> JoinAsync(CoopJoinOptions options, bool preferSteam = true)
        {
            Leave();
            options ??= new CoopJoinOptions();
            var useSteam = preferSteam && options.SteamLobbyId > 0 && _steamBridge.IsSteamSingletonAvailable;
            var transport = useSteam ? (IGodotCoopTransport)_steamBridge : new GodotEnetCoopTransport();
            var res = await transport.JoinLobbyAsync(options);
            if (res.Ok) AttachTransport(transport);
            else if (!ReferenceEquals(transport, _steamBridge)) transport.Dispose();
            return res;
        }

        public void Leave()
        {
            if (_transport != null)
            {
                _transport.PeerConnected -= OnPeerConnected;
                _transport.PeerDisconnected -= OnPeerDisconnected;
                _transport.PacketReceived -= OnPacketReceived;
                _transport.Leave();
                if (!ReferenceEquals(_transport, _steamBridge)) _transport.Dispose();
                _transport = null;
            }
            _syncAccum = 0f;
        }

        public void Poll(float dt, GameSimFrame latestFrame)
        {
            if (latestFrame != null) _latestFrame = latestFrame;
            if (_transport == null) return;

            _transport.Poll();
            if (!_transport.IsHost || _transport.ConnectedPeers.Count == 0) return;

            _syncAccum += Math.Clamp(dt, 0f, 0.25f);
            if (_syncAccum >= DeltaSyncIntervalSec)
            {
                _syncAccum = 0f;
                BroadcastState(fullSnapshot: false, targetPeerId: 0);
            }
        }

        public bool SendClientAction(string action, Dictionary<string, JsonElement> args = null)
        {
            if (_transport == null || !_transport.IsConnected || string.IsNullOrWhiteSpace(action)) return false;
            var pkt = new CoopClientActionPacket
            {
                RequestId = ++_nextActionRequestId,
                SenderPeerId = _transport.LocalPeerId,
                ClientSentTicks = Stopwatch.GetTimestamp(),
                Action = action.Trim(),
                Args = args ?? new Dictionary<string, JsonElement>()
            };
            return _transport.SendActionPacket(GodotCoopPacketCodec.Encode(CoopPacketKind.ClientAction, ++_outgoingSeq, pkt), 1);
        }

        public bool SendChatOrPing(string text, Vector3? pingPos = null)
        {
            if (_transport == null || !_transport.IsConnected) return false;
            var dto = new CoopChatPingDto
            {
                SenderPeerId = _transport.LocalPeerId,
                Kind = pingPos.HasValue ? "ping" : "chat",
                Text = text ?? "",
                HasPosition = pingPos.HasValue,
                X = pingPos?.X ?? 0f,
                Y = pingPos?.Y ?? 0f,
                Z = pingPos?.Z ?? 0f,
                SentAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            AppendChat(dto);
            var frame = GodotCoopPacketCodec.Encode(CoopPacketKind.ChatOrPing, ++_outgoingSeq, dto);
            return _transport.SendActionPacket(frame, _transport.IsHost ? 0 : 1);
        }

        public CoopStatusSnapshot GetStatus()
        {
            var steam = _steamBridge.Probe();
            var peers = _transport?.ConnectedPeers;
            var peerCopy = peers != null && peers.Count > 0 ? new List<int>(peers).ToArray() : Array.Empty<int>();
            return new CoopStatusSnapshot
            {
                Ok = true,
                Backend = _transport?.BackendName ?? (steam.SteamInitialized ? "GodotSteam" : "ENet"),
                SteamPresent = steam.SteamSingletonPresent,
                SteamPeerClassPresent = steam.SteamPeerClassPresent,
                IsHost = _transport?.IsHost ?? false,
                IsConnected = _transport?.IsConnected ?? false,
                LocalPeerId = _transport?.LocalPeerId ?? 0,
                ConnectedPeers = peerCopy,
                Endpoint = _transport?.ActiveEndpoint ?? "",
                SentSequence = _outgoingSeq,
                LastReceivedStateSeq = _lastStateSeq,
                DroppedStalePackets = _droppedStalePackets,
                RttMs = Math.Round(_lastRttMs, 2),
                SyncedEntities = _lastReceivedState?.CountSyncedEntities() ?? 0,
                LastSyncedTick = _lastReceivedState?.FixedTick ?? _latestFrame?.FixedTick ?? 0L,
                ChatCount = _chatHistory.Count,
                LastActionSummary = _lastActionSummary
            };
        }

        public void Dispose()
        {
            Leave();
            _steamBridge.Dispose();
        }

        private IGodotCoopTransport SelectTransport(bool preferSteam) =>
            preferSteam && _steamBridge.IsSteamSingletonAvailable && _steamBridge.IsSteamPeerAvailable
                ? _steamBridge
                : new GodotEnetCoopTransport();

        private void AttachTransport(IGodotCoopTransport transport)
        {
            _transport = transport;
            _outgoingSeq = 0;
            _lastStateSeq = 0;
            _droppedStalePackets = 0;
            _lastReceivedState = null;
            _lastActionAck = null;
            _transport.PeerConnected += OnPeerConnected;
            _transport.PeerDisconnected += OnPeerDisconnected;
            _transport.PacketReceived += OnPacketReceived;
        }

        private void OnPeerConnected(int peerId)
        {
            PeerJoined?.Invoke(peerId);
            if (_transport != null && _transport.IsHost)
                BroadcastState(fullSnapshot: true, targetPeerId: peerId);
        }

        private void OnPeerDisconnected(int peerId) => PeerLeft?.Invoke(peerId);

        private void BroadcastState(bool fullSnapshot, int targetPeerId)
        {
            if (_transport == null || !_transport.IsHost) return;
            var state = GodotCoopPacketCodec.BuildStatePacket(_simHost, _latestFrame, _chatHistory, fullSnapshot);
            var kind = fullSnapshot ? CoopPacketKind.FullSnapshot : CoopPacketKind.StateDelta;
            var bytes = GodotCoopPacketCodec.Encode(kind, ++_outgoingSeq, state);
            _transport.SendStatePacket(bytes, targetPeerId, reliable: fullSnapshot);
        }

        private void OnPacketReceived(int senderPeerId, byte[] raw)
        {
            if (!GodotCoopPacketCodec.TryDecode(raw, out var env)) return;
            switch (env.Kind)
            {
                case CoopPacketKind.FullSnapshot:
                case CoopPacketKind.StateDelta:
                    HandleIncomingState(env);
                    break;
                case CoopPacketKind.ClientAction:
                    HandleClientAction(senderPeerId, env.JsonPayload);
                    break;
                case CoopPacketKind.ActionAck:
                    HandleActionAck(env.JsonPayload);
                    break;
                case CoopPacketKind.ChatOrPing:
                    HandleChatOrPing(senderPeerId, env.JsonPayload);
                    break;
            }
        }

        private void HandleIncomingState(CoopDecodedEnvelope env)
        {
            if (env.Kind == CoopPacketKind.StateDelta && env.Sequence <= _lastStateSeq)
            {
                _droppedStalePackets++;
                return;
            }
            var state = GodotCoopPacketCodec.DeserializePayload<CoopWorldStatePacket>(env.JsonPayload);
            if (state == null) return;
            _lastStateSeq = Math.Max(_lastStateSeq, env.Sequence);
            _lastReceivedState = state;
        }

        private void HandleClientAction(int senderPeerId, string json)
        {
            if (_transport == null || !_transport.IsHost) return;
            var req = GodotCoopPacketCodec.DeserializePayload<CoopClientActionPacket>(json);
            if (req == null || string.IsNullOrWhiteSpace(req.Action)) return;

            var ok = false;
            var summary = "simHost unavailable";
            if (_simHost != null)
            {
                var res = _simHost.ExecutePlaytestAction(new PlaytestActionRequest
                {
                    Action = req.Action,
                    Args = req.Args ?? new Dictionary<string, JsonElement>()
                });
                ok = res != null && res.Ok;
                summary = res?.Summary ?? req.Action;
            }

            _lastActionSummary = summary;
            var ack = new CoopActionAckPacket
            {
                RequestId = req.RequestId,
                Ok = ok,
                Action = req.Action,
                Summary = summary,
                EchoClientTicks = req.ClientSentTicks,
                HostTick = _latestFrame?.FixedTick ?? 0L
            };
            _transport.SendActionPacket(GodotCoopPacketCodec.Encode(CoopPacketKind.ActionAck, ++_outgoingSeq, ack), senderPeerId);
            BroadcastState(fullSnapshot: false, targetPeerId: 0);
        }

        private void HandleActionAck(string json)
        {
            var ack = GodotCoopPacketCodec.DeserializePayload<CoopActionAckPacket>(json);
            if (ack == null) return;
            _lastActionAck = ack;
            _lastActionSummary = ack.Summary;
            if (ack.EchoClientTicks > 0)
                _lastRttMs = Math.Max(0.01, (Stopwatch.GetTimestamp() - ack.EchoClientTicks) * 1000.0 / Stopwatch.Frequency);
        }

        private void HandleChatOrPing(int senderPeerId, string json)
        {
            var dto = GodotCoopPacketCodec.DeserializePayload<CoopChatPingDto>(json);
            if (dto == null) return;
            dto.SenderPeerId = senderPeerId;
            AppendChat(dto);
            if (_transport != null && _transport.IsHost)
                _transport.SendActionPacket(GodotCoopPacketCodec.Encode(CoopPacketKind.ChatOrPing, ++_outgoingSeq, dto), 0);
        }

        private void AppendChat(CoopChatPingDto dto)
        {
            if (_chatHistory.Count >= MaxChatHistory) _chatHistory.RemoveAt(0);
            _chatHistory.Add(dto);
        }
    }
}
