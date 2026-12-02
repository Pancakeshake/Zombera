// GodotCoopPackets.cs — Deterministic binary-framed JSON packet codec and Tier-1 co-op DTOs
// with magic header, sequence numbers for stale-packet rejection, drop-in world snapshots,
// squad state, base structures/fires/power/farms, client actions, action acks, and pings/chat.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike.Networking
{
    public enum CoopPacketKind : byte
    {
        FullSnapshot = 1,
        StateDelta = 2,
        ClientAction = 3,
        ActionAck = 4,
        ChatOrPing = 5
    }

    public readonly struct CoopDecodedEnvelope
    {
        public CoopPacketKind Kind { get; init; }
        public uint Sequence { get; init; }
        public string JsonPayload { get; init; }
    }

    public sealed class CoopSquadMemberDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
        public float Health { get; set; } = 100f;
        public string Order { get; set; } = "";
        public string Intent { get; set; } = "";
        public string EquippedWeapon { get; set; } = "";
    }

    public sealed class CoopChatPingDto
    {
        public int SenderPeerId { get; set; }
        public string Kind { get; set; } = "chat";
        public string Text { get; set; } = "";
        public bool HasPosition { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public long SentAtUtcMs { get; set; }
    }

    public sealed class CoopWorldStatePacket
    {
        public bool IsFullSnapshot { get; set; }
        public string SeedId { get; set; } = "";
        public long FixedTick { get; set; }
        public int DayNumber { get; set; } = 1;
        public float SimHours { get; set; }
        public string ClockText { get; set; } = "08:30";
        public string OutbreakPhase { get; set; } = "incipient";
        public string StateHash { get; set; } = "";
        public List<CoopSquadMemberDto> Squad { get; set; } = new();
        public List<PlaytestPlacedPieceDto> PlacedPieces { get; set; } = new();
        public List<PlaytestPowerNodeDto> PowerNodes { get; set; } = new();
        public List<PlaytestFireSpotDto> Fires { get; set; } = new();
        public List<PlaytestFarmPlotDto> FarmPlots { get; set; } = new();
        public string NearbyContainerLabel { get; set; } = "";
        public int NearbyLootCount { get; set; }
        public int InventoryItemCount { get; set; }
        public int Cash { get; set; }
        public int WantedStars { get; set; }
        public string Weather { get; set; } = "clear";
        public int ActiveVehicles { get; set; }
        public int FortificationCount { get; set; }
        public Dictionary<string, int> FactionStandings { get; set; } = new();
        public List<CoopChatPingDto> RecentMessages { get; set; } = new();

        public int CountSyncedEntities() =>
            (Squad?.Count ?? 0)
            + (PlacedPieces?.Count ?? 0)
            + (PowerNodes?.Count ?? 0)
            + (Fires?.Count ?? 0)
            + (FarmPlots?.Count ?? 0)
            + NearbyLootCount
            + InventoryItemCount;
    }

    public sealed class CoopClientActionPacket
    {
        public uint RequestId { get; set; }
        public int SenderPeerId { get; set; }
        public long ClientSentTicks { get; set; }
        public string Action { get; set; } = "";
        public Dictionary<string, JsonElement> Args { get; set; } = new();
    }

    public sealed class CoopActionAckPacket
    {
        public uint RequestId { get; set; }
        public bool Ok { get; set; }
        public string Action { get; set; } = "";
        public string Summary { get; set; } = "";
        public long EchoClientTicks { get; set; }
        public long HostTick { get; set; }
    }

    public static class GodotCoopPacketCodec
    {
        private const int HeaderBytes = 13;
        private const int MaxJsonPayloadBytes = 256 * 1024;
        private static readonly byte[] Magic = { (byte)'Z', (byte)'M', (byte)'P', (byte)'1' };

        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        public static byte[] Encode<T>(CoopPacketKind kind, uint sequence, T payload)
        {
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
            var frame = new byte[HeaderBytes + jsonBytes.Length];
            Buffer.BlockCopy(Magic, 0, frame, 0, 4);
            frame[4] = (byte)kind;
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(5, 4), sequence);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(9, 4), jsonBytes.Length);
            Buffer.BlockCopy(jsonBytes, 0, frame, HeaderBytes, jsonBytes.Length);
            return frame;
        }

        public static bool TryDecode(byte[] frame, out CoopDecodedEnvelope envelope)
        {
            envelope = default;
            if (frame == null || frame.Length < HeaderBytes) return false;
            if (frame[0] != Magic[0] || frame[1] != Magic[1] || frame[2] != Magic[2] || frame[3] != Magic[3])
                return false;

            var kind = (CoopPacketKind)frame[4];
            var seq = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(5, 4));
            var len = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(9, 4));
            if (len < 0 || len > MaxJsonPayloadBytes || HeaderBytes + len > frame.Length) return false;

            envelope = new CoopDecodedEnvelope
            {
                Kind = kind,
                Sequence = seq,
                JsonPayload = Encoding.UTF8.GetString(frame, HeaderBytes, len)
            };
            return true;
        }

        public static T DeserializePayload<T>(string json) =>
            string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, JsonOptions);

        public static CoopWorldStatePacket BuildStatePacket(
            GameSimWorldHost simHost,
            GameSimFrame frame,
            IReadOnlyList<CoopChatPingDto> recentMessages,
            bool fullSnapshot)
        {
            var playtest = simHost != null ? SafeGetPlaytest(simHost) : null;
            var squad = BuildSquadList(frame, playtest);
            var pkt = new CoopWorldStatePacket
            {
                IsFullSnapshot = fullSnapshot,
                SeedId = frame?.SeedId ?? playtest?.SeedId ?? "",
                FixedTick = frame?.FixedTick ?? playtest?.Tick ?? 0L,
                DayNumber = frame?.DayNumber ?? 1,
                SimHours = frame?.SimHours ?? (float)(playtest?.SimHours ?? 8.5),
                ClockText = frame?.ClockText ?? "08:30",
                OutbreakPhase = frame?.OutbreakPhase ?? "incipient",
                StateHash = frame?.StateHash ?? "",
                Squad = squad,
                PlacedPieces = playtest?.Base?.PlacedPieces ?? new List<PlaytestPlacedPieceDto>(),
                PowerNodes = playtest?.Base?.PowerNodes ?? new List<PlaytestPowerNodeDto>(),
                Fires = playtest?.Base?.Fires ?? new List<PlaytestFireSpotDto>(),
                FarmPlots = playtest?.Base?.FarmPlots ?? new List<PlaytestFarmPlotDto>(),
                NearbyContainerLabel = playtest?.Inventory?.NearbyContainerLabel ?? "",
                NearbyLootCount = playtest?.Inventory?.NearbyLoot?.Count ?? 0,
                InventoryItemCount = playtest?.Inventory?.Items?.Count ?? 0,
                Cash = playtest?.Inventory?.Cash ?? 0,
                WantedStars = playtest?.WorldMeta?.WantedStars ?? 0,
                ActiveVehicles = frame?.Cars?.Count ?? 0,
                FortificationCount = playtest?.Base?.PlacedPieces?.Count ?? 0,
                FactionStandings = playtest?.WorldMeta?.FactionStandings != null
                    ? new Dictionary<string, int>(playtest.WorldMeta.FactionStandings)
                    : new Dictionary<string, int>(),
                RecentMessages = recentMessages != null ? new List<CoopChatPingDto>(recentMessages) : new List<CoopChatPingDto>()
            };
            return pkt;
        }

        private static PlaytestStateSnapshot SafeGetPlaytest(GameSimWorldHost simHost)
        {
            try { return simHost.GetPlaytestState(); }
            catch { return null; }
        }

        private static List<CoopSquadMemberDto> BuildSquadList(GameSimFrame frame, PlaytestStateSnapshot playtest)
        {
            var list = new List<CoopSquadMemberDto>(6);
            var weapon = playtest?.Combat?.EquippedWeaponName ?? "Unarmed";
            var hp = playtest?.Health?.Hp ?? 100f;

            if (frame?.Player != null)
            {
                list.Add(new CoopSquadMemberDto
                {
                    Id = 0,
                    Name = "Leader",
                    X = frame.Player.X,
                    Y = frame.Player.Y,
                    Z = frame.Player.Z,
                    Yaw = frame.Player.Yaw,
                    Health = hp,
                    Order = "Leader",
                    Intent = frame.Player.Moving ? "Move" : "Hold",
                    EquippedWeapon = weapon
                });
            }

            if (frame?.Squad == null) return list;
            for (var i = 0; i < frame.Squad.Count; i++)
            {
                var s = frame.Squad[i];
                list.Add(new CoopSquadMemberDto
                {
                    Id = s.Id,
                    Name = s.Name ?? $"Squad-{s.Id}",
                    X = s.X,
                    Y = s.Y,
                    Z = s.Z,
                    Yaw = s.Yaw,
                    Health = s.Health,
                    Order = s.Order ?? "",
                    Intent = s.Intent ?? "",
                    EquippedWeapon = weapon
                });
            }
            return list;
        }
    }
}
