// Scope: mapping between the persisted vehicle payload and the Unity-free restore records.
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private static List<VehicleRestoreRecord> MergeRecords(VehicleSaveData saveData)
        {
            var records = new List<VehicleRestoreRecord>(
                (saveData.vehicles?.Count ?? 0) + (saveData.unresolved?.Count ?? 0));
            AppendRecords(saveData.vehicles, records);
            AppendRecords(saveData.unresolved, records);
            return records;
        }

        private static void AppendRecords(List<VehicleSaveEntry> source, List<VehicleRestoreRecord> target)
        {
            if (source == null) return;

            for (var i = 0; i < source.Count; i++)
            {
                var entry = source[i];
                if (entry == null) continue;
                target.Add(ToRecord(entry));
            }
        }

        private static VehicleRestoreRecord ToRecord(VehicleSaveEntry entry)
        {
            return new VehicleRestoreRecord
            {
                WorldSeed = entry.worldSeed,
                Kind = entry.kind,
                SourceName = entry.sourceName ?? string.Empty,
                ModelKey = entry.modelKey ?? string.Empty,
                HomeX = entry.homeX,
                HomeZ = entry.homeZ,
                X = entry.x,
                Y = entry.y,
                Z = entry.z,
                Yaw = entry.yaw,
                Health = entry.health,
                ArmourLevel = entry.armourLevel,
                WasSeated = entry.wasSeated
            };
        }

        private static VehicleSaveEntry ToSaveEntry(VehicleRestoreRecord record)
        {
            return new VehicleSaveEntry
            {
                worldSeed = record.WorldSeed,
                kind = record.Kind,
                sourceName = record.SourceName,
                modelKey = record.ModelKey,
                homeX = record.HomeX,
                homeZ = record.HomeZ,
                x = record.X,
                y = record.Y,
                z = record.Z,
                yaw = record.Yaw,
                health = record.Health,
                armourLevel = record.ArmourLevel,
                wasSeated = record.WasSeated
            };
        }
    }
}
