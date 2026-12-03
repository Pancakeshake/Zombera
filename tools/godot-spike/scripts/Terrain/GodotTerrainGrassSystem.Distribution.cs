// Populates both terrain rings from stable cells, choosing one renderer per eligible tuft.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private readonly record struct GrassRing(Vector2 Center, float MinSquared, float MaxSquared, float Step, bool Hero);

        private int PopulateRing(MultiMesh mm, Vector2 center, float minR, float maxR, float step, int cap, bool isHero)
        {
            if (isHero)
            {
                _heroSamplePts.Clear();
                BeginWaysideBatches();
            }
            if (mm == null || _scene?.Terrain == null) return 0;
            var ring = new GrassRing(center, minR * minR, maxR * maxR, step, isHero);
            var minX = Mathf.FloorToInt((center.X - maxR) / step);
            var maxX = Mathf.CeilToInt((center.X + maxR) / step);
            var minZ = Mathf.FloorToInt((center.Y - maxR) / step);
            var maxZ = Mathf.CeilToInt((center.Y + maxR) / step);
            var count = 0;
            for (var z = minZ; z <= maxZ && count < cap; z++)
            {
                for (var x = minX; x <= maxX && count < cap; x++)
                    PlaceRingCell(in ring, x, z, ref count);
            }
            var buffer = isHero ? _heroBuffer : _meadowBuffer;
            RenderingServer.MultimeshSetBuffer(mm.GetRid(), buffer);
            mm.VisibleInstanceCount = count;
            return count;
        }

        private void PlaceRingCell(in GrassRing ring, int cx, int cz, ref int count)
        {
            var sample = RingRoot(cx, cz, ring.Step, ring.Hero);
            var distanceSquared = sample.DistanceSquaredTo(ring.Center);
            if (distanceSquared < ring.MinSquared || distanceSquared > ring.MaxSquared) return;
            if (!ring.Hero && _cutMeadowCells.Contains(PackCell(cx, cz))) return;
            ref var cell = ref CachedPlacement(cx, cz, sample, ring.Hero);
            if (!cell.Eligible || IsInAuthoredPatch(sample.X, sample.Y)) return;
            if (ring.Hero)
            {
                bool cut = _cutCells.Contains(cell.Key);
                PlaceWaysideCell(cell.Key, distanceSquared, cell.Transform, cell.Species, cut);
                // Keep both meshes available across the fade, including the distance the focus
                // can move between rebuilds. A cut cell never grows a procedural replacement.
                if (cut || distanceSquared < UnderstoryCullRadius * UnderstoryCullRadius) return;
            }

            var buffer = ring.Hero ? _heroBuffer : _meadowBuffer;
            WriteRingInstance(buffer, count++, in cell);
            if (ring.Hero && _heroSamplePts.Count < 250) _heroSamplePts.Add(cell.Transform.Origin);
        }

        private static Vector2 RingRoot(int x, int z, float step, bool hero)
        {
            var offsetX = HashCell(x, z, hero ? 17u : 53u);
            var offsetZ = HashCell(x, z, hero ? 89u : 131u);
            return new Vector2((x + 0.12f + offsetX * 0.76f) * step, (z + 0.12f + offsetZ * 0.76f) * step);
        }

        private static Transform3D BuildTuftTransform(Vector3 pos, Vector3 up, bool yard, float slope, float density, float scale)
        {
            var height = (yard ? 0.58f + density * 0.28f : 0.88f + density * 0.48f) * (1f - slope * 0.42f);
            var width = yard ? 0.86f + scale * 0.26f : 0.98f + scale * 0.36f;
            var basis = RootBasis(up, new Vector3(MathF.Sin(scale * Mathf.Tau), 0f, MathF.Cos(scale * Mathf.Tau))) *
                Basis.FromScale(new Vector3(width, height, width));
            return new Transform3D(basis, pos);
        }

        private static Basis RootBasis(Vector3 up, Vector3 heading)
        {
            // Keep the planted yaw when the same tuft is grounded again on an edited slope.
            var z = new Vector3(heading.X, -(heading.X * up.X + heading.Z * up.Z) / up.Y, heading.Z).Normalized();
            return new Basis(up.Cross(z), up, z);
        }
    }
}
