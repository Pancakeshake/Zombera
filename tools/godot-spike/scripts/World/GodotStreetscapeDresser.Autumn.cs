using System;
using Godot;

namespace Zombera.GodotSpike;

// Record the crowns of actual broadleaf street trees after placement exclusions.
public sealed partial class GodotStreetscapeDresser
{
    private void IndexAutumnCanopies(Cell cell)
    {
        cell.AutumnCanopies.Clear();
        foreach (var p in cell.Props)
        {
            var proto = _protos[p.Proto];
            if (IsDeciduousTree(proto.Name))
                cell.AutumnCanopies.Add(new Vector3(p.X, p.Y + proto.BaseH * p.Sy * .68f, p.Z));
        }
    }

    internal static bool IsDeciduousTree(string name) => name == "SM_Tree_Street" ||
        name.StartsWith("SM_Tree_Oak", StringComparison.Ordinal) || name.StartsWith("SM_Tree_Birch", StringComparison.Ordinal) ||
        name.StartsWith("SM_Tree_Maple", StringComparison.Ordinal);

    internal bool TryNearbyAutumnCanopy(Vector2 focus, out Vector3 canopy)
    {
        const float range = 22f;
        canopy = default;
        float nearest = range * range;
        int lowX = Mathf.FloorToInt((focus.X - range) / CellM), highX = Mathf.FloorToInt((focus.X + range) / CellM);
        int lowZ = Mathf.FloorToInt((focus.Y - range) / CellM), highZ = Mathf.FloorToInt((focus.Y + range) / CellM);
        for (int x = lowX; x <= highX; ++x)
            for (int z = lowZ; z <= highZ; ++z)
                FindNearestCanopy(((long)x << 32) | (uint)z, focus, ref canopy, ref nearest);
        return nearest < range * range;
    }

    private void FindNearestCanopy(long key, Vector2 focus, ref Vector3 result, ref float nearest)
    {
        if (!_streamer.IsCellLive(key) || !_cells.TryGetValue(key, out var cell))
            return;
        foreach (var crown in cell.AutumnCanopies)
        {
            float d = focus.DistanceSquaredTo(new Vector2(crown.X, crown.Z));
            if (d >= nearest)
                continue;
            nearest = d;
            result = crown;
        }
    }
}

public sealed partial class ZomberaSceneBuilder
{
    internal bool TryNearbyAutumnCanopy(Vector2 focus, out Vector3 canopy)
    {
        canopy = default;
        return _street != null && _street.TryNearbyAutumnCanopy(focus, out canopy);
    }
}
