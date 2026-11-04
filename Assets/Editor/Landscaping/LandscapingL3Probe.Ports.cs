#if UNITY_EDITOR
// LandscapingL3Probe.Ports.cs
// Recording fakes for the four ports the dig exercises, plus the one-tile surface source. They are fakes on
// purpose: material stock, noise alerts, witness reports and XP are not what this slot measures, and routing
// them into the live game would make the frame times depend on whether a zombie happened to hear the shovel.

using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private sealed class SingleTileSource : ITerrainSurfaceSource
        {
            private readonly int _tileX;
            private readonly int _tileZ;
            private readonly ITerrainTileSurface _surface;

            public SingleTileSource(int tileX, int tileZ, ITerrainTileSurface surface)
            {
                _tileX = tileX;
                _tileZ = tileZ;
                _surface = surface;
            }

            public bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface)
            {
                if (tileX == _tileX && tileZ == _tileZ)
                {
                    surface = _surface;
                    return true;
                }

                surface = null;
                return false;
            }
        }

        /// <summary>Four virtual workers, each holding a shovel (tier 1, quality 1).</summary>
        private sealed class FixedTools : IWorkerToolQuery
        {
            private static readonly ToolInfo Shovel = new ToolInfo(true, 1, false, 0, 1);

            public ToolInfo Get(long workerId) => Shovel;
        }

        private sealed class RecordingMaterial : ILandscapeMaterialPort
        {
            public int DepositedUnits;
            public int DepositCalls;
            public int DirtTakeUnits;
            public int DirtTakeCalls;

            public int Deposit(float siteX, float siteZ, MaterialKind kind, int units)
            {
                DepositCalls++;
                DepositedUnits += units;
                return units;
            }

            public bool TryTakeDirt(float siteX, float siteZ, int units)
            {
                DirtTakeCalls++;
                DirtTakeUnits += units;
                return true;
            }
        }

        private sealed class RecordingNoise : ILandscapeNoisePort
        {
            public int Pulses;

            public void Emit(float x, float y, float z, float radius, long workerId)
            {
                Pulses++;
            }
        }

        private sealed class RecordingXp : ILandscapeXpSink
        {
            public float TotalXp;
            public int Grants;

            public void Grant(long workerId, float xp)
            {
                Grants++;
                TotalXp += xp;
            }
        }
    }
}
#endif
