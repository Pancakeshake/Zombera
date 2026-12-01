// GodotCoopWorldSyncPackets.cs — G41 compact binary delta codecs for live multi-PC co-op world replication.
// Versioned header "ZCS1", BinaryWriter/BinaryReader only, zero JSON. Covers destruction, loot locks,
// fire, vehicles, <=64 nearest quantized zombies, and remote co-op peer poses (<= 1 KB/tick, zero-alloc EncodeInto).
using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.GodotSpike.CoopSync
{
    public struct BuildingDestructionDelta { public int BuildingIndex; public uint WallMask; public bool Collapsed; public byte DamageSource; }
    public struct LootContainerDelta { public int ContainerId; public bool IsSearched; public uint TakenItemMask; public int ActorPeerId; } // ActorPeerId = server claim lock
    public struct VehicleStateDelta { public int VehicleId; public float PosX, PosZ, Yaw, Speed, Fuel; public int DriverPeerId; public bool HeadlightsOn, SirenOn; }
    public struct FireCellDelta { public int CellX, CellZ; public byte Intensity; public bool Extinguished; }
    public struct ZombieEntry { public short Id, Qx, Qz, QYaw, Hp; public byte GoreMask; } // quantized int16 world coords
    public struct RemotePeerPoseDelta { public int PeerId; public short Qx, Qz, QYaw; public byte HealthPct; public byte Flags; } // 12 B/peer

    // Aggregate per-tick replication batch; carries a sequence number for stale-packet rejection and acks.
    public sealed class WorldDeltaBatch
    {
        public uint Seq;
        public bool IsFullSnapshot;
        public List<BuildingDestructionDelta> Buildings = new();
        public List<LootContainerDelta> Loot = new();
        public List<VehicleStateDelta> Vehicles = new();
        public List<FireCellDelta> Fires = new();
        public List<ZombieEntry> Zombies = new(); // <= 64 nearest
        public List<RemotePeerPoseDelta> Peers = new(); // <= 8 co-op allies

        public int Count => Buildings.Count + Loot.Count + Vehicles.Count + Fires.Count + Zombies.Count + Peers.Count;

        public void Clear()
        {
            Seq = 0; IsFullSnapshot = false;
            Buildings.Clear(); Loot.Clear(); Vehicles.Clear(); Fires.Clear(); Zombies.Clear(); Peers.Clear();
        }
    }

    public static class WorldSyncCodec
    {
        public const float PosScale = 16f;      // 16 quant-units/metre -> +/-2048 m in int16
        public const float YawScale = 10430.38f; // 32767 / PI
        public const int MaxZombiesPerPacket = 64;
        public const int MaxPeersPerPacket = 8;
        private static readonly byte[] Magic = { (byte)'Z', (byte)'C', (byte)'S', (byte)'1' };

        [ThreadStatic] private static MemoryStream _scratchMs;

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

        public static byte[] Encode(WorldDeltaBatch b)
        {
            var ms = _scratchMs ??= new MemoryStream(1536);
            ms.SetLength(0);
            WriteBatch(ms, b);
            var len = (int)ms.Length;
            var outBytes = new byte[len];
            Buffer.BlockCopy(ms.GetBuffer(), 0, outBytes, 0, len);
            return outBytes;
        }

        // Zero-GC hot-path encoder writing directly into a caller-owned buffer.
        public static int EncodeInto(WorldDeltaBatch b, byte[] destination)
        {
            if (b == null || destination == null || destination.Length < 19) return 0;
            var ms = _scratchMs ??= new MemoryStream(1536);
            ms.SetLength(0);
            WriteBatch(ms, b);
            var len = (int)ms.Length;
            if (len > destination.Length) return 0;
            Buffer.BlockCopy(ms.GetBuffer(), 0, destination, 0, len);
            return len;
        }

        private static void WriteBatch(MemoryStream ms, WorldDeltaBatch b)
        {
            using var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true);
            w.Write(Magic);
            w.Write(b.Seq);
            w.Write(b.IsFullSnapshot);
            w.Write((ushort)b.Buildings.Count);
            for (var i = 0; i < b.Buildings.Count; i++) { var d = b.Buildings[i]; w.Write(d.BuildingIndex); w.Write(d.WallMask); w.Write(d.Collapsed); w.Write(d.DamageSource); }
            w.Write((ushort)b.Loot.Count);
            for (var i = 0; i < b.Loot.Count; i++) { var d = b.Loot[i]; w.Write(d.ContainerId); w.Write(d.IsSearched); w.Write(d.TakenItemMask); w.Write(d.ActorPeerId); }
            w.Write((ushort)b.Vehicles.Count);
            for (var i = 0; i < b.Vehicles.Count; i++) { var d = b.Vehicles[i]; w.Write(d.VehicleId); w.Write(d.PosX); w.Write(d.PosZ); w.Write(d.Yaw); w.Write(d.Speed); w.Write(d.Fuel); w.Write(d.DriverPeerId); w.Write(d.HeadlightsOn); w.Write(d.SirenOn); }
            w.Write((ushort)b.Fires.Count);
            for (var i = 0; i < b.Fires.Count; i++) { var d = b.Fires[i]; w.Write(d.CellX); w.Write(d.CellZ); w.Write(d.Intensity); w.Write(d.Extinguished); }
            var zn = b.Zombies.Count > MaxZombiesPerPacket ? MaxZombiesPerPacket : b.Zombies.Count;
            w.Write((ushort)zn);
            for (var i = 0; i < zn; i++) { var z = b.Zombies[i]; w.Write(z.Id); w.Write(z.Qx); w.Write(z.Qz); w.Write(z.QYaw); w.Write(z.Hp); w.Write(z.GoreMask); }
            var pn = b.Peers.Count > MaxPeersPerPacket ? MaxPeersPerPacket : b.Peers.Count;
            if (pn > 0)
            {
                w.Write((ushort)pn);
                for (var i = 0; i < pn; i++) { var p = b.Peers[i]; w.Write(p.PeerId); w.Write(p.Qx); w.Write(p.Qz); w.Write(p.QYaw); w.Write(p.HealthPct); w.Write(p.Flags); }
            }
            w.Flush();
        }

        public static bool TryDecode(byte[] frame, out WorldDeltaBatch batch)
        {
            batch = null;
            if (frame == null || frame.Length < 19) return false;
            if (frame[0] != Magic[0] || frame[1] != Magic[1] || frame[2] != Magic[2] || frame[3] != Magic[3]) return false;
            try
            {
                using var ms = new MemoryStream(frame, writable: false);
                using var r = new BinaryReader(ms);
                r.ReadBytes(4);
                var b = new WorldDeltaBatch { Seq = r.ReadUInt32(), IsFullSnapshot = r.ReadBoolean() };
                int n = r.ReadUInt16();
                for (var i = 0; i < n; i++) b.Buildings.Add(new BuildingDestructionDelta { BuildingIndex = r.ReadInt32(), WallMask = r.ReadUInt32(), Collapsed = r.ReadBoolean(), DamageSource = r.ReadByte() });
                n = r.ReadUInt16();
                for (var i = 0; i < n; i++) b.Loot.Add(new LootContainerDelta { ContainerId = r.ReadInt32(), IsSearched = r.ReadBoolean(), TakenItemMask = r.ReadUInt32(), ActorPeerId = r.ReadInt32() });
                n = r.ReadUInt16();
                for (var i = 0; i < n; i++) b.Vehicles.Add(new VehicleStateDelta { VehicleId = r.ReadInt32(), PosX = r.ReadSingle(), PosZ = r.ReadSingle(), Yaw = r.ReadSingle(), Speed = r.ReadSingle(), Fuel = r.ReadSingle(), DriverPeerId = r.ReadInt32(), HeadlightsOn = r.ReadBoolean(), SirenOn = r.ReadBoolean() });
                n = r.ReadUInt16();
                for (var i = 0; i < n; i++) b.Fires.Add(new FireCellDelta { CellX = r.ReadInt32(), CellZ = r.ReadInt32(), Intensity = r.ReadByte(), Extinguished = r.ReadBoolean() });
                n = r.ReadUInt16();
                for (var i = 0; i < n; i++) b.Zombies.Add(new ZombieEntry { Id = r.ReadInt16(), Qx = r.ReadInt16(), Qz = r.ReadInt16(), QYaw = r.ReadInt16(), Hp = r.ReadInt16(), GoreMask = r.ReadByte() });
                if (ms.Position + 2 <= ms.Length)
                {
                    n = r.ReadUInt16();
                    for (var i = 0; i < n && ms.Position + 12 <= ms.Length; i++)
                        b.Peers.Add(new RemotePeerPoseDelta { PeerId = r.ReadInt32(), Qx = r.ReadInt16(), Qz = r.ReadInt16(), QYaw = r.ReadInt16(), HealthPct = r.ReadByte(), Flags = r.ReadByte() });
                }
                batch = b;
                return true;
            }
            catch (EndOfStreamException) { return false; }
        }
    }
}
