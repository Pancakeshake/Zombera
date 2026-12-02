// GodotCoopWorldSyncPackets.cs — G41/L19 zero-allocation binary delta codec for live multi-PC co-op replication.
// Versioned header "ZCS2" (with "ZCS1" read compat), BinaryPrimitives on Span<byte>, zero MemoryStream/BinaryWriter/JSON.
// Covers buildings, anti-dupe loot locks, vehicles+occupancy, fires, fortification/barricade HP, <=64 AOI zombies, and <=8 peers.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Zombera.GodotSpike.CoopSync
{
    public struct BuildingDestructionDelta { public int BuildingIndex; public uint WallMask; public bool Collapsed; public byte DamageSource; }
    public struct LootContainerDelta { public int ContainerId; public bool IsSearched; public uint TakenItemMask; public int ActorPeerId; }
    public struct VehicleStateDelta
    {
        public int VehicleId;
        public float PosX, PosZ, Yaw, Speed, Fuel;
        public int DriverPeerId;
        public bool HeadlightsOn, SirenOn;
        public byte OccupantMask;
        public byte HpPct;
    }
    public struct FireCellDelta { public int CellX, CellZ; public byte Intensity; public bool Extinguished; }
    public struct ZombieEntry { public short Id, Qx, Qz, QYaw, Hp; public byte GoreMask; }
    public struct RemotePeerPoseDelta { public int PeerId; public short Qx, Qz, QYaw; public byte HealthPct; public byte Flags; }
    public struct FortificationHpDelta
    {
        public int FortificationId;
        public short Qx, Qz, Hp, MaxHp;
        public byte Kind, Flags; // Flags bit 0 = Destroyed, bit 1 = Powered
        public bool IsDestroyed => (Flags & 1) != 0 || Hp <= 0;
        public bool IsPowered => (Flags & 2) != 0;
    }

    public sealed class WorldDeltaBatch
    {
        public uint Seq;
        public bool IsFullSnapshot;
        public List<BuildingDestructionDelta> Buildings = new(16);
        public List<LootContainerDelta> Loot = new(16);
        public List<VehicleStateDelta> Vehicles = new(8);
        public List<FireCellDelta> Fires = new(16);
        public List<ZombieEntry> Zombies = new(WorldSyncCodec.MaxZombiesPerPacket);
        public List<RemotePeerPoseDelta> Peers = new(WorldSyncCodec.MaxPeersPerPacket);
        public List<FortificationHpDelta> Fortifications = new(16);

        public int Count => Buildings.Count + Loot.Count + Vehicles.Count + Fires.Count + Zombies.Count + Peers.Count + Fortifications.Count;

        public void Clear()
        {
            Seq = 0; IsFullSnapshot = false;
            Buildings.Clear(); Loot.Clear(); Vehicles.Clear(); Fires.Clear();
            Zombies.Clear(); Peers.Clear(); Fortifications.Clear();
        }
    }

    public static class WorldSyncCodec
    {
        public const float PosScale = 16f;
        public const float YawScale = 10430.38f;
        public const int MaxZombiesPerPacket = 64;
        public const int MaxPeersPerPacket = 8;
        public const int DefaultMaxTickBytes = 1024;
        public const int HeaderBytes = 9;
        public const int BuildingBytes = 10;
        public const int LootBytes = 13;
        public const int VehicleV1Bytes = 30;
        public const int VehicleV2Bytes = 32;
        public const int FireBytes = 10;
        public const int ZombieBytes = 11;
        public const int PeerBytes = 12;
        public const int FortificationBytes = 14;
        private const int SectionCountOverheadV2 = 14; // 7 x uint16 counts
        private const int MaxEntriesPerSection = 4096;

        public static short QuantPos(float m) => (short)Math.Clamp(m * PosScale, short.MinValue, short.MaxValue);
        public static float DequantPos(short q) => q / PosScale;
        public static short QuantYaw(float rad) => (short)Math.Clamp(WrapAngleRad(rad) * YawScale, short.MinValue, short.MaxValue);
        public static float DequantYaw(short q) => q / YawScale;

        public static float WrapAngleRad(float rad)
        {
            var a = (rad + MathF.PI) % (MathF.PI * 2f);
            if (a < 0f) a += MathF.PI * 2f;
            return a - MathF.PI;
        }

        public static bool IsWorldSyncFrame(ReadOnlySpan<byte> frame) =>
            frame.Length >= HeaderBytes && frame[0] == (byte)'Z' && frame[1] == (byte)'C' && frame[2] == (byte)'S'
            && (frame[3] == (byte)'2' || frame[3] == (byte)'1');

        public static int MeasureBytes(WorldDeltaBatch b)
        {
            if (b == null) return 0;
            var zn = b.Zombies.Count > MaxZombiesPerPacket ? MaxZombiesPerPacket : b.Zombies.Count;
            var pn = b.Peers.Count > MaxPeersPerPacket ? MaxPeersPerPacket : b.Peers.Count;
            return HeaderBytes + SectionCountOverheadV2
                + b.Buildings.Count * BuildingBytes
                + b.Loot.Count * LootBytes
                + b.Vehicles.Count * VehicleV2Bytes
                + b.Fires.Count * FireBytes
                + zn * ZombieBytes
                + pn * PeerBytes
                + b.Fortifications.Count * FortificationBytes;
        }

        public static byte[] Encode(WorldDeltaBatch b)
        {
            var len = MeasureBytes(b);
            if (len <= 0) return Array.Empty<byte>();
            var outBytes = new byte[len];
            var written = EncodeInto(b, outBytes.AsSpan());
            return written == len ? outBytes : Array.Empty<byte>();
        }

        public static int EncodeInto(WorldDeltaBatch b, byte[] destination) =>
            destination == null ? 0 : EncodeInto(b, destination.AsSpan());

        // Strict zero-GC hot-path encoder writing directly to Span<byte> via BinaryPrimitives.
        public static int EncodeInto(WorldDeltaBatch b, Span<byte> dest)
        {
            if (b == null) return 0;
            var required = MeasureBytes(b);
            if (required <= 0 || dest.Length < required) return 0;

            var pos = 0;
            dest[pos++] = (byte)'Z'; dest[pos++] = (byte)'C'; dest[pos++] = (byte)'S'; dest[pos++] = (byte)'2';
            WriteU32(dest, ref pos, b.Seq);
            dest[pos++] = (byte)(b.IsFullSnapshot ? 1 : 0);

            WriteBuildings(dest, ref pos, b.Buildings);
            WriteLoot(dest, ref pos, b.Loot);
            WriteVehicles(dest, ref pos, b.Vehicles);
            WriteFires(dest, ref pos, b.Fires);
            WriteZombies(dest, ref pos, b.Zombies);
            WritePeers(dest, ref pos, b.Peers);
            WriteFortifications(dest, ref pos, b.Fortifications);
            return pos;
        }

        public static bool TryDecode(byte[] frame, out WorldDeltaBatch batch)
        {
            batch = null;
            if (frame == null) return false;
            var decoded = new WorldDeltaBatch();
            if (!TryDecodeInto(frame.AsSpan(), decoded)) return false;
            batch = decoded;
            return true;
        }

        // Strict zero-GC hot-path decoder populating caller-owned WorldDeltaBatch directly from ReadOnlySpan<byte>.
        public static bool TryDecodeInto(ReadOnlySpan<byte> frame, WorldDeltaBatch target)
        {
            if (target == null || !IsWorldSyncFrame(frame)) return false;
            target.Clear();
            var isV2 = frame[3] == (byte)'2';
            var pos = 4;
            target.Seq = ReadU32(frame, ref pos);
            target.IsFullSnapshot = frame[pos++] != 0;

            if (!ReadBuildings(frame, ref pos, target.Buildings)) return false;
            if (!ReadLoot(frame, ref pos, target.Loot)) return false;
            if (!ReadVehicles(frame, ref pos, target.Vehicles, isV2)) return false;
            if (!ReadFires(frame, ref pos, target.Fires)) return false;
            if (!ReadZombies(frame, ref pos, target.Zombies)) return false;
            if (!ReadPeers(frame, ref pos, target.Peers, optionalIfEof: !isV2)) return false;
            if (isV2 && !ReadFortifications(frame, ref pos, target.Fortifications)) return false;
            return true;
        }

        private static void WriteBuildings(Span<byte> d, ref int p, List<BuildingDestructionDelta> list)
        {
            WriteU16(d, ref p, (ushort)list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var x = list[i];
                WriteI32(d, ref p, x.BuildingIndex); WriteU32(d, ref p, x.WallMask);
                d[p++] = (byte)(x.Collapsed ? 1 : 0); d[p++] = x.DamageSource;
            }
        }

        private static void WriteLoot(Span<byte> d, ref int p, List<LootContainerDelta> list)
        {
            WriteU16(d, ref p, (ushort)list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var x = list[i];
                WriteI32(d, ref p, x.ContainerId); d[p++] = (byte)(x.IsSearched ? 1 : 0);
                WriteU32(d, ref p, x.TakenItemMask); WriteI32(d, ref p, x.ActorPeerId);
            }
        }

        private static void WriteVehicles(Span<byte> d, ref int p, List<VehicleStateDelta> list)
        {
            WriteU16(d, ref p, (ushort)list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var x = list[i];
                WriteI32(d, ref p, x.VehicleId); WriteF32(d, ref p, x.PosX); WriteF32(d, ref p, x.PosZ);
                WriteF32(d, ref p, x.Yaw); WriteF32(d, ref p, x.Speed); WriteF32(d, ref p, x.Fuel);
                WriteI32(d, ref p, x.DriverPeerId); d[p++] = (byte)(x.HeadlightsOn ? 1 : 0);
                d[p++] = (byte)(x.SirenOn ? 1 : 0); d[p++] = x.OccupantMask; d[p++] = x.HpPct;
            }
        }

        private static void WriteFires(Span<byte> d, ref int p, List<FireCellDelta> list)
        {
            WriteU16(d, ref p, (ushort)list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var x = list[i];
                WriteI32(d, ref p, x.CellX); WriteI32(d, ref p, x.CellZ);
                d[p++] = x.Intensity; d[p++] = (byte)(x.Extinguished ? 1 : 0);
            }
        }

        private static void WriteZombies(Span<byte> d, ref int p, List<ZombieEntry> list)
        {
            var n = list.Count > MaxZombiesPerPacket ? MaxZombiesPerPacket : list.Count;
            WriteU16(d, ref p, (ushort)n);
            for (var i = 0; i < n; i++)
            {
                var z = list[i];
                WriteI16(d, ref p, z.Id); WriteI16(d, ref p, z.Qx); WriteI16(d, ref p, z.Qz);
                WriteI16(d, ref p, z.QYaw); WriteI16(d, ref p, z.Hp); d[p++] = z.GoreMask;
            }
        }

        private static void WritePeers(Span<byte> d, ref int p, List<RemotePeerPoseDelta> list)
        {
            var n = list.Count > MaxPeersPerPacket ? MaxPeersPerPacket : list.Count;
            WriteU16(d, ref p, (ushort)n);
            for (var i = 0; i < n; i++)
            {
                var peer = list[i];
                WriteI32(d, ref p, peer.PeerId); WriteI16(d, ref p, peer.Qx); WriteI16(d, ref p, peer.Qz);
                WriteI16(d, ref p, peer.QYaw); d[p++] = peer.HealthPct; d[p++] = peer.Flags;
            }
        }

        private static void WriteFortifications(Span<byte> d, ref int p, List<FortificationHpDelta> list)
        {
            WriteU16(d, ref p, (ushort)list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var f = list[i];
                WriteI32(d, ref p, f.FortificationId); WriteI16(d, ref p, f.Qx); WriteI16(d, ref p, f.Qz);
                WriteI16(d, ref p, f.Hp); WriteI16(d, ref p, f.MaxHp); d[p++] = f.Kind; d[p++] = f.Flags;
            }
        }

        private static bool ReadBuildings(ReadOnlySpan<byte> s, ref int p, List<BuildingDestructionDelta> outList)
        {
            if (!TryReadCount(s, ref p, BuildingBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new BuildingDestructionDelta { BuildingIndex = ReadI32(s, ref p), WallMask = ReadU32(s, ref p), Collapsed = s[p++] != 0, DamageSource = s[p++] });
            return true;
        }

        private static bool ReadLoot(ReadOnlySpan<byte> s, ref int p, List<LootContainerDelta> outList)
        {
            if (!TryReadCount(s, ref p, LootBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new LootContainerDelta { ContainerId = ReadI32(s, ref p), IsSearched = s[p++] != 0, TakenItemMask = ReadU32(s, ref p), ActorPeerId = ReadI32(s, ref p) });
            return true;
        }

        private static bool ReadVehicles(ReadOnlySpan<byte> s, ref int p, List<VehicleStateDelta> outList, bool isV2)
        {
            var stride = isV2 ? VehicleV2Bytes : VehicleV1Bytes;
            if (!TryReadCount(s, ref p, stride, out var n)) return false;
            for (var i = 0; i < n; i++)
            {
                var v = new VehicleStateDelta
                {
                    VehicleId = ReadI32(s, ref p), PosX = ReadF32(s, ref p), PosZ = ReadF32(s, ref p),
                    Yaw = ReadF32(s, ref p), Speed = ReadF32(s, ref p), Fuel = ReadF32(s, ref p),
                    DriverPeerId = ReadI32(s, ref p), HeadlightsOn = s[p++] != 0, SirenOn = s[p++] != 0
                };
                if (isV2) { v.OccupantMask = s[p++]; v.HpPct = s[p++]; }
                else { v.OccupantMask = (byte)(v.DriverPeerId > 0 ? 1 : 0); v.HpPct = 100; }
                outList.Add(v);
            }
            return true;
        }

        private static bool ReadFires(ReadOnlySpan<byte> s, ref int p, List<FireCellDelta> outList)
        {
            if (!TryReadCount(s, ref p, FireBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new FireCellDelta { CellX = ReadI32(s, ref p), CellZ = ReadI32(s, ref p), Intensity = s[p++], Extinguished = s[p++] != 0 });
            return true;
        }

        private static bool ReadZombies(ReadOnlySpan<byte> s, ref int p, List<ZombieEntry> outList)
        {
            if (!TryReadCount(s, ref p, ZombieBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new ZombieEntry { Id = ReadI16(s, ref p), Qx = ReadI16(s, ref p), Qz = ReadI16(s, ref p), QYaw = ReadI16(s, ref p), Hp = ReadI16(s, ref p), GoreMask = s[p++] });
            return true;
        }

        private static bool ReadPeers(ReadOnlySpan<byte> s, ref int p, List<RemotePeerPoseDelta> outList, bool optionalIfEof)
        {
            if (optionalIfEof && p + 2 > s.Length) return true;
            if (!TryReadCount(s, ref p, PeerBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new RemotePeerPoseDelta { PeerId = ReadI32(s, ref p), Qx = ReadI16(s, ref p), Qz = ReadI16(s, ref p), QYaw = ReadI16(s, ref p), HealthPct = s[p++], Flags = s[p++] });
            return true;
        }

        private static bool ReadFortifications(ReadOnlySpan<byte> s, ref int p, List<FortificationHpDelta> outList)
        {
            if (!TryReadCount(s, ref p, FortificationBytes, out var n)) return false;
            for (var i = 0; i < n; i++)
                outList.Add(new FortificationHpDelta { FortificationId = ReadI32(s, ref p), Qx = ReadI16(s, ref p), Qz = ReadI16(s, ref p), Hp = ReadI16(s, ref p), MaxHp = ReadI16(s, ref p), Kind = s[p++], Flags = s[p++] });
            return true;
        }

        private static bool TryReadCount(ReadOnlySpan<byte> s, ref int p, int stride, out int count)
        {
            count = 0;
            if (p + 2 > s.Length) return false;
            count = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(p, 2));
            p += 2;
            return count <= MaxEntriesPerSection && (long)count * stride <= s.Length - p;
        }

        private static void WriteI16(Span<byte> d, ref int p, short v) { BinaryPrimitives.WriteInt16LittleEndian(d.Slice(p, 2), v); p += 2; }
        private static void WriteU16(Span<byte> d, ref int p, ushort v) { BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(p, 2), v); p += 2; }
        private static void WriteI32(Span<byte> d, ref int p, int v) { BinaryPrimitives.WriteInt32LittleEndian(d.Slice(p, 4), v); p += 4; }
        private static void WriteU32(Span<byte> d, ref int p, uint v) { BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(p, 4), v); p += 4; }
        private static void WriteF32(Span<byte> d, ref int p, float v) { BinaryPrimitives.WriteSingleLittleEndian(d.Slice(p, 4), v); p += 4; }
        private static short ReadI16(ReadOnlySpan<byte> s, ref int p) { var v = BinaryPrimitives.ReadInt16LittleEndian(s.Slice(p, 2)); p += 2; return v; }
        private static int ReadI32(ReadOnlySpan<byte> s, ref int p) { var v = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(p, 4)); p += 4; return v; }
        private static uint ReadU32(ReadOnlySpan<byte> s, ref int p) { var v = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(p, 4)); p += 4; return v; }
        private static float ReadF32(ReadOnlySpan<byte> s, ref int p) { var v = BinaryPrimitives.ReadSingleLittleEndian(s.Slice(p, 4)); p += 4; return v; }
    }
}
