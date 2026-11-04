// Live protect-mask rules over recorded data, exposed as an IProtectionSource so the SAME decal geometry
// code the Unity shell runs is fed the lab's recorded streets/buildings/water. ProtectBuilder.Build is a
// thin wrapper, so the edit scenarios and the decal scenario cannot drift apart.
using System;
using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.LandscapingLab.World
{
    internal sealed class RecordedProtectionSource : IProtectionSource
    {
        public const float StreetMargin = LandscapeConstants.ProtectMarginMeters;
        public const float BuildingMargin = LandscapeConstants.ProtectMarginMeters;
        public const float WaterDepthMeters = 0.5f;

        private readonly WorldData _world;

        public RecordedProtectionSource(WorldData world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        public void Stamp(ProtectionMask mask, HeightPatch rect)
        {
            float minX = (float)(rect.OriginX * WorldData.Pitch);
            float minZ = (float)(rect.OriginZ * WorldData.Pitch);
            float maxX = minX + (rect.Width - 1) * WorldData.Pitch;
            float maxZ = minZ + (rect.Height - 1) * WorldData.Pitch;

            foreach (StreetSegment street in _world.StreetsNear(minX, minZ, maxX, maxZ, 2f))
            {
                var points = new[] { street.StartX, street.StartZ, street.EndX, street.EndZ };
                mask.StampPolyline(points, street.HalfWidth * 2f, StreetMargin);
            }

            foreach (BuildingRecord building in _world.BuildingsNear(minX, minZ, maxX, maxZ, 3f))
            {
                mask.StampPolygon(Rectangle(building.X, building.Z, building.Width, building.Height),
                                  BuildingMargin);
            }

            float water = _world.SeaLevel + WaterDepthMeters;
            for (int z = 0; z < rect.Height; z++)
            {
                for (int x = 0; x < rect.Width; x++)
                {
                    if (rect.Metres[z * rect.Width + x] < water)
                    {
                        mask.SetBlend(x, z, 1f);
                    }
                }
            }
        }

        private static float[] Rectangle(float x, float z, float width, float height)
        {
            return new[] { x, z, x + width, z, x + width, z + height, x, z + height };
        }
    }

    internal static class ProtectBuilder
    {
        public const float StreetMargin = RecordedProtectionSource.StreetMargin;
        public const float BuildingMargin = RecordedProtectionSource.BuildingMargin;
        public const float WaterDepthMeters = RecordedProtectionSource.WaterDepthMeters;

        public static ProtectionMask Build(WorldData world, HeightPatch patch)
        {
            var mask = new ProtectionMask(patch.OriginX, patch.OriginZ, patch.Width, patch.Height);
            new RecordedProtectionSource(world).Stamp(mask, patch);
            return mask;
        }

        public static int ProtectedSampleCount(ProtectionMask mask)
        {
            if (mask == null) return 0;
            int count = 0;
            for (int i = 0; i < mask.SampleCount; i++)
            {
                if (mask.GetBlend(i) >= 1f - 1e-6f) count++;
            }

            return count;
        }
    }
}
