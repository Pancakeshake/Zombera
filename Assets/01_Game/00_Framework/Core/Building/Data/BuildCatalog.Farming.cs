// B3 approved farming rows. T1 only; HP, build minutes and worker counts follow the nearest existing row
// so the catalogue stays internally consistent (no new tuning invented here).
using System.Collections.Generic;
using static Zombera.Building.BuildItemIds;

namespace Zombera.Building
{
    public sealed partial class BuildCatalog
    {
        private static void AddFarming(List<BuildPieceDef> defs)
        {
            // Walkable plot, no NavMesh carve, Open occluder. Nearest row: floor (3 x 0.15 x 3, 220 hp,
            // 30 min, 2 workers, 10 m noise).
            defs.Add(Def(
                "farm_plot", BuildCategory.Farm, 1, 1,
                3f, 0.1f, 3f, SnapKind.Free15, NoSockets,
                2, 10f, null, null, OccluderProfile.Open, 30f,
                Tier(220f, C(WoodPlank, 2))));

            // Barrel: low occluder, no container. Nearest row: storage_crate (100 hp, 20 min, 1 worker).
            defs.Add(Def(
                "rain_barrel", BuildCategory.Storage, 1, 1,
                0.8f, 1.1f, 0.8f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, new OccluderProfile(0.4f, 0.3f, false), 20f,
                Tier(100f, C(WoodPlank, 4), C(Nails, 2))));

            // Tank: medium occluder, no container. Nearest row: storage_shelf (120 hp, 30 min, 1 worker).
            defs.Add(Def(
                "rain_tank", BuildCategory.Storage, 1, 1,
                2f, 2.2f, 2f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, new OccluderProfile(0.6f, 0.5f, false), 30f,
                Tier(120f, C(SheetMetal, 8), C(Nails, 4))));

            // Generator: low occluder, deliberately no station type. Nearest row: sawhorse
            // (100 hp, 20 min, 1 worker).
            defs.Add(Def(
                "generator", BuildCategory.Station, 1, 1,
                1f, 0.9f, 0.7f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, new OccluderProfile(0.2f, 0.2f, false), 20f,
                Tier(100f, C(ScrapMetal, 10), C(SheetMetal, 4), C(Nails, 4))));
        }
    }
}
