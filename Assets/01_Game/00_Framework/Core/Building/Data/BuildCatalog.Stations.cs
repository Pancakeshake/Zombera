// PLAN §4.3 stations, storage and station-adjacent props.
using System.Collections.Generic;
using static Zombera.Building.BuildItemIds;

namespace Zombera.Building
{
    public sealed partial class BuildCatalog
    {
        private static void AddStationsAndStorage(List<BuildPieceDef> defs)
        {
            defs.Add(Def(
                "campfire", BuildCategory.Station, 1, 1,
                0.8f, 0.4f, 0.8f, SnapKind.Free15, NoSockets,
                1, 10f, StationCampfire, null, OccluderProfile.Open, 10f,
                Tier(80f, C(WoodPlank, 4), C(Log, 2))));

            defs.Add(Def(
                "fireplace", BuildCategory.Station, 1, 1,
                1.4f, 1.2f, 0.6f, SnapKind.HouseFace, NoSockets,
                1, 10f, StationCampfire, null, OccluderProfile.Open, 10f,
                Tier(80f, C(Concrete, 6))));

            defs.Add(Def(
                "workbench", BuildCategory.Station, 1, 3,
                2f, 1f, 0.8f, SnapKind.Free15, NoSockets,
                1, 15f, StationWorkbench, null, new OccluderProfile(0.3f, 0.3f, false), 40f,
                Tier(160f, C(WoodPlank, 6), C(Nails, 8)),
                Tier(350f, C(WoodPlank, 6), C(Nails, 8)),
                Tier(540f, C(WoodPlank, 6), C(Nails, 8))));

            defs.Add(Def(
                "forge", BuildCategory.Station, 1, 3,
                2f, 1.2f, 1.2f, SnapKind.Free15, NoSockets,
                1, 15f, StationForge, null, new OccluderProfile(0.5f, 0.4f, false), 90f,
                Tier(240f, C(Brick, 8), C(ScrapMetal, 6), C(Nails, 4)),
                Tier(530f, C(Brick, 8), C(ScrapMetal, 6), C(Nails, 4)),
                Tier(820f, C(Brick, 8), C(ScrapMetal, 6), C(Nails, 4))));

            defs.Add(Def(
                "sewing_table", BuildCategory.Station, 1, 2,
                1.6f, 1f, 0.8f, SnapKind.Free15, NoSockets,
                1, 10f, StationSewingTable, null, new OccluderProfile(0.3f, 0.3f, false), 60f,
                Tier(120f, C(WoodPlank, 6), C(Nails, 4), C(Rope, 2)),
                Tier(260f, C(WoodPlank, 6), C(Nails, 4), C(Rope, 2))));

            defs.Add(Def(
                "chem_bench", BuildCategory.Station, 1, 2,
                2f, 1f, 0.8f, SnapKind.Free15, NoSockets,
                1, 10f, StationChemBench, null, new OccluderProfile(0.3f, 0.3f, false), 90f,
                Tier(140f, C(WoodPlank, 6), C(Glass, 4), C(Nails, 2)),
                Tier(300f, C(WoodPlank, 6), C(Glass, 4), C(Nails, 2))));

            defs.Add(Def(
                "sawhorse", BuildCategory.Station, 1, 2,
                1.6f, 1f, 0.6f, SnapKind.Free15, NoSockets,
                1, 10f, StationSawhorse, null, new OccluderProfile(0.2f, 0.2f, false), 20f,
                Tier(100f, C(WoodPlank, 4), C(Nails, 4)),
                Tier(220f, C(WoodPlank, 4), C(Nails, 4))));

            defs.Add(Def(
                "ammo_press", BuildCategory.Station, 1, 2,
                1.6f, 1.4f, 1f, SnapKind.Free15, NoSockets,
                1, 15f, StationAmmoPress, null, new OccluderProfile(0.4f, 0.4f, false), 120f,
                Tier(180f, C(ScrapMetal, 8), C(SheetMetal, 4), C(Nails, 4)),
                Tier(390f, C(ScrapMetal, 8), C(SheetMetal, 4), C(Nails, 4))));

            defs.Add(Def(
                "cooking_stove", BuildCategory.Station, 1, 2,
                1.2f, 1f, 0.8f, SnapKind.Free15, NoSockets,
                1, 10f, StationCookingStove, null, new OccluderProfile(0.4f, 0.4f, false), 50f,
                Tier(120f, C(ScrapMetal, 6), C(Brick, 4)),
                Tier(260f, C(ScrapMetal, 6), C(Brick, 4))));

            defs.Add(Def(
                "storage_crate", BuildCategory.Storage, 1, 3,
                1f, 1f, 1f, SnapKind.Free15, NoSockets,
                1, 10f, null, ContainerCrateSmall, new OccluderProfile(0.4f, 0.4f, false), 20f,
                Tier(100f, C(WoodPlank, 6), C(Nails, 6)),
                Tier(220f, C(WoodPlank, 6), C(Nails, 6)),
                Tier(340f, C(WoodPlank, 6), C(Nails, 6))));

            defs.Add(Def(
                "storage_shelf", BuildCategory.Storage, 1, 2,
                2f, 1.8f, 0.6f, SnapKind.Free15, NoSockets,
                1, 10f, null, ContainerShelfWide, new OccluderProfile(0.4f, 0.4f, false), 30f,
                Tier(120f, C(WoodPlank, 8), C(Nails, 6)),
                Tier(260f, C(WoodPlank, 8), C(Nails, 6))));

            defs.Add(Def(
                "locker", BuildCategory.Storage, 2, 3,
                0.8f, 1.9f, 0.6f, SnapKind.Free15, NoSockets,
                1, 10f, null, ContainerLockerTall, new OccluderProfile(0.4f, 0.4f, false), 45f,
                Tier(160f, C(ScrapMetal, 4), C(SheetMetal, 4), C(Nails, 4)),
                Tier(350f, C(ScrapMetal, 4), C(SheetMetal, 4), C(Nails, 4))));

            defs.Add(Def(
                "stash", BuildCategory.Storage, 1, 1,
                1f, 0.3f, 1f, SnapKind.Free15, NoSockets,
                1, 10f, null, ContainerStashHidden, OccluderProfile.Open, 15f,
                Tier(60f, C(WoodPlank, 4), C(Rope, 2))));
        }
    }
}
