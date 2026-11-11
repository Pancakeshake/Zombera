#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal sealed class LayoutStorefrontDoor
        {
            internal float Start;
            internal float Width;
            internal string Kind;
        }

        // The standard framed-glazing panel widths; the preferred bay picks the closest one.
        private static readonly float[] StorefrontPanelWidths = { 1f, 1.5f, 2f };

        private static void ReadStorefrontFields(
            Dictionary<string, object> map, LayoutOpening opening, string field, float grid)
        {
            CheckGrid(opening.Width, field + ".width", grid);
            if ((opening.From == "outside") == (opening.To == "outside"))
                throw new LayoutException(field, "one side must be 'outside'");
            opening.Bay = LayoutOptionalNumber(map, "bay", field);
            if (opening.Bay.HasValue && opening.Bay.Value <= 0f)
                throw new LayoutException(field + ".bay", "must be positive");

            var doors = LayoutOptionalArray(map, "doors", field);
            var previousEnd = 0f;
            for (var i = 0; i < doors.Count; i++)
            {
                var doorField = field + ".doors[" + i + "]";
                var doorMap = LayoutObject(doors[i], doorField);
                var door = new LayoutStorefrontDoor
                {
                    Start = LayoutFloat(doorMap, "start", doorField),
                    Width = LayoutFloat(doorMap, "width", doorField),
                    Kind = LayoutString(doorMap, "kind", doorField)
                };
                if (door.Kind != "door" && door.Kind != "double_door")
                    throw new LayoutException(doorField + ".kind",
                        "must be 'door' or 'double_door'");
                CheckGrid(door.Start, doorField + ".start", grid);
                CheckGrid(door.Width, doorField + ".width", grid);
                if (!IsStorefrontDoorWidth(door.Width))
                    throw new LayoutException(doorField + ".width",
                        "must be 1.0, 1.5, 2.0 or 2.5 m");
                if (door.Start < -1e-4f || door.Start + door.Width > opening.Width + 1e-4f)
                    throw new LayoutException(doorField, "is not inside the run");
                if (door.Start < previousEnd - 1e-4f)
                    throw new LayoutException(doorField, "overlaps the previous door");
                previousEnd = door.Start + door.Width;
                opening.Doors.Add(door);
            }
        }

        private static bool IsStorefrontDoorWidth(float width) =>
            Math.Abs(width - 1f) < 1e-4f || Math.Abs(width - 1.5f) < 1e-4f ||
            Math.Abs(width - 2f) < 1e-4f || Math.Abs(width - 2.5f) < 1e-4f;

        private static bool TryValidateStorefront(
            LayoutRunPlan run, LayoutOpening opening, float head, LayoutPlan layoutPlan,
            string field, out string error)
        {
            error = null;
            if (!run.Exterior)
            {
                error = field + ": storefront must be on an exterior wall";
                return false;
            }

            if (opening.Doors.Count > 0 && head <= layoutPlan.DoorHead + 0.005f)
            {
                error = field + ".head: " + head + " is not above the door head " +
                        layoutPlan.DoorHead;
                return false;
            }

            return true;
        }

        private static void AddStorefrontPieces(
            LayoutPlan plan, LayoutRunPlan run, LayoutOpeningPlan opening)
        {
            var bay = ClosestStorefrontPanel(opening.Bay ?? plan.StorefrontBay);
            var cursor = opening.Start;
            opening.Doors.Sort((a, b) => a.Start.CompareTo(b.Start));
            foreach (var door in opening.Doors)
            {
                var doorStart = opening.Start + door.Start;
                AddStorefrontGlass(plan, run, cursor, doorStart, opening.Sill, opening.Head, bay);
                AddStorefrontPiece(run, "storefront_door", doorStart, door.Width, 0f, plan.DoorHead);
                AddStorefrontPiece(run, "storefront_transom", doorStart, door.Width,
                    plan.DoorHead, opening.Head - plan.DoorHead);
                cursor = doorStart + door.Width;
            }

            AddStorefrontGlass(plan, run, cursor, opening.Start + opening.Width,
                opening.Sill, opening.Head, bay);
            var wall = run.Exterior ? "wall_ext" : "wall_int";
            AddWallGap(plan, run, opening, opening.Head, plan.StoreyHeight - opening.Head,
                wall, "above");
        }

        private static void AddStorefrontGlass(
            LayoutPlan plan, LayoutRunPlan run, float start, float end, float sill, float head,
            float bay)
        {
            var panels = StorefrontPanels(end - start, bay);
            var cursor = start;
            foreach (var width in panels)
            {
                AddStorefrontPiece(run, "storefront", cursor, width, sill, head - sill);
                if (sill >= 0.01f)
                    AddWallSpan(plan, run, cursor, width, 0f, sill,
                        run.Exterior ? "wall_ext" : "wall_int", "below");
                cursor += width;
            }
        }

        private static void AddStorefrontPiece(
            LayoutRunPlan run, string prefix, float start, float width, float bottom,
            float height)
        {
            if (height <= 0.005f)
                return;
            run.Pieces.Add(new LayoutPiecePlan
            {
                IsOpening = true,
                Prefix = prefix,
                Start = start,
                Width = width,
                Bottom = bottom,
                Height = height,
                Key = prefix + "_w" + LayoutCm(width) + "_h" + LayoutCm(height)
            });
        }

        /// <summary>
        ///     Greedy tiling with the standard width closest to the bay, then the last full panel and
        ///     the remainder are replaced by two standard widths when they have one (1.0, 1.5, 2.0).
        ///     A 0.5 m segment has no such pair and stays one 0.5 m panel.
        /// </summary>
        private static List<float> StorefrontPanels(float total, float bay)
        {
            var panels = new List<float>();
            if (total <= 0.005f)
                return panels;
            var count = (int)Math.Floor((total + 1e-4f) / bay);
            var remainder = total - count * bay;
            if (remainder < 0.005f)
            {
                for (var i = 0; i < count; i++)
                    panels.Add(bay);
                return panels;
            }

            var pairTotal = count > 0 ? bay + remainder : total;
            if (TryStorefrontPair(pairTotal, out var a, out var b))
            {
                for (var i = 0; i < count - 1; i++)
                    panels.Add(bay);
                panels.Add(a);
                if (b > 0.005f)
                    panels.Add(b);
                return panels;
            }

            // shortcut: only a 0.5 m segment reaches here, keep it unsplit until a half panel exists.
            for (var i = 0; i < count; i++)
                panels.Add(bay);
            panels.Add(remainder);
            return panels;
        }

        private static bool TryStorefrontPair(float total, out float a, out float b)
        {
            a = 0f;
            b = 0f;
            foreach (var width in StorefrontPanelWidths)
                if (Math.Abs(total - width) < 0.005f)
                {
                    a = width;
                    return true;
                }

            foreach (var width in StorefrontPanelWidths)
            {
                var other = total - width;
                if (Math.Abs(other - 1f) < 0.005f || Math.Abs(other - 1.5f) < 0.005f ||
                    Math.Abs(other - 2f) < 0.005f)
                {
                    a = width;
                    b = other;
                    return true;
                }
            }

            return false;
        }

        private static float ClosestStorefrontPanel(float bay)
        {
            var best = StorefrontPanelWidths[0];
            var delta = Math.Abs(bay - best);
            for (var i = 1; i < StorefrontPanelWidths.Length; i++)
            {
                var candidate = Math.Abs(bay - StorefrontPanelWidths[i]);
                if (candidate <= delta)
                {
                    best = StorefrontPanelWidths[i];
                    delta = candidate;
                }
            }

            return best;
        }
    }
}
#endif
