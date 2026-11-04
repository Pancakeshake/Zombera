// World-space rectangles and axis-aligned boxes used by the landscaping ports.
// System-only: no Unity types, so the whole edit/rebake path is testable offline.
using System;

namespace Zombera.Landscaping
{
    /// <summary>A world-space XZ rectangle in metres.</summary>
    public readonly struct WorldRectXZ
    {
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;

        public WorldRectXZ(float minX, float minZ, float maxX, float maxZ)
        {
            MinX = minX < maxX ? minX : maxX;
            MinZ = minZ < maxZ ? minZ : maxZ;
            MaxX = maxX > minX ? maxX : minX;
            MaxZ = maxZ > minZ ? maxZ : minZ;
        }

        public float Width => MaxX - MinX;

        public float Height => MaxZ - MinZ;

        public float CentreX => (MinX + MaxX) * 0.5f;

        public float CentreZ => (MinZ + MaxZ) * 0.5f;

        public static WorldRectXZ FromBrush(BrushShape brush)
        {
            if (brush == null)
            {
                throw new ArgumentNullException(nameof(brush));
            }

            return new WorldRectXZ(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ);
        }

        public WorldRectXZ Expanded(float metres)
        {
            float pad = metres < 0f ? 0f : metres;
            return new WorldRectXZ(MinX - pad, MinZ - pad, MaxX + pad, MaxZ + pad);
        }

        public bool Overlaps(WorldRectXZ other)
        {
            return MinX <= other.MaxX && MaxX >= other.MinX &&
                   MinZ <= other.MaxZ && MaxZ >= other.MinZ;
        }

        public WorldRectXZ Intersect(WorldRectXZ other)
        {
            float minX = Math.Max(MinX, other.MinX);
            float minZ = Math.Max(MinZ, other.MinZ);
            float maxX = Math.Min(MaxX, other.MaxX);
            float maxZ = Math.Min(MaxZ, other.MaxZ);
            return new WorldRectXZ(minX, minZ, maxX, maxZ);
        }

        public bool Contains(float x, float z)
        {
            return x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }
    }

    /// <summary>Axis-aligned world box; Y is world metres (not normalised height).</summary>
    public readonly struct WorldAabb
    {
        public readonly float MinX;
        public readonly float MinY;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxY;
        public readonly float MaxZ;

        public WorldAabb(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            MinX = minX < maxX ? minX : maxX;
            MinY = minY < maxY ? minY : maxY;
            MinZ = minZ < maxZ ? minZ : maxZ;
            MaxX = maxX > minX ? maxX : minX;
            MaxY = maxY > minY ? maxY : minY;
            MaxZ = maxZ > minZ ? maxZ : minZ;
        }

        public float Width => MaxX - MinX;

        public float Height => MaxY - MinY;

        public float Depth => MaxZ - MinZ;

        public static WorldAabb FromRect(WorldRectXZ rect, float minY, float maxY)
        {
            return new WorldAabb(rect.MinX, minY, rect.MinZ, rect.MaxX, maxY, rect.MaxZ);
        }

        public bool Contains(float x, float y, float z)
        {
            return x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
        }
    }
}
