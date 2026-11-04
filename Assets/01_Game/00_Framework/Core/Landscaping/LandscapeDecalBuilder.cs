// Shared world-space decal geometry (PLAN §8.7): circle or rotated rect, falloff band, outline, protected
// tint and the job-pip anchor. Unity-free, so the Unity shell and the offline lab build the SAME geometry;
// the shell turns these buffers into one reused Mesh, the lab rasterises them to PNGs.
using System;

namespace Zombera.Landscaping
{
    public static class LandscapeDecalBuilder
    {
        public const int CircleSegments = 48;
        public const int CircleRings = 8;
        public const float RectStepMeters = 2f;
        public const int MaxRectDivisions = 32;
        public const float DecalLiftMeters = 0.06f;
        private const int SampleMargin = 1;

        /// <summary>
        ///     Rebuilds <paramref name="buffers" /> in place. Allocates nothing after the first call (the
        ///     protection mask and every array are reused); returns false when the brush or terrain is unusable.
        /// </summary>
        public static bool BuildInto(BrushShape brush, LandscapeOp op, ITerrainSurfaceSource surfaces,
                                     IProtectionSource[] protection, LandscapeDecalBuffers buffers)
        {
            if (brush == null || surfaces == null || buffers == null)
            {
                return false;
            }

            Clear(buffers, brush, op);
            LandscapeSampling.GetSampleRect(brush, out int x0, out int z0, out int width, out int height);
            x0 -= SampleMargin;
            z0 -= SampleMargin;
            width += SampleMargin * 2;
            height += SampleMargin * 2;
            if (width * height > LandscapeDecalBuffers.MaxSamples)
            {
                return false;
            }

            if (!ReadRect(surfaces, x0, z0, width, height, buffers.Heights, buffers.TileScratch))
            {
                return false;
            }

            buffers.Mask.Reset(x0, z0, width, height);
            if (buffers.Patch == null)
            {
                buffers.Patch = new HeightPatch(x0, z0, width, height);
            }
            else
            {
                buffers.Patch.Reset(x0, z0, width, height);
            }

            Array.Copy(buffers.Heights, buffers.Patch.Metres, width * height);
            if (protection != null)
            {
                for (int i = 0; i < protection.Length; i++)
                {
                    protection[i]?.Stamp(buffers.Mask, buffers.Patch);
                }
            }

            bool built = brush.Kind == BrushKind.Circle
                ? BuildCircle(brush, x0, z0, width, height, buffers)
                : BuildRect(brush, x0, z0, width, height, buffers);
            if (!built)
            {
                return false;
            }

            BuildOutline(brush, buffers);
            buffers.PipX = brush.CentreX;
            buffers.PipZ = brush.CentreZ;
            buffers.PipY = SampleHeight(brush.CentreX, brush.CentreZ, x0, z0, width, height,
                                        buffers.Heights);
            return true;
        }

        private static void Clear(LandscapeDecalBuffers buffers, BrushShape brush, LandscapeOp op)
        {
            buffers.VertexCount = 0;
            buffers.TriangleIndexCount = 0;
            buffers.OutlinePointCount = 0;
            buffers.FalloffRingPointCount = 0;
            buffers.Brush = brush;
            buffers.Op = op;
            buffers.MinX = brush.MinX;
            buffers.MinZ = brush.MinZ;
            buffers.MaxX = brush.MaxX;
            buffers.MaxZ = brush.MaxZ;
        }

        private static bool BuildCircle(BrushShape brush, int mx0, int mz0, int mw, int mh,
                                        LandscapeDecalBuffers buffers)
        {
            int needed = 1 + CircleRings * CircleSegments;
            if (needed > LandscapeDecalBuffers.MaxVertices)
            {
                return false;
            }

            var centre = new VertexWriter(buffers, brush, mx0, mz0, mw, mh);
            centre.Add(brush.CentreX, brush.CentreZ);
            for (int ring = 1; ring <= CircleRings; ring++)
            {
                float radius = brush.Radius * ring / CircleRings;
                for (int segment = 0; segment < CircleSegments; segment++)
                {
                    double angle = 2.0 * Math.PI * segment / CircleSegments;
                    centre.Add(brush.CentreX + (float)Math.Cos(angle) * radius,
                               brush.CentreZ + (float)Math.Sin(angle) * radius);
                }
            }

            for (int segment = 0; segment < CircleSegments; segment++)
            {
                AddTriangle(buffers, 0, 1 + segment, 1 + (segment + 1) % CircleSegments);
            }

            for (int ring = 1; ring < CircleRings; ring++)
            {
                int inner = 1 + (ring - 1) * CircleSegments;
                int outer = 1 + ring * CircleSegments;
                for (int segment = 0; segment < CircleSegments; segment++)
                {
                    int next = (segment + 1) % CircleSegments;
                    AddTriangle(buffers, inner + segment, outer + segment, outer + next);
                    AddTriangle(buffers, inner + segment, outer + next, inner + next);
                }
            }

            return true;
        }

        private static bool BuildRect(BrushShape brush, int mx0, int mz0, int mw, int mh,
                                      LandscapeDecalBuffers buffers)
        {
            int columns = Divisions(brush.Width);
            int rows = Divisions(brush.Height);
            if (columns * rows > LandscapeDecalBuffers.MaxVertices)
            {
                return false;
            }

            double yaw = brush.YawDegrees * Math.PI / 180.0;
            float cos = (float)Math.Cos(yaw);
            float sin = (float)Math.Sin(yaw);
            var writer = new VertexWriter(buffers, brush, mx0, mz0, mw, mh);
            for (int row = 0; row < rows; row++)
            {
                float localZ = -brush.Height * 0.5f + brush.Height * row / (rows - 1);
                for (int column = 0; column < columns; column++)
                {
                    float localX = -brush.Width * 0.5f + brush.Width * column / (columns - 1);
                    writer.Add(brush.CentreX + localX * cos - localZ * sin,
                               brush.CentreZ + localX * sin + localZ * cos);
                }
            }

            for (int row = 0; row < rows - 1; row++)
            {
                for (int column = 0; column < columns - 1; column++)
                {
                    int a = row * columns + column;
                    int b = a + 1;
                    int c = a + columns;
                    int d = c + 1;
                    AddTriangle(buffers, a, c, b);
                    AddTriangle(buffers, b, c, d);
                }
            }

            return true;
        }

        private static void BuildOutline(BrushShape brush, LandscapeDecalBuffers buffers)
        {
            if (brush.Kind == BrushKind.Circle)
            {
                float core = brush.Radius - brush.FalloffMeters;
                if (core < 0.001f)
                {
                    core = 0.001f;
                }

                for (int segment = 0; segment < CircleSegments; segment++)
                {
                    double angle = 2.0 * Math.PI * segment / CircleSegments;
                    float cos = (float)Math.Cos(angle);
                    float sin = (float)Math.Sin(angle);
                    WritePoint(buffers.OutlineXZ, buffers.OutlinePointCount++, brush.CentreX + cos * brush.Radius,
                               brush.CentreZ + sin * brush.Radius);
                    WritePoint(buffers.FalloffRingXZ, buffers.FalloffRingPointCount++,
                               brush.CentreX + cos * core, brush.CentreZ + sin * core);
                }

                return;
            }

            float halfWidth = brush.Width * 0.5f;
            float halfHeight = brush.Height * 0.5f;
            float ringWidth = Math.Max(0.001f, halfWidth - brush.FalloffMeters);
            float ringHeight = Math.Max(0.001f, halfHeight - brush.FalloffMeters);
            AddCorner(brush, -halfWidth, -halfHeight, buffers, buffers.OutlineXZ);
            AddCorner(brush, halfWidth, -halfHeight, buffers, buffers.OutlineXZ);
            AddCorner(brush, halfWidth, halfHeight, buffers, buffers.OutlineXZ);
            AddCorner(brush, -halfWidth, halfHeight, buffers, buffers.OutlineXZ);
            AddCorner(brush, -ringWidth, -ringHeight, buffers, buffers.FalloffRingXZ);
            AddCorner(brush, ringWidth, -ringHeight, buffers, buffers.FalloffRingXZ);
            AddCorner(brush, ringWidth, ringHeight, buffers, buffers.FalloffRingXZ);
            AddCorner(brush, -ringWidth, ringHeight, buffers, buffers.FalloffRingXZ);
        }

        private static void AddCorner(BrushShape brush, float localX, float localZ,
                                      LandscapeDecalBuffers buffers, float[] destination)
        {
            double yaw = brush.YawDegrees * Math.PI / 180.0;
            float cos = (float)Math.Cos(yaw);
            float sin = (float)Math.Sin(yaw);
            int count = ReferenceEquals(destination, buffers.OutlineXZ)
                ? buffers.OutlinePointCount
                : buffers.FalloffRingPointCount;
            WritePoint(destination, count, brush.CentreX + localX * cos - localZ * sin,
                       brush.CentreZ + localX * sin + localZ * cos);
            if (ReferenceEquals(destination, buffers.OutlineXZ))
            {
                buffers.OutlinePointCount = count + 1;
            }
            else
            {
                buffers.FalloffRingPointCount = count + 1;
            }
        }

        private static void WritePoint(float[] destination, int index, float x, float z)
        {
            if ((index + 1) * 2 > destination.Length)
            {
                return;
            }

            destination[index * 2] = x;
            destination[index * 2 + 1] = z;
        }

        private static int Divisions(float side)
        {
            int divisions = (int)Math.Ceiling(side / RectStepMeters) + 1;
            if (divisions < 2)
            {
                return 2;
            }

            return divisions > MaxRectDivisions + 1 ? MaxRectDivisions + 1 : divisions;
        }

        private static void AddTriangle(LandscapeDecalBuffers buffers, int a, int b, int c)
        {
            if (buffers.TriangleIndexCount + 3 > buffers.Triangles.Length)
            {
                return;
            }

            int at = buffers.TriangleIndexCount;
            buffers.Triangles[at] = a;
            buffers.Triangles[at + 1] = b;
            buffers.Triangles[at + 2] = c;
            buffers.TriangleIndexCount += 3;
        }

        private static bool ReadRect(ITerrainSurfaceSource source, int x0, int z0, int width, int height,
                                     float[] destination, float[] scratch)
        {
            Array.Clear(destination, 0, width * height);
            TileSpan span = WorldSampleGrid.GetTileSpan(x0, z0, width, height);
            for (int i = 0; i < span.Count; i++)
            {
                TileLocalRect rect = span[i];
                if (!source.TryGet(rect.TileX, rect.TileZ, out ITerrainTileSurface surface) || surface == null)
                {
                    return false;
                }

                int count = rect.Width * rect.Height;
                if (count > scratch.Length)
                {
                    return false;
                }

                surface.ReadHeights(rect.LocalX, rect.LocalZ, rect.Width, rect.Height, scratch);
                int destX = rect.TileX * LandscapeConstants.CellsPerTileEdge + rect.LocalX - x0;
                int destZ = rect.TileZ * LandscapeConstants.CellsPerTileEdge + rect.LocalZ - z0;
                for (int row = 0; row < rect.Height; row++)
                {
                    Array.Copy(scratch, row * rect.Width, destination, (destZ + row) * width + destX,
                               rect.Width);
                }
            }

            return true;
        }

        private static float SampleHeight(float worldX, float worldZ, int mx0, int mz0, int mw, int mh,
                                          float[] heights)
        {
            int localX = Clamp(WorldSampleGrid.NearestSampleFromMetres(worldX) - mx0, mw);
            int localZ = Clamp(WorldSampleGrid.NearestSampleFromMetres(worldZ) - mz0, mh);
            return heights[localZ * mw + localX];
        }

        private static int Clamp(int value, int size)
        {
            return value < 0 ? 0 : (value >= size ? size - 1 : value);
        }

        private readonly struct VertexWriter
        {
            private readonly LandscapeDecalBuffers _buffers;
            private readonly BrushShape _brush;
            private readonly int _mx0;
            private readonly int _mz0;
            private readonly int _mw;
            private readonly int _mh;

            public VertexWriter(LandscapeDecalBuffers buffers, BrushShape brush, int mx0, int mz0,
                                int mw, int mh)
            {
                _buffers = buffers;
                _brush = brush;
                _mx0 = mx0;
                _mz0 = mz0;
                _mw = mw;
                _mh = mh;
            }

            public void Add(float worldX, float worldZ)
            {
                if (_buffers.VertexCount >= LandscapeDecalBuffers.MaxVertices)
                {
                    return;
                }

                int vertex = _buffers.VertexCount++;
                int sampleX = WorldSampleGrid.NearestSampleFromMetres(worldX);
                int sampleZ = WorldSampleGrid.NearestSampleFromMetres(worldZ);
                _buffers.Positions[vertex * 3] = worldX;
                _buffers.Positions[vertex * 3 + 1] =
                    SampleHeight(worldX, worldZ, _mx0, _mz0, _mw, _mh, _buffers.Heights) +
                    DecalLiftMeters;
                _buffers.Positions[vertex * 3 + 2] = worldZ;
                _buffers.Weights[vertex] = _brush.Weight(worldX, worldZ);
                int localX = Clamp(sampleX - _mx0, _mw);
                int localZ = Clamp(sampleZ - _mz0, _mh);
                _buffers.Protection[vertex] = _buffers.Mask.GetBlend(localX, localZ);
            }
        }
    }
}
