using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    // Reclaims buildability only where the pad stage has flattened dry terrain.
    public sealed partial class ApplyCityPadsStage
    {
        private static void PatchBuildabilityUnderPads(
            BiomeField biomes,
            LandformField landforms,
            HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads)
        {
            if (biomes == null || landforms == null || pads == null || pads.Count == 0)
                return;
            if (biomes.Width != landforms.Width || biomes.Height != landforms.Height)
                return;

            for (var p = 0; p < pads.Count; p++)
            {
                if (pads[p] == null || pads[p].PartialGrading)
                    continue;
                PatchSinglePadBuildability(biomes, landforms, hydrology, pads[p]);
            }
        }

        private static void PatchSinglePadBuildability(
            BiomeField biomes,
            LandformField landforms,
            HydrologyPlan hydrology,
            CityFlattenPad pad)
        {
            if (!TryResolvePadCellRange(landforms, pad.PlateauBoundsXZ, out var x0, out var x1, out var z0, out var z1))
                return;

            var plateau = pad.PlateauBoundsXZ;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    if (!IsCellInsidePlateau(landforms, plateau, x, z))
                        continue;
                    if (IsHydrologyBlocked(hydrology, x, z))
                        continue;

                    var i = landforms.Index(x, z);
                    biomes.NoBuild[i] = false;
                    biomes.Buildability[i] = Mathf.Max(
                        biomes.Buildability[i],
                        CityPadReclaimPolicy.ReclaimedBuildabilityFloor);
                }
            }
        }

        private static bool TryResolvePadCellRange(
            LandformField landforms,
            Rect plateau,
            out int x0,
            out int x1,
            out int z0,
            out int z1)
        {
            x0 = Mathf.Max(0, Mathf.FloorToInt((plateau.xMin - landforms.OriginXZ.x) / landforms.CellSize));
            x1 = Mathf.Min(landforms.Width - 1, Mathf.CeilToInt((plateau.xMax - landforms.OriginXZ.x) / landforms.CellSize));
            z0 = Mathf.Max(0, Mathf.FloorToInt((plateau.yMin - landforms.OriginXZ.y) / landforms.CellSize));
            z1 = Mathf.Min(landforms.Height - 1, Mathf.CeilToInt((plateau.yMax - landforms.OriginXZ.y) / landforms.CellSize));
            return x0 <= x1 && z0 <= z1;
        }

        private static bool IsCellInsidePlateau(LandformField landforms, Rect plateau, int x, int z)
        {
            var center = landforms.CellCenterXZ(x, z);
            return center.x >= plateau.xMin && center.x <= plateau.xMax &&
                   center.y >= plateau.yMin && center.y <= plateau.yMax;
        }

        private static bool IsHydrologyBlocked(HydrologyPlan hydrology, int x, int z)
        {
            if (hydrology == null || x >= hydrology.Width || z >= hydrology.Height)
                return false;
            return hydrology.WaterClass[hydrology.Index(x, z)] != WorldWaterClass.None;
        }

    }
}
