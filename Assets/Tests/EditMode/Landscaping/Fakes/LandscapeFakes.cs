// In-memory terrain + recording ports for the L2 handler/queue/registry tests.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping.Fakes
{
    public sealed class FakeTerrainSurface : ITerrainTileSurface
    {
        public const int Grid = LandscapeConstants.SamplesPerTile;

        public readonly float[] Heights = new float[Grid * Grid];
        public readonly int TileX;
        public readonly int TileZ;
        public int WriteCount;
        public int SyncCount;
        public int PaintCount;
        public int TreeRemovalCalls;
        public int TreesInside;
        public int TreesRemoved;
        public int SamplesWritten;
        public bool CanPaintDirt { get; set; } = true;

        public FakeTerrainSurface(int tileX, int tileZ)
        {
            TileX = tileX;
            TileZ = tileZ;
        }

        public int Resolution => Grid;

        public void Fill(float metres)
        {
            for (int i = 0; i < Heights.Length; i++)
            {
                Heights[i] = metres;
            }
        }

        public void ReadHeights(int x0, int z0, int width, int height, float[] metres)
        {
            for (int z = 0; z < height; z++)
            {
                Array.Copy(Heights, (z0 + z) * Grid + x0, metres, z * width, width);
            }
        }

        public void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres)
        {
            for (int z = 0; z < height; z++)
            {
                Array.Copy(metres, z * width, Heights, (z0 + z) * Grid + x0, width);
            }

            WriteCount++;
            SamplesWritten += width * height;
        }

        public void SyncHeightmap()
        {
            SyncCount++;
        }

        public void PaintDirt(int x0, int z0, int width, int height)
        {
            PaintCount++;
        }

        public int RemoveTreesInside(WorldRectXZ rect)
        {
            TreeRemovalCalls++;
            int removed = TreesInside;
            TreesInside = 0;
            TreesRemoved += removed;
            return removed;
        }

        public float Get(int x, int z) => Heights[z * Grid + x];
    }

    public sealed class FakeTerrainWorld : ITerrainSurfaceSource
    {
        private readonly List<FakeTerrainSurface> _surfaces = new();

        public FakeTerrainSurface Add(int tileX, int tileZ, float height)
        {
            var surface = new FakeTerrainSurface(tileX, tileZ);
            surface.Fill(height);
            _surfaces.Add(surface);
            return surface;
        }

        public FakeTerrainSurface Get(int tileX, int tileZ)
        {
            for (int i = 0; i < _surfaces.Count; i++)
            {
                if (_surfaces[i].TileX == tileX && _surfaces[i].TileZ == tileZ)
                {
                    return _surfaces[i];
                }
            }

            return null;
        }

        public bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface)
        {
            surface = Get(tileX, tileZ);
            return surface != null;
        }

        public int Count => _surfaces.Count;

        public FakeTerrainSurface this[int index] => _surfaces[index];

        public float HeightAtSample(int worldX, int worldZ)
        {
            int tileX = (int)Math.Floor(worldX / 512.0);
            int tileZ = (int)Math.Floor(worldZ / 512.0);
            int localX = worldX - tileX * 512;
            int localZ = worldZ - tileZ * 512;
            FakeTerrainSurface surface = Get(tileX, tileZ);
            return surface != null ? surface.Get(localX, localZ) : 0f;
        }

        public float CutVolume()
        {
            double cut = 0.0;
            for (int i = 0; i < _surfaces.Count; i++)
            {
                float[] heights = _surfaces[i].Heights;
                for (int s = 0; s < heights.Length; s++)
                {
                    float delta = -heights[s];
                    if (delta > 0f)
                    {
                        cut += delta;
                    }
                }
            }

            return (float)(cut * LandscapeConstants.SampleArea);
        }

        public long HeightHash()
        {
            ulong hash = 1469598103934665603UL;
            for (int i = 0; i < _surfaces.Count; i++)
            {
                float[] heights = _surfaces[i].Heights;
                for (int s = 0; s < heights.Length; s++)
                {
                    int bits = BitConverter.SingleToInt32Bits(heights[s]);
                    hash ^= (uint)bits;
                    hash *= 1099511628211UL;
                }
            }

            return (long)hash;
        }
    }

    public sealed class RecordingMaterialPort : ILandscapeMaterialPort
    {
        public int DirtStock;
        public int StoneStock;
        public int ClayStock;
        public readonly List<int> Takes = new();
        public readonly List<int> Deposits = new();
        public readonly List<int> TakeAttempts = new();

        public int Deposit(float siteX, float siteZ, MaterialKind kind, int units)
        {
            Deposits.Add(units);
            return kind switch
            {
                MaterialKind.Stone => Stock(ref StoneStock, units),
                MaterialKind.Clay => Stock(ref ClayStock, units),
                _ => Stock(ref DirtStock, units),
            };
        }

        public bool TryTakeDirt(float siteX, float siteZ, int units)
        {
            TakeAttempts.Add(units);
            if (DirtStock < units)
            {
                return false;
            }

            DirtStock -= units;
            Takes.Add(units);
            return true;
        }

        public int TotalTaken()
        {
            int total = 0;
            for (int i = 0; i < Takes.Count; i++)
            {
                total += Takes[i];
            }

            return total;
        }

        private static int Stock(ref int stock, int units)
        {
            if (stock < units)
            {
                int accepted = stock;
                stock = 0;
                return accepted;
            }

            stock -= units;
            return units;
        }
    }

    public sealed class NoiseRecord
    {
        public long WorkerId;
        public float X;
        public float Y;
        public float Z;
        public float Radius;
    }

    public sealed class RecordingNoisePort : ILandscapeNoisePort
    {
        public readonly List<NoiseRecord> Pulses = new();

        public void Emit(float x, float y, float z, float radius, long workerId)
        {
            Pulses.Add(new NoiseRecord { X = x, Y = y, Z = z, Radius = radius, WorkerId = workerId });
        }

        public int CountFor(long workerId)
        {
            int count = 0;
            for (int i = 0; i < Pulses.Count; i++)
            {
                if (Pulses[i].WorkerId == workerId)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public sealed class WitnessRecord
    {
        public long WorkerId;
        public float X;
        public float Y;
        public float Z;
        public long OwnerKey;
    }

    public sealed class RecordingWitnessPort : ILandscapeWitnessPort
    {
        public readonly List<WitnessRecord> Reports = new();

        public void ReportVandalism(long workerId, float x, float y, float z, long ownerKey)
        {
            Reports.Add(new WitnessRecord { WorkerId = workerId, X = x, Y = y, Z = z, OwnerKey = ownerKey });
        }
    }

    public sealed class FakeForeignLandQuery : IForeignLandQuery
    {
        public bool HasLot;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public long OwnerKey = 77;

        public void SetLot(float minX, float maxX, float minZ, float maxZ, long ownerKey)
        {
            HasLot = true;
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            OwnerKey = ownerKey;
        }

        public bool TryGetForeignOwner(float x, float z, out long ownerKey)
        {
            ownerKey = OwnerKey;
            return HasLot && x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }
    }

    public sealed class RecordingNavPort : INavRegionPort
    {
        public readonly List<WorldAabb> Requests = new();

        public void RequestRegionRebake(WorldAabb bounds)
        {
            Requests.Add(bounds);
        }
    }

    public sealed class XpGrant
    {
        public long WorkerId;
        public float Xp;
    }

    public sealed class RecordingXpSink : ILandscapeXpSink
    {
        public readonly List<XpGrant> Grants = new();

        public void Grant(long workerId, float xp)
        {
            Grants.Add(new XpGrant { WorkerId = workerId, Xp = xp });
        }

        public float Total()
        {
            float total = 0f;
            for (int i = 0; i < Grants.Count; i++)
            {
                total += Grants[i].Xp;
            }

            return total;
        }
    }

    public sealed class ToolWearRecord
    {
        public long WorkerId;
        public int Uses;
    }

    public sealed class FakeToolQuery : IWorkerToolQuery, IWorkerToolWear
    {
        private readonly Dictionary<long, ToolInfo> _tools = new();

        public readonly List<ToolWearRecord> Wears = new();

        public void Set(long workerId, in ToolInfo tool)
        {
            _tools[workerId] = tool;
        }

        public ToolInfo Get(long workerId)
        {
            return _tools.TryGetValue(workerId, out ToolInfo tool) ? tool : ToolInfo.Hands;
        }

        public void Wear(long workerId, int uses)
        {
            Wears.Add(new ToolWearRecord { WorkerId = workerId, Uses = uses });
        }
    }

    public sealed class FakeSkillQuery : IWorkerSkillQuery
    {
        private readonly Dictionary<long, float> _eased = new();

        public void Set(long workerId, float eased)
        {
            _eased[workerId] = eased;
        }

        public float Eased01(long workerId)
        {
            return _eased.TryGetValue(workerId, out float eased) ? eased : 0f;
        }
    }

    public sealed class FakeProtectionSource : IStructureProtectionSource
    {
        public bool IsAvailable { get; set; } = true;

        public float Blend = 1f;
        public float StampMinX = float.MinValue;
        public float StampMaxX = float.MaxValue;
        public float StampMinZ = float.MinValue;
        public float StampMaxZ = float.MaxValue;

        public void Stamp(ProtectionMask mask, HeightPatch rect)
        {
            for (int z = 0; z < rect.Height; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(rect.OriginZ + z);
                for (int x = 0; x < rect.Width; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(rect.OriginX + x);
                    if (worldX < StampMinX || worldX > StampMaxX || worldZ < StampMinZ || worldZ > StampMaxZ)
                    {
                        continue;
                    }

                    mask.SetBlend(x, z, Blend);
                }
            }
        }
    }
}
