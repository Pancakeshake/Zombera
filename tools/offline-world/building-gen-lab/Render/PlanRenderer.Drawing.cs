using System;
using System.Collections.Generic;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     Painting half of <see cref="PlanRenderer" />: rooms, perimeter, interior walls, arches, stairs
    ///     and violations. Layout and the public entry point live in <c>PlanRenderer.cs</c>.
    /// </summary>
    public static partial class PlanRenderer
    {
        private static void DrawLevel(Raster raster, PlanView plan, LevelBox box, IReadOnlyList<Violation> violations)
        {
            if (PlanQuery.HasInterior(box.Level))
                DrawRooms(raster, plan, box);
            else
                DrawHatch(raster, box, HatchGrey);

            DrawPerimeter(raster, plan, box);
            DrawInteriorWalls(raster, plan, box);
            DrawArches(raster, plan, box);
            DrawStairs(raster, plan, box);
            DrawViolations(raster, box, violations);
            DrawLevelLabel(raster, box);
        }

        private static void DrawRooms(Raster raster, PlanView plan, LevelBox box)
        {
            var level = box.Level;
            for (var ix = 0; ix < level.Width; ix++)
            for (var iz = 0; iz < level.Depth; iz++)
            {
                var room = level.RoomAt[ix, iz];
                if (room < 0 || room >= level.Rooms.Count)
                    continue;
                var left = box.CellLeft(ix);
                var top = box.CellTop(iz);
                FillRect(raster, left, top, box.CellPixels, box.CellPixels, RoomFill(plan, level, room));
                for (var gx = left; gx <= left + box.CellPixels; gx += box.CellPixels)
                    Line(raster, gx, top, gx, top + box.CellPixels, Grey, 1);
                Line(raster, left, top + box.CellPixels, left + box.CellPixels, top + box.CellPixels, Grey, 1);
            }

            for (var room = 0; room < level.Rooms.Count; room++)
            {
                var owned = PlanQuery.OwnedCells(level, room);
                if (owned.Count == 0)
                    continue;
                var first = owned[0];
                BitmapFont.Draw(raster, box.CellLeft(first.ix) + 2, box.CellTop(first.iz) + 2,
                    Initials(level.Rooms[room].Type), Ink, 1);
                foreach (var (ix, iz) in owned)
                    BitmapFont.Draw(raster, box.CellLeft(ix) + 3, box.CellTop(iz) + box.CellPixels - 9,
                        room.ToString(), Ink, 1);
            }
        }

        private static Rgb RoomFill(PlanView plan, LevelView level, int room)
        {
            var color = plan.RoomColor(level.Rooms[room].Type);
            return new Rgb(Blend(color.R, color.A), Blend(color.G, color.A), Blend(color.B, color.A));
        }

        private static byte Blend(float channel, float alpha)
        {
            if (alpha < 0f) alpha = 0f;
            if (alpha > 1f) alpha = 1f;
            var value = channel * alpha + 1f * (1f - alpha);
            if (value < 0f) value = 0f;
            if (value > 1f) value = 1f;
            return (byte)Math.Round(value * 255f);
        }

        private static string Initials(string type)
        {
            if (string.IsNullOrEmpty(type))
                return "?";
            var text = string.Empty;
            foreach (var ch in type)
            {
                if (char.IsUpper(ch))
                    text += ch;
                if (text.Length == 3)
                    break;
            }

            return text.Length == 0 ? type.Substring(0, 1) : text;
        }

        private static void DrawHatch(Raster raster, LevelBox box, Rgb color)
        {
            FillRect(raster, box.Left, box.Top, box.WidthPx, box.HeightPx, new Rgb(238, 238, 238));
            for (var offset = -box.HeightPx; offset < box.WidthPx; offset += 8)
                Line(raster, box.Left + offset, box.Top, box.Left + offset + box.HeightPx,
                    box.Top + box.HeightPx, color, 1);
        }

        private static void DrawLevelLabel(Raster raster, LevelBox box)
        {
            BitmapFont.Draw(raster, box.Left + 2, box.Top + box.HeightPx - 8,
                "L" + box.Level.Level + " " + box.Level.Width + "X" + box.Level.Depth, Ink, 1);
        }

        private static void DrawPerimeter(Raster raster, PlanView plan, LevelBox box)
        {
            var level = box.Level;
            foreach (var segment in level.Perimeter)
            {
                var index = segment.SegmentIndex;
                var side = PlanGeometry.SegmentSide(index, level.Width, level.Depth);
                var localX = segment.X - level.OffsetX;
                var localZ = segment.Z - level.OffsetZ;
                var offGrid = index < 0 || index >= 2 * level.Width + 2 * level.Depth ||
                              !Inside(localX, localZ, level);
                var color = offGrid ? Magenta : Ink;
                var (x0, y0, x1, y1) = SegmentEnds(box, side, ref localX, ref localZ);
                if (segment.IsWindow && !offGrid)
                {
                    Line(raster, x0, y0, x1, y1, Blue, 4);
                    continue;
                }

                if (segment.IsDoor && !offGrid)
                {
                    DrawDoorGap(raster, x0, y0, x1, y1, side, green: true);
                    if (level.Level == 0 && index == plan.PrimaryDoorSegmentIndex)
                        BitmapFont.Draw(raster, (int)((x0 + x1) / 2f) - 2, (int)((y0 + y1) / 2f) - 3, "F", Ink, 1);
                    continue;
                }

                Line(raster, x0, y0, x1, y1, color, 3);
            }
        }

        private static (float x0, float y0, float x1, float y1) SegmentEnds(LevelBox box, PerimeterSide side,
            ref float localX, ref float localZ)
        {
            localX = Clamp(localX, -PlanGeometry.HalfCell, box.MaxLocalX);
            localZ = Clamp(localZ, -PlanGeometry.HalfCell, box.MaxLocalZ);
            var px = box.Px(localX);
            var py = box.Py(localZ);
            switch (side)
            {
                case PerimeterSide.Front:
                case PerimeterSide.Back:
                    return (px - box.CellPixels * 0.5f, py, px + box.CellPixels * 0.5f, py);
                default:
                    return (px, py - box.CellPixels * 0.5f, px, py + box.CellPixels * 0.5f);
            }
        }

        private static void DrawInteriorWalls(Raster raster, PlanView plan, LevelBox box)
        {
            var level = box.Level;
            foreach (var wall in level.InteriorWalls)
            {
                var ok = PlanGeometry.TryEdge(wall, level.Width, level.Depth, out _);
                var localX = wall.X;
                var localZ = wall.Z;
                var color = ok ? Ink : Magenta;
                float x0, y0, x1, y1;
                if (wall.AlongX)
                {
                    x0 = box.Px(Clamp(localX - PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalX));
                    x1 = box.Px(Clamp(localX + PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalX));
                    y0 = y1 = box.Py(Clamp(localZ, -PlanGeometry.HalfCell, box.MaxLocalZ));
                }
                else
                {
                    y0 = box.Py(Clamp(localZ - PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalZ));
                    y1 = box.Py(Clamp(localZ + PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalZ));
                    x0 = x1 = box.Px(Clamp(localX, -PlanGeometry.HalfCell, box.MaxLocalX));
                }

                if (wall.IsDoorway && ok)
                {
                    var side = wall.AlongX ? PerimeterSide.Front : PerimeterSide.Left;
                    DrawDoorGap(raster, x0, y0, x1, y1, side, green: true);
                    continue;
                }

                Line(raster, x0, y0, x1, y1, color, 3);
            }
        }

        private static void DrawArches(Raster raster, PlanView plan, LevelBox box)
        {
            var level = box.Level;
            foreach (var arch in level.Arches)
            {
                var ok = PlanGeometry.ArchEdges(arch).Count > 0;
                var color = ok ? Orange : Magenta;
                float x0, x1, y0, y1;
                if (arch.AlongX)
                {
                    x0 = box.Px(Clamp(arch.X - PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalX));
                    x1 = box.Px(Clamp(arch.X + arch.Tiles * PlanGeometry.CellSize - PlanGeometry.HalfCell,
                        -PlanGeometry.HalfCell, box.MaxLocalX));
                    y0 = y1 = box.Py(Clamp(arch.Z, -PlanGeometry.HalfCell, box.MaxLocalZ));
                }
                else
                {
                    y0 = box.Py(Clamp(arch.Z - PlanGeometry.HalfCell, -PlanGeometry.HalfCell, box.MaxLocalZ));
                    y1 = box.Py(Clamp(arch.Z + arch.Tiles * PlanGeometry.CellSize - PlanGeometry.HalfCell,
                        -PlanGeometry.HalfCell, box.MaxLocalZ));
                    x0 = x1 = box.Px(Clamp(arch.X, -PlanGeometry.HalfCell, box.MaxLocalX));
                }

                Dashed(raster, x0, y0, x1, y1, color);
            }
        }

        private static void DrawStairs(Raster raster, PlanView plan, LevelBox box)
        {
            foreach (var stair in plan.Stairs)
            {
                var onLower = stair.LowerLevel == box.Level.Level;
                var onUpper = stair.LowerLevel + 1 == box.Level.Level;
                if (!onLower && !onUpper)
                    continue;
                var inGrid = PlanGeometry.InGrid(stair.Ix, stair.Iz, box.Level.Width, box.Level.Depth);
                var left = box.CellLeft(stair.Ix);
                var top = box.CellTop(stair.Iz);
                if (!inGrid)
                {
                    left = box.Left;
                    top = box.Top;
                }

                FillRect(raster, left, top, box.CellPixels, box.CellPixels, new Rgb(150, 150, 158));
                for (var d = 0; d < box.CellPixels; d += 6)
                    Line(raster, left + d, top + box.CellPixels, left, top + d, new Rgb(120, 120, 128), 1);
                DrawArrow(raster, left + box.CellPixels / 2f, top + box.CellPixels / 2f, stair.RotationY,
                    box.CellPixels * 0.3f, onUpper);
            }
        }

        private static void DrawArrow(Raster raster, float cx, float cy, float rotationY, float length, bool hollow)
        {
            var (dx, dz) = PlanGeometry.Facing(rotationY);
            var endX = cx + dx * length;
            var endY = cy - dz * length;
            var sideX = -dz;
            var sideY = -dx;
            var backX = endX - dx * length * 0.5f;
            var backY = endY + dz * length * 0.5f;
            Line(raster, cx, cy, endX, endY, White, hollow ? 1 : 3);
            Line(raster, endX, endY, backX + sideX * length * 0.45f, backY + sideY * length * 0.45f, White, 2);
            Line(raster, endX, endY, backX - sideX * length * 0.45f, backY - sideY * length * 0.45f, White, 2);
        }

        private static void DrawViolations(Raster raster, LevelBox box, IReadOnlyList<Violation> violations)
        {
            foreach (var violation in violations)
            {
                // generator_* rules flag nearly every wall; their markers drown the drawing. They still
                // count in report.json and violations.txt.
                if (IsReportOnly(violation.Rule))
                    continue;
                if (violation.Level >= 0 && violation.Level != box.Level.Level)
                    continue;
                foreach (var (ix, iz) in violation.Cells)
                {
                    if (!PlanGeometry.InGrid(ix, iz, box.Level.Width, box.Level.Depth))
                        continue;
                    var cx = box.CellLeft(ix) + box.CellPixels / 2;
                    var cy = box.CellTop(iz) + box.CellPixels / 2;
                    raster.Ring(cx, cy, Math.Max(4, box.CellPixels / 3), Magenta, 2);
                }

                if (!violation.EdgeA.HasValue || !violation.EdgeB.HasValue)
                    continue;
                var a = violation.EdgeA.Value;
                var b = violation.EdgeB.Value;
                var ax = box.CellLeft(a.ix) + box.CellPixels / 2f;
                var ay = box.CellTop(a.iz) + box.CellPixels / 2f;
                var bx = box.CellLeft(b.ix) + box.CellPixels / 2f;
                var by = box.CellTop(b.iz) + box.CellPixels / 2f;
                Line(raster, ax, ay, bx, by, Red, 4);
            }
        }

        private static bool IsReportOnly(string rule) =>
            rule != null && rule.StartsWith("generator_", StringComparison.Ordinal);

        private static void DrawDoorGap(Raster raster, float x0, float y0, float x1, float y1, PerimeterSide side,
            bool green)
        {
            var horizontal = side == PerimeterSide.Front || side == PerimeterSide.Back;
            var mx = (x0 + x1) / 2f;
            var my = (y0 + y1) / 2f;
            var gap = 8f;
            if (horizontal)
            {
                Line(raster, x0, y0, mx - gap, y0, Ink, 3);
                Line(raster, mx + gap, y0, x1, y1, Ink, 3);
                if (green)
                    Line(raster, mx - gap, my, mx + gap, my, Green, 6);
            }
            else
            {
                Line(raster, x0, y0, x0, my - gap, Ink, 3);
                Line(raster, x0, my + gap, x1, y1, Ink, 3);
                if (green)
                    Line(raster, mx, my - gap, mx, my + gap, Green, 6);
            }
        }

        private static void Dashed(Raster raster, float x0, float y0, float x1, float y1, Rgb color)
        {
            var dx = x1 - x0;
            var dy = y1 - y0;
            var steps = (int)Math.Max(Math.Abs(dx), Math.Abs(dy));
            for (var i = 0; i <= steps; i++)
            {
                if (i / 5 % 2 != 0)
                    continue;
                var t = steps == 0 ? 0f : i / (float)steps;
                raster.SetPixel((int)Math.Round(x0 + dx * t), (int)Math.Round(y0 + dy * t), color);
                raster.SetPixel((int)Math.Round(x0 + dx * t) + 1, (int)Math.Round(y0 + dy * t), color);
            }
        }

        private static void Line(Raster raster, float x0, float y0, float x1, float y1, Rgb color, int thickness) =>
            raster.Line(x0, y0, x1, y1, color, thickness);

        private static void FillRect(Raster raster, int x, int y, int width, int height, Rgb color)
        {
            for (var iy = y; iy < y + height; iy++)
            for (var ix = x; ix < x + width; ix++)
                raster.SetPixel(ix, iy, color);
        }

        private static bool Inside(float localX, float localZ, LevelView level) =>
            localX >= -PlanGeometry.HalfCell - PlanGeometry.PositionTolerance &&
            localX <= level.Width * PlanGeometry.CellSize - PlanGeometry.HalfCell + PlanGeometry.PositionTolerance &&
            localZ >= -PlanGeometry.HalfCell - PlanGeometry.PositionTolerance &&
            localZ <= level.Depth * PlanGeometry.CellSize - PlanGeometry.HalfCell + PlanGeometry.PositionTolerance;

        private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
    }
}
