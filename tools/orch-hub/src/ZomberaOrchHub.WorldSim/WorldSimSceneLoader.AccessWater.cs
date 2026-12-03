// Decode the exported hydrology grid while conditioning a seed's road network.
using System;
using System.Text.Json;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class WorldSimSceneLoader
    {
        private static Func<Vector2, bool> ReadAccessWater(JsonElement root, WorldTerrainSampler terrain)
        {
            if (terrain == null || !root.TryGetProperty("water", out var water) || water.ValueKind != JsonValueKind.Object
                || !water.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.String
                || !data.TryGetBytesFromBase64(out var cells) || cells.LongLength != (long)terrain.GridWidth * terrain.GridHeight)
                return null;

            return p =>
            {
                int x = (int)MathF.Floor((p.x - terrain.OriginX) / terrain.CellSize);
                int z = (int)MathF.Floor((p.y - terrain.OriginZ) / terrain.CellSize);
                return (uint)x < terrain.GridWidth && (uint)z < terrain.GridHeight && cells[z * terrain.GridWidth + x] != 0;
            };
        }
    }
}
