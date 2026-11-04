using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    /// <summary>A plain, lab-neutral description of one planned building.</summary>
    public sealed class PlanView
    {
        public string Label { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Template { get; set; }
        public int Seed { get; set; }
        public int Width { get; set; }
        public int Depth { get; set; }
        public int FloorCount { get; set; }
        public bool SkyscraperMode { get; set; }
        public bool Computed { get; set; }
        public string Error { get; set; }
        public int GroundDoorCountRequested { get; set; }
        public int PrimaryDoorSegmentIndex { get; set; } = -1;
        public List<int> GroundDoorIndices { get; } = new();
        public bool CornerStorefront { get; set; }
        public bool CornerSideIsLeft { get; set; }
        public bool IsCommercialSnap { get; set; }
        public bool RoomsRequested { get; set; }
        public bool LegacyRoomPath { get; set; }
        public int EffectiveStairCount { get; set; }
        public bool NeedsStairs { get; set; }
        public int MinExteriorDoors { get; set; } = -1;
        public int MaxExteriorDoors { get; set; } = -1;
        public List<string> AdjacencyRules { get; } = new();
        public List<LevelView> Levels { get; } = new();
        public List<StairView> Stairs { get; } = new();
        public List<(int Level, int Ix, int Iz)> SkipUpperLanding { get; } = new();
        public Dictionary<string, RoomConfigView> RoomConfigs { get; } = new(StringComparer.Ordinal);
        public List<RequiredRoomView> RequiredRooms { get; } = new();
        public List<string> LedgerNotes { get; } = new();
        public List<string> Warnings { get; } = new();
        public string RoofStyle { get; set; }

        public PlanColor RoomColor(string typeName) =>
            ModularSingleLevelHouseGeneratorTool.LabRoomColor(typeName);

        /// <summary>Stable text form of every field, used to compare runs deterministically.</summary>
        public string Signature()
        {
            var sb = new StringBuilder(4096);
            AppendHead(sb);
            AppendLists(sb);
            return sb.ToString();
        }

        private void AppendHead(StringBuilder sb)
        {
            sb.Append("label=").Append(Label).Append('\n');
            sb.Append("category=").Append(Category).Append('\n');
            sb.Append("template=").Append(Template ?? string.Empty).Append('\n');
            sb.Append("seed=").Append(Seed).Append('\n');
            sb.Append("width=").Append(Width).Append('\n');
            sb.Append("depth=").Append(Depth).Append('\n');
            sb.Append("floors=").Append(FloorCount).Append('\n');
            sb.Append("skyscraper=").Append(Bool(SkyscraperMode)).Append('\n');
            sb.Append("computed=").Append(Bool(Computed)).Append('\n');
            sb.Append("error=").Append(Error ?? string.Empty).Append('\n');
            sb.Append("groundDoorsRequested=").Append(GroundDoorCountRequested).Append('\n');
            sb.Append("primaryDoor=").Append(PrimaryDoorSegmentIndex).Append('\n');
            sb.Append("groundDoorIndices=").Append(string.Join(",", Sorted(GroundDoorIndices))).Append('\n');
            sb.Append("cornerStorefront=").Append(Bool(CornerStorefront)).Append('\n');
            sb.Append("cornerLeft=").Append(Bool(CornerSideIsLeft)).Append('\n');
            sb.Append("commercialSnap=").Append(Bool(IsCommercialSnap)).Append('\n');
            sb.Append("roomsRequested=").Append(Bool(RoomsRequested)).Append('\n');
            sb.Append("legacyRooms=").Append(Bool(LegacyRoomPath)).Append('\n');
            sb.Append("effectiveStairs=").Append(EffectiveStairCount).Append('\n');
            sb.Append("needsStairs=").Append(Bool(NeedsStairs)).Append('\n');
            sb.Append("minExteriorDoors=").Append(MinExteriorDoors).Append('\n');
            sb.Append("maxExteriorDoors=").Append(MaxExteriorDoors).Append('\n');
            sb.Append("roofStyle=").Append(RoofStyle ?? string.Empty).Append('\n');
        }

        private void AppendLists(StringBuilder sb)
        {
            foreach (var level in Levels)
                AppendLevel(sb, level);
            foreach (var stair in Stairs)
                sb.Append("stair=").Append(stair.LowerLevel).Append(',').Append(stair.Ix).Append(',')
                  .Append(stair.Iz).Append(',').Append(F(stair.RotationY)).Append('\n');
            foreach (var skip in SkipUpperLanding)
                sb.Append("skipLanding=").Append(skip.Level).Append(',').Append(skip.Ix).Append(',')
                  .Append(skip.Iz).Append('\n');
            foreach (var rule in AdjacencyRules)
                sb.Append("adjacency=").Append(rule).Append('\n');

            foreach (var key in SortedKeys())
                AppendRoomConfig(sb, key, RoomConfigs[key]);
            foreach (var required in RequiredRooms)
                sb.Append("required=").Append(required.Type).Append(',').Append(required.MinCount).Append(',')
                  .Append(required.MaxCount).Append('\n');
            foreach (var note in LedgerNotes)
                sb.Append("ledger=").Append(note).Append('\n');
            foreach (var warning in Warnings)
                sb.Append("warning=").Append(warning).Append('\n');
        }

        private static void AppendLevel(StringBuilder sb, LevelView level)
        {
            sb.Append("level=").Append(level.Level).Append(',').Append(level.Width).Append(',')
              .Append(level.Depth).Append(',').Append(F(level.OffsetX)).Append(',')
              .Append(F(level.OffsetZ)).Append(',').Append(F(level.PerimeterWallY)).Append('\n');
            AppendRoomAt(sb, level);
            foreach (var room in level.Rooms)
                sb.Append("room=").Append(room.Index).Append(',').Append(room.Name).Append(',').Append(room.Type)
                  .Append(',').Append(room.Ix0).Append(',').Append(room.Iz0).Append(',')
                  .Append(room.Ix1).Append(',').Append(room.Iz1).Append('\n');
            foreach (var wall in level.InteriorWalls)
                AppendInterior(sb, "wall", wall);
            foreach (var arch in level.Arches)
                AppendArch(sb, arch);
            foreach (var wall in level.ArchRemovedWalls)
                AppendInterior(sb, "archRemoved", wall);
            foreach (var edge in SortedEdges(level.GenArchCovered))
                sb.Append("genArchCovered=").Append(edge).Append('\n');
            foreach (var segment in level.Perimeter)
                sb.Append("perimeter=").Append(segment.SegmentIndex).Append(',').Append(F(segment.X)).Append(',')
                  .Append(F(segment.Z)).Append(',').Append(F(segment.RotY)).Append(',')
                  .Append(Bool(segment.IsDoor)).Append(',').Append(Bool(segment.IsWindow)).Append('\n');
        }

        private static void AppendRoomAt(StringBuilder sb, LevelView level)
        {
            if (level.RoomAt == null)
            {
                sb.Append("roomAt=null\n");
                return;
            }

            sb.Append("roomAt=").Append(level.RoomAt.GetLength(0)).Append('x')
              .Append(level.RoomAt.GetLength(1)).Append(':');
            for (var z = 0; z < level.RoomAt.GetLength(1); z++)
            for (var x = 0; x < level.RoomAt.GetLength(0); x++)
                sb.Append(level.RoomAt[x, z]).Append(x == level.RoomAt.GetLength(0) - 1 && z == level.RoomAt.GetLength(1) - 1 ? '\n' : ',');
        }

        private static void AppendInterior(StringBuilder sb, string tag, InteriorWallView wall)
        {
            sb.Append(tag).Append('=').Append(F(wall.X)).Append(',').Append(F(wall.Z)).Append(',')
              .Append(F(wall.RotY)).Append(',').Append(Bool(wall.AlongX)).Append(',')
              .Append(wall.RoomA).Append(',').Append(wall.RoomB).Append(',')
              .Append(wall.SegmentIndex).Append(',').Append(Bool(wall.IsDoorway)).Append(',')
              .Append(Bool(wall.GenResolved)).Append(',').Append(wall.GenAx).Append(',').Append(wall.GenAz)
              .Append(',').Append(wall.GenBx).Append(',').Append(wall.GenBz).Append('\n');
        }

        private static List<string> SortedEdges(List<(int ax, int az, int bx, int bz)> edges)
        {
            var list = new List<string>(edges.Count);
            foreach (var (ax, az, bx, bz) in edges)
                list.Add("(" + ax + "," + az + ")-(" + bx + "," + bz + ")");
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static void AppendArch(StringBuilder sb, ArchView arch)
        {
            sb.Append("arch=").Append(F(arch.X)).Append(',').Append(F(arch.Z)).Append(',')
              .Append(F(arch.RotY)).Append(',').Append(Bool(arch.AlongX)).Append(',')
              .Append(F(arch.TowardX)).Append(',').Append(F(arch.TowardZ)).Append(',')
              .Append(arch.Tiles).Append(',').Append(arch.RoomA).Append(',').Append(arch.RoomB).Append(',')
              .Append(arch.Ordinal).Append(',').Append(Bool(arch.IsRegrouped)).Append('\n');
        }

        private static void AppendRoomConfig(StringBuilder sb, string key, RoomConfigView cfg)
        {
            sb.Append("config=").Append(key).Append(',').Append(Bool(cfg.AllowOpenPlan)).Append(',')
              .Append(Bool(cfg.BlockFrontDoor)).Append(',').Append(Bool(cfg.HostsFrontDoor)).Append(',')
              .Append(cfg.MinTiles).Append(',').Append(cfg.MinTileSide).Append(',')
              .Append(cfg.MinExternalWallCells).Append(',').Append(cfg.FloorPercentageMin).Append(',')
              .Append(cfg.FloorPercentageMax).Append('\n');
        }

        private List<string> SortedKeys()
        {
            var keys = new List<string>(RoomConfigs.Keys);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        private static List<int> Sorted(List<int> values)
        {
            var copy = new List<int>(values);
            copy.Sort();
            return copy;
        }

        private static string Bool(bool value) => value ? "1" : "0";

        private static string F(float value) => value.ToString("0.0000", CultureInfo.InvariantCulture);
    }

    public sealed class LevelView
    {
        public int Level { get; set; }
        public int Width { get; set; }
        public int Depth { get; set; }
        public float OffsetX { get; set; }
        public float OffsetZ { get; set; }
        public int[,] RoomAt { get; set; }
        public List<RoomView> Rooms { get; } = new();
        public List<InteriorWallView> InteriorWalls { get; } = new();
        public List<ArchView> Arches { get; } = new();
        public List<InteriorWallView> ArchRemovedWalls { get; } = new();
        /// <summary>Edges the generator's own <c>CoveredCellEdges</c> reports for this level's arches.</summary>
        public List<(int ax, int az, int bx, int bz)> GenArchCovered { get; } = new();
        public List<PerimeterView> Perimeter { get; } = new();
        public float PerimeterWallY { get; set; }
    }

    public sealed class RoomView
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public int Ix0 { get; set; }
        public int Iz0 { get; set; }
        public int Ix1 { get; set; }
        public int Iz1 { get; set; }
    }

    public sealed class InteriorWallView
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float RotY { get; set; }
        public bool AlongX { get; set; }
        public int RoomA { get; set; }
        public int RoomB { get; set; }
        public int SegmentIndex { get; set; }
        public bool IsDoorway { get; set; }

        // The REAL generator's TryWallCellPair(width, depth, wall, out a, out b) result for this piece.
        public bool GenResolved { get; set; }
        public int GenAx { get; set; } = -1;
        public int GenAz { get; set; } = -1;
        public int GenBx { get; set; } = -1;
        public int GenBz { get; set; } = -1;
    }

    public sealed class ArchView
    {
        public float X { get; set; }
        public float Z { get; set; }
        public float RotY { get; set; }
        public bool AlongX { get; set; }
        public float TowardX { get; set; }
        public float TowardZ { get; set; }
        public int Tiles { get; set; }
        public int RoomA { get; set; }
        public int RoomB { get; set; }
        public int Ordinal { get; set; }
        public bool IsRegrouped { get; set; }
    }

    public sealed class PerimeterView
    {
        public int SegmentIndex { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float RotY { get; set; }
        public bool IsDoor { get; set; }
        public bool IsWindow { get; set; }
    }

    public sealed class StairView
    {
        public int LowerLevel { get; set; }
        public int Ix { get; set; }
        public int Iz { get; set; }
        public float RotationY { get; set; }
    }

    public sealed class RoomConfigView
    {
        public bool AllowOpenPlan { get; set; }
        public bool BlockFrontDoor { get; set; }
        public bool HostsFrontDoor { get; set; }
        public int MinTiles { get; set; }
        public int MinTileSide { get; set; }
        public int MinExternalWallCells { get; set; }
        public int FloorPercentageMin { get; set; }
        public int FloorPercentageMax { get; set; }
    }

    public sealed class RequiredRoomView
    {
        public string Type { get; set; }
        public int MinCount { get; set; }
        public int MaxCount { get; set; }
    }

    public struct PlanColor
    {
        public float R;
        public float G;
        public float B;
        public float A;

        public PlanColor(float r, float g, float b, float a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }
    }
}
