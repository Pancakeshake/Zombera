// Assign shared architectural finishes to the active rooms while preserving the furniture and rug batches.
using System;
using Godot;
using Finish = Zombera.GodotSpike.GodotKitLibrary.Finish;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static Finish IconicFloorFinish(string role) => role switch
        {
            "Bar" => Finish.Laminate,
            "ExamRoom" or "Booking" or "Concourse" => Finish.Tile,
            _ => Finish.ConcreteFloor
        };

        private void EmitRoomFinish(ref int cursor, Basis rot, Vector3 origin, float x, float z, float w, float d,
            float y, float limX, float limZ, string role, RoomFunction function, bool shop, bool residential)
        {
            // The kit supplies continuous treads, landings and their printed numbers in a measured stairwell.
            if (role == "Stairwell" && _selectedKit?.Stairs is { Length: > 0 }) return;
            if (EmitIconicRoomFloorFinish(ref cursor, rot, origin, x, z, w, d, y, limX, limZ, role)) return;
            if (function == RoomFunction.Restroom)
            {
                EmitClampedFloorSlab(ref cursor, rot, origin, x, y, z, w, 0.016f, d, RestroomTileBlue, limX, limZ, Finish.Tile);
                EmitRestroomMatDetail(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
            }
            else if (function == RoomFunction.Storage)
            {
                EmitClampedFloorSlab(ref cursor, rot, origin, x, y, z, w, 0.016f, d, StorageConcrete, limX, limZ, Finish.ConcreteFloor);
                EmitStorageTrimDetail(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
            }
            else if (shop && IsSalesRoom(role, w, d))
                EmitRetailTileFloor(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
            else if (function == RoomFunction.Corridor && !residential)
            {
                EmitTiledCorridor(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
                EmitCorridorRunnerDetail(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
            }
            else
                EmitLivingAreaFloor(ref cursor, rot, origin, x, z, w, d, y, limX, limZ, function);
            if (!residential || !_hasKitBounds)
                EmitRoomPerimeterBaseboards(ref cursor, rot, origin, x, z, w, d, y, limX, limZ);
        }

        private void EmitLivingAreaFloor(ref int cursor, Basis rot, Vector3 origin, float x, float z, float w, float d,
            float y, float limX, float limZ, RoomFunction function)
        {
            var (floor, rug) = PickRoomFloorColors(function);
            var finish = function == RoomFunction.Kitchen ? Finish.Tile : Finish.Laminate;
            EmitClampedFloorSlab(ref cursor, rot, origin, x, y, z, w, 0.016f, d, floor, limX, limZ, finish);
            if (_authoredKitId.Length > 0 || rug.A <= 0.1f || w < 1.8f || d < 1.8f) return;
            float rw = MathF.Min(w * 0.68f, 3.4f), rd = MathF.Min(d * 0.66f, 2.8f);
            EmitClampedFloorSlab(ref cursor, rot, origin, x, y + 0.008f, z, rw, 0.010f, rd, rug.Darkened(0.18f), limX, limZ);
            EmitClampedFloorSlab(ref cursor, rot, origin, x, y + 0.013f, z, rw - 0.18f, 0.009f, rd - 0.18f, rug, limX, limZ);
        }
    }
}
