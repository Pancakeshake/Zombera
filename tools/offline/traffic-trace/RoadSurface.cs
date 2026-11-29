using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UnityEngine;

internal sealed class RoadSurface
{
    private const float CellSize = 20f;
    private readonly Dictionary<(int, int), List<Triangle>> _cells = new();

    public RoadSurface(JsonElement meshes, bool upwardFacesOnly = false)
    {
        foreach (var mesh in meshes.EnumerateArray())
        {
            var vertices = mesh.GetProperty("vertices").EnumerateArray().Select(value => value.GetSingle()).ToArray();
            var indices = mesh.GetProperty("triangles").EnumerateArray().Select(value => value.GetInt32()).ToArray();
            for (var i = 0; i < indices.Length; i += 3)
            {
                var triangle = new Triangle(ReadVertex(vertices, indices[i]), ReadVertex(vertices, indices[i + 1]),
                    ReadVertex(vertices, indices[i + 2]));
                if (!upwardFacesOnly || triangle.IsUpwardFacing()) Add(triangle);
            }
        }
    }

    public bool TryGetHeight(float x, float z, out float y)
    {
        y = float.NegativeInfinity;
        if (!_cells.TryGetValue((Cell(x), Cell(z)), out var triangles)) return false;
        foreach (var triangle in triangles)
        {
            if (triangle.TryGetHeight(x, z, out var height))
                y = MathF.Max(y, height);
        }
        return float.IsFinite(y);
    }

    private void Add(Triangle triangle)
    {
        var minX = Cell(MathF.Min(triangle.A.x, MathF.Min(triangle.B.x, triangle.C.x)));
        var maxX = Cell(MathF.Max(triangle.A.x, MathF.Max(triangle.B.x, triangle.C.x)));
        var minZ = Cell(MathF.Min(triangle.A.z, MathF.Min(triangle.B.z, triangle.C.z)));
        var maxZ = Cell(MathF.Max(triangle.A.z, MathF.Max(triangle.B.z, triangle.C.z)));
        for (var x = minX; x <= maxX; x++)
        for (var z = minZ; z <= maxZ; z++)
            AddToCell((x, z), triangle);
    }

    private void AddToCell((int, int) key, Triangle triangle)
    {
        if (!_cells.TryGetValue(key, out var triangles))
        {
            triangles = new List<Triangle>();
            _cells.Add(key, triangles);
        }
        triangles.Add(triangle);
    }

    private static int Cell(float value) => (int)MathF.Floor(value / CellSize);

    private static Vector3 ReadVertex(float[] data, int index)
    {
        var offset = index * 3;
        return new Vector3(data[offset], data[offset + 1], data[offset + 2]);
    }

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C)
    {
        public bool IsUpwardFacing()
        {
            var normal = Vector3.Cross(B - A, C - A);
            return normal.y > 0.35f * normal.magnitude;
        }

        public bool TryGetHeight(float x, float z, out float y)
        {
            y = 0f;
            var b = B - A;
            var c = C - A;
            var determinant = b.x * c.z - b.z * c.x;
            if (MathF.Abs(determinant) < 1e-6f) return false;

            var localX = x - A.x;
            var localZ = z - A.z;
            var u = (localX * c.z - localZ * c.x) / determinant;
            var v = (b.x * localZ - b.z * localX) / determinant;
            if (u < -1e-4f || v < -1e-4f || u + v > 1.0001f) return false;
            y = A.y + u * b.y + v * c.y;
            return true;
        }
    }
}
