// GodotCoopWorldSyncPackets.cs — G41 compact binary delta codecs for live multi-PC co-op world replication.
// Versioned header "ZCS1", BinaryWriter/BinaryReader only, zero JSON. Covers destruction, loot, fire, vehicles, zombies.
using System.Collections.Generic;
using System.IO;

namespace Zombera.GodotSpike.CoopSync
{
    public struct BuildingDestructionDelta { public int BuildingIndex; public uint WallMask; public bool Collapsed; public byte DamageSource; }
    public struct LootContainerDelta { public int ContainerId; public bool IsSearched; public uint TakenItemMask; public int ActorPeerId; } // ActorPeerId = server claim lock
    public struct VehicleStateDelta { public int VehicleId; public float PosX, PosZ, Yaw, Speed, Fuel; public int DriverPeerId; public bool HeadlightsOn, SirenOn; }
    public struct FireCellDelta { public int CellX, CellZ; public byte Intensity; public bool Extinguished; }
    public struct ZombieEntry { public short Id, Qx, Qz, QYaw, Hp; public byte GoreMask; } // quantized int16 world coords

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
        public int Count => Buildings.Count + Loot.Count + Vehicles.Count + Fires.Count + Zombies.Count;
    }

    public static class WorldSyncCodec
    {
        public const float PosScale = 16f;      // 16 quant-units/metre -> +/-2048 m in int16
        public const float YawScale = 10430.38f; // 32767 / PI
        private static readonly byte[] Magic = { (byte)'Z', (byte)'C', (byte)'S', (byte)'1' };

        public static short QuantPos(float m) => (short)System.Math.Clamp(m * PosScale, short.MinValue, short.MaxValue);
        public static float DequantPos(short q) => q / PosScale;
        public static short QuantYaw(float rad) => (short)System.Math.Clamp(rad * YawScale, short.MinValue, short.MaxValue);
        public static float DequantYaw(short q) => q / YawScale;

        public static byte[] Encode(WorldDeltaBatch b)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Magic);
            w.Write(b.Seq);
            w.Write(b.IsFullSnapshot);
            w.Write((ushort)b.Buildings.Count);
            foreach (var d in b.Buildings) { w.Write(d.BuildingIndex); w.Write(d.WallMask); w.Write(d.Collapsed); w.Write(d.DamageSource); }
            w.Write((ushort)b.Loot.Count);
            foreach (var d in b.Loot) { w.Write(d.ContainerId); w.Write(d.IsSearched); w.Write(d.TakenItemMask); w.Write(d.ActorPeerId); }
            w.Write((ushort)b.Vehicles.Count);
            foreach (var d in b.Vehicles) { w.Write(d.VehicleId); w.Write(d.PosX); w.Write(d.PosZ); w.Write(d.Yaw); w.Write(d.Speed); w.Write(d.Fuel); w.Write(d.DriverPeerId); w.Write(d.HeadlightsOn); w.Write(d.SirenOn); }
            w.Write((ushort)b.Fires.Count);
            foreach (var d in b.Fires) { w.Write(d.CellX); w.Write(d.CellZ); w.Write(d.Intensity); w.Write(d.Extinguished); }
            var zn = b.Zombies.Count > 64 ? 64 : b.Zombies.Count;
            w.Write((ushort)zn);
            for (var i = 0; i < zn; i++) { var z = b.Zombies[i]; w.Write(z.Id); w.Write(z.Qx); w.Write(z.Qz); w.Write(z.QYaw); w.Write(z.Hp); w.Write(z.GoreMask); }
            w.Flush();
            return ms.ToArray();
        }

        public static bool TryDecode(byte[] frame, out WorldDeltaBatch batch)
        {
            batch = null;
            if (frame == null || frame.Length < 9) return false;
            if (frame[0] != Magic[0] || frame[1] != Magic[1] || frame[2] != Magic[2] || frame[3] != Magic[3]) return false;
            using var ms = new MemoryStream(frame);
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
            batch = b;
            return true;
        }
    }
}
