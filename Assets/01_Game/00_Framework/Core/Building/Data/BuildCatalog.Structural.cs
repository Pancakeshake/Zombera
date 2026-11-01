// PLAN §4.1 structural pieces and their §4.2 per-tier costs.
using System.Collections.Generic;
using static Zombera.Building.BuildItemIds;

namespace Zombera.Building
{
    public sealed partial class BuildCatalog
    {
        private static void AddStructural(List<BuildPieceDef> defs)
        {
            defs.Add(Def(
                "claim_flag", BuildCategory.Claim, 1, 1,
                0.4f, 1.5f, 0.4f, SnapKind.Free15, NoSockets,
                1, 15f, null, null, OccluderProfile.Open, 10f,
                Tier(120f, C(Log, 2), C(Rope, 2))));

            defs.Add(Def(
                "foundation", BuildCategory.Structure, 1, 4,
                3f, 0.3f, 3f, SnapKind.Socket, BaseTopSockets,
                2, 15f, null, null, OccluderProfile.Blocking, 45f,
                Tier(400f, C(Log, 6), C(Nails, 4)),
                Tier(880f, C(ScrapMetal, 4), C(WoodPlank, 4)),
                Tier(1360f, C(SheetMetal, 4), C(Nails, 3)),
                Tier(1800f, C(Concrete, 6), C(Brick, 4))));

            defs.Add(Def(
                "floor", BuildCategory.Structure, 1, 3,
                3f, 0.15f, 3f, SnapKind.Socket, BaseTopSockets,
                2, 10f, null, null, OccluderProfile.Open, 30f,
                Tier(220f, C(WoodPlank, 6), C(Nails, 6)),
                Tier(480f, C(ScrapMetal, 3), C(Nails, 6)),
                Tier(750f, C(SheetMetal, 3), C(Nails, 4))));

            defs.Add(Def(
                "wall", BuildCategory.Structure, 1, 4,
                3f, 3f, 0.25f, SnapKind.Socket, SideSockets,
                2, 15f, null, null, OccluderProfile.Blocking, 30f,
                Tier(300f, C(Log, 4), C(WoodPlank, 6), C(Nails, 6)),
                Tier(660f, C(ScrapMetal, 4), C(WoodPlank, 4), C(Nails, 4)),
                Tier(1020f, C(SheetMetal, 5), C(Nails, 4)),
                Tier(1350f, C(Concrete, 5), C(Brick, 3))));

            defs.Add(Def(
                "half_wall", BuildCategory.Structure, 1, 3,
                3f, 1.2f, 0.25f, SnapKind.Socket, SideSockets,
                2, 15f, null, null, OccluderProfile.Blocking, 20f,
                Tier(160f, C(Log, 2), C(WoodPlank, 3), C(Nails, 3)),
                Tier(350f, C(ScrapMetal, 3), C(Nails, 2)),
                Tier(540f, C(SheetMetal, 3), C(Nails, 2))));

            defs.Add(Def(
                "doorway", BuildCategory.Structure, 1, 3,
                3f, 2.4f, 0.25f, SnapKind.Socket, SideSockets,
                2, 15f, null, null, OccluderProfile.Open, 35f,
                Tier(260f, C(Log, 3), C(WoodPlank, 4), C(Nails, 4)),
                Tier(570f, C(ScrapMetal, 3), C(Nails, 3)),
                Tier(880f, C(SheetMetal, 3), C(Nails, 3))));

            defs.Add(Def(
                "window_wall", BuildCategory.Structure, 1, 3,
                3f, 2.4f, 0.25f, SnapKind.Socket, SideSockets,
                2, 10f, null, null, new OccluderProfile(0.7f, 0.3f, false), 40f,
                Tier(240f, C(Log, 3), C(WoodPlank, 4), C(Nails, 2), C(Glass, 1)),
                Tier(530f, C(ScrapMetal, 3), C(Nails, 2), C(Glass, 1)),
                Tier(820f, C(SheetMetal, 3), C(Nails, 2), C(Glass, 1))));

            defs.Add(Def(
                "gate_small", BuildCategory.Structure, 1, 3,
                3f, 2.4f, 0.25f, SnapKind.Socket, SideSockets,
                2, 15f, null, null, OccluderProfile.Blocking, 40f,
                Tier(280f, C(Log, 4), C(WoodPlank, 3), C(Nails, 4), C(Rope, 2)),
                Tier(620f, C(ScrapMetal, 4), C(Nails, 3), C(Wire, 1)),
                Tier(950f, C(SheetMetal, 4), C(Nails, 3), C(Wire, 1))));

            defs.Add(Def(
                "gate_large", BuildCategory.Structure, 1, 3,
                3f, 3f, 0.25f, SnapKind.Grid3m, NoSockets,
                2, 15f, null, null, OccluderProfile.Blocking, 60f,
                Tier(300f, C(Log, 4), C(WoodPlank, 4), C(Nails, 6), C(Rope, 2)),
                Tier(660f, C(ScrapMetal, 6), C(Nails, 4), C(Wire, 2)),
                Tier(1020f, C(SheetMetal, 6), C(Nails, 4), C(Wire, 2))));

            defs.Add(Def(
                "stairs", BuildCategory.Structure, 1, 3,
                3f, 3f, 1.2f, SnapKind.Socket, BaseTopSockets,
                2, 15f, null, null, OccluderProfile.Open, 30f,
                Tier(200f, C(Log, 4), C(WoodPlank, 4), C(Nails, 4)),
                Tier(440f, C(ScrapMetal, 3), C(Nails, 4)),
                Tier(680f, C(SheetMetal, 3), C(Nails, 3))));

            defs.Add(Def(
                "roof_panel", BuildCategory.Structure, 1, 3,
                3f, 0.15f, 3f, SnapKind.Socket, SideSockets,
                2, 10f, null, null, OccluderProfile.Blocking, 25f,
                Tier(180f, C(WoodPlank, 4), C(Nails, 4)),
                Tier(400f, C(ScrapMetal, 3), C(Nails, 3)),
                Tier(620f, C(SheetMetal, 3), C(Nails, 2))));

            defs.Add(Def(
                "watchtower", BuildCategory.Structure, 1, 4,
                3f, 6f, 3f, SnapKind.Grid3m, NoSockets,
                4, 15f, null, null, OccluderProfile.Blocking, 240f,
                Tier(600f, C(Log, 12), C(WoodPlank, 12), C(Nails, 12), C(Rope, 4)),
                Tier(1320f, C(ScrapMetal, 10), C(WoodPlank, 8), C(Nails, 8)),
                Tier(2040f, C(SheetMetal, 10), C(Nails, 8), C(Wire, 2)),
                Tier(2700f, C(Concrete, 10), C(Brick, 8), C(Nails, 4))));

            defs.Add(Def(
                "barricade_planks", BuildCategory.Barricade, 1, 2,
                3f, 1.2f, 0.6f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, new OccluderProfile(0.5f, 0.3f, false), 15f,
                Tier(150f, C(WoodPlank, 4), C(Nails, 6)),
                Tier(330f, C(ScrapMetal, 3), C(Nails, 4))));

            defs.Add(Def(
                "barricade_sandbag", BuildCategory.Barricade, 1, 3,
                2f, 1f, 0.9f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, new OccluderProfile(0.6f, 0.4f, false), 20f,
                Tier(220f, C(Rope, 3), C(WoodPlank, 4)),
                Tier(480f, C(ScrapMetal, 4), C(Rope, 2)),
                Tier(750f, C(SheetMetal, 4), C(Rope, 2))));

            defs.Add(Def(
                "spike_trap", BuildCategory.Trap, 1, 2,
                1f, 0.3f, 1f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, OccluderProfile.Open, 10f,
                Tier(60f, C(WoodPlank, 4), C(Nails, 4)),
                Tier(130f, C(ScrapMetal, 4), C(Nails, 2))));

            defs.Add(Def(
                "barbed_wire", BuildCategory.Trap, 2, 3,
                3f, 0.6f, 0.4f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, OccluderProfile.Open, 12f,
                Tier(90f, C(ScrapMetal, 3), C(BarbedWire, 4)),
                // Wire and BarbedWire are both mat_wire, so the old 3 Wire + 4 BarbedWire row would
                // carry the same material twice; it stays one line and the same 7 units.
                Tier(200f, C(Wire, 7))));

            defs.Add(Def(
                "noise_trap", BuildCategory.Trap, 2, 2,
                0.6f, 0.2f, 0.6f, SnapKind.Free15, NoSockets,
                1, 10f, null, null, OccluderProfile.Open, 15f,
                Tier(50f, C(ScrapMetal, 3), C(Wire, 2), C(Glass, 1))));

            defs.Add(Def(
                "wall_plate", BuildCategory.Fortify, 2, 4,
                3f, 3f, 0.1f, SnapKind.HouseFace, NoSockets,
                1, 15f, null, null, OccluderProfile.Blocking, 25f,
                Tier(260f, C(ScrapMetal, 4), C(Nails, 4)),
                Tier(420f, C(SheetMetal, 6), C(Nails, 4)),
                Tier(560f, C(Concrete, 6), C(Nails, 2))));

            defs.Add(Def(
                "window_boards", BuildCategory.Fortify, 1, 2,
                1.2f, 1.2f, 0.1f, SnapKind.HouseOpening, NoSockets,
                1, 10f, null, null, OccluderProfile.BoardedWindow, 12f,
                Tier(80f, C(WoodPlank, 4), C(Nails, 6)),
                Tier(180f, C(ScrapMetal, 3), C(Nails, 4))));

            defs.Add(Def(
                "door_barricade", BuildCategory.Fortify, 1, 3,
                1f, 2.1f, 0.2f, SnapKind.HouseOpening, NoSockets,
                1, 10f, null, null, OccluderProfile.Blocking, 15f,
                Tier(140f, C(WoodPlank, 5), C(Nails, 6)),
                Tier(310f, C(ScrapMetal, 4), C(Nails, 4)),
                Tier(480f, C(SheetMetal, 4), C(Nails, 4))));
        }
    }
}
