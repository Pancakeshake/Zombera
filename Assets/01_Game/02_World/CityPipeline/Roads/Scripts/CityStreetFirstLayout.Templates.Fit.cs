using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // R62 ground fit: the template's own stepped street and pad heights are anchored to the real
    // ground once, then the real grade and the cut/fill that height implies are measured. A piece on
    // its slope band moves by metres; one laid across a steeper fall line is dropped.
    public static partial class CityStreetFirstLayout
    {
        /// <summary>Mean gradient over a 180 m window: the slope band and the uphill direction.</summary>
        private static float MeasureTownSlope(Surface surface, Vector2 centre, out Vector2 uphill)
        {
            var gx = 0f;
            var gz = 0f;
            var step = Mathf.Max(4f, TownSlopeWindowMeters / 4f);
            for (var iz = -2; iz <= 2; iz++)
            for (var ix = -2; ix <= 2; ix++)
            {
                var point = centre + new Vector2(ix * step, iz * step);
                gx += (surface.HeightAt(point + Vector2.right * step) -
                       surface.HeightAt(point - Vector2.right * step)) / (2f * step);
                gz += (surface.HeightAt(point + Vector2.up * step) -
                       surface.HeightAt(point - Vector2.up * step)) / (2f * step);
            }

            gx /= 25f;
            gz /= 25f;
            var slope = Mathf.Sqrt(gx * gx + gz * gz);
            uphill = slope <= 1e-5f ? Vector2.up : new Vector2(gx, gz) / slope;
            return slope * 100f;
        }

        private static string TownBand(float slopePercent) =>
            slopePercent < 3f ? "flat" : slopePercent < 8f ? "gentle" :
            slopePercent < 15f ? "rolling" : "hillside";

        private static bool TownFootprintOk(Surface surface, Result result, TownPlacement placement,
            Rect core, List<TownPlacement> placed, out string reason)
        {
            reason = null;
            var quad = placement.Quad;
            for (var i = 0; i < 4; i++)
                if (!TownPointOk(surface, quad[i]) ||
                    !TownPointOk(surface, (quad[i] + quad[(i + 1) % 4]) * 0.5f))
                    return Fail("overlaps water", out reason);
            for (var iu = 1; iu <= 2; iu++)
            for (var iv = 1; iv <= 2; iv++)
            {
                var local = new Vector2(placement.Template.SizeX * (iu / 3f),
                    placement.Template.SizeY * (iv / 3f));
                if (!TownPointOk(surface, FramePoint(placement, local)))
                    return Fail("overlaps water", out reason);
            }

            if (!TownPointOk(surface, placement.Centre) || surface.IsNaturalWater(placement.Centre))
                return Fail("overlaps water", out reason);
            // Two town sites are at least 1140 m apart; a piece kept inside this band cannot
            // reach a neighbour's lots.
            for (var i = 0; i < 4; i++)
                if ((quad[i] - surface.Center).sqrMagnitude > TownBandMeters * TownBandMeters)
                    return Fail("leaves the settlement band", out reason);
            if (QuadTouchesRect(quad, Expanded(core, 8f)))
                return Fail("overlaps the centre", out reason);
            for (var i = 0; i < placed.Count; i++)
                if (QuadsOverlap(quad, placed[i].Quad))
                    return Fail("overlaps another piece", out reason);
            for (var i = 0; i < result.Blocks.Count; i++)
            {
                // Placed template lots belong to pieces whose quads the check above already keeps
                // apart; their AABBs touch at the shared edge and must not block a neighbour.
                if (result.Blocks[i].templateLot)
                    continue;
                if (QuadOverlapsBounds(quad, result.Blocks[i].boundsXZ, 0.05f))
                    return Fail("overlaps existing lots", out reason);
            }
            if (!FitTownAnchor(surface, placement, out reason))
                return false;
            for (var w = 0; w < placement.Template.Walls.Count; w++)
            {
                var height = RealWallHeight(surface, placement, placement.Template.Walls[w]);
                if (height > TownMaxWallMeters)
                    return Fail("wall needs " + height.ToString("0.0") + " m", out reason);
            }

            // Last, so a piece the site already refuses keeps its older drop reason.
            return surface.ClaimsClear(quad) || Fail("reaches a neighbour settlement", out reason);
        }

        /// <summary>
        ///     Anchor the template's stepped pads to the real ground, then check the street heights the
        ///     template stores against that same ground: B2's hard grade on the real surface and the
        ///     earthwork a street can carry. Pad lift/cut keep their R61 limits.
        /// </summary>
        private static bool FitTownAnchor(Surface surface, TownPlacement placement, out string reason)
        {
            reason = null;
            var lots = placement.Template.Lots;
            var offsets = new List<float>();
            var lower = float.MinValue;
            var upper = float.MaxValue;
            for (var l = 0; l < lots.Count; l++)
            {
                if (lots[l].IsOpen)
                    continue;
                var rel = lots[l].PadZ - placement.Template.MinPadZ;
                var relative = surface.HeightAt(LotCentre(placement, lots[l])) - rel;
                offsets.Add(relative);
                var high = float.MinValue;
                var low = float.MaxValue;
                for (var i = 0; i < lots[l].Polygon.Count; i++)
                {
                    var point = FramePoint(placement, lots[l].Polygon[i]);
                    high = Mathf.Max(high, surface.HeightAt(point));
                    low = Mathf.Min(low, surface.HeightAt(point));
                }

                var centre = LotCentre(placement, lots[l]);
                high = Mathf.Max(high, surface.HeightAt(centre));
                low = Mathf.Min(low, surface.HeightAt(centre));
                upper = Mathf.Min(upper, high - rel + TownPadFitMeters);
                lower = Mathf.Max(lower, low - rel - TownPadCutMeters);
            }

            if (offsets.Count == 0)
            {
                placement.PadAnchorY = surface.HeightAt(placement.Centre);
                return true;
            }

            offsets.Sort();
            var median = offsets[offsets.Count / 2];
            // The anchor must satisfy BOTH limits for every lot: at most 4 m of fill and at most
            // 20 m of cut. The R61 median anchor could sit outside that interval and drop a piece
            // whose ground was actually buildable.
            if (lower > upper)
                return Fail("pad steps need " + (lower - upper).ToString("0.0") +
                            " m more than the fill/cut limits", out reason);
            var anchor = Mathf.Clamp(median, lower, upper);
            placement.PadAnchorY = anchor;
            var lift = 0f;
            var cut = 0f;
            for (var l = 0; l < lots.Count; l++)
            {
                if (lots[l].IsOpen)
                    continue;
                var desired = anchor + (lots[l].PadZ - placement.Template.MinPadZ);
                var high = float.MinValue;
                var low = float.MaxValue;
                for (var i = 0; i < lots[l].Polygon.Count; i++)
                {
                    var point = FramePoint(placement, lots[l].Polygon[i]);
                    high = Mathf.Max(high, surface.HeightAt(point));
                    low = Mathf.Min(low, surface.HeightAt(point));
                }

                var centre = LotCentre(placement, lots[l]);
                high = Mathf.Max(high, surface.HeightAt(centre));
                low = Mathf.Min(low, surface.HeightAt(centre));
                lift = Mathf.Max(lift, desired - high);
                cut = Mathf.Max(cut, low - desired);
            }

            placement.PadError = Mathf.Max(0f, lift);
            if (lift > TownPadFitMeters)
                return Fail("pad step stands " + lift.ToString("0.0") + " m above the lot ground",
                    out reason);
            if (cut > TownPadCutMeters)
                return Fail("pad step cuts " + cut.ToString("0.0") + " m into the lot ground",
                    out reason);
            var streetError = 0f;
            var designGrade = 0f;
            var gradeAt = Vector2.zero;
            for (var s = 0; s < placement.Template.Streets.Count; s++)
            {
                var street = placement.Template.Streets[s];
                for (var i = 0; i < street.Points.Count; i++)
                {
                    var world = FramePoint(placement, street.Points[i]);
                    streetError = Mathf.Max(streetError, Mathf.Abs(surface.HeightAt(world) -
                        (anchor + street.Points[i].z - placement.Template.MinPadZ)));
                }

                // B2 applies to the street the template draws, not to the raw ground under it: the
                // road grades between the stored points, so a dip in the ground is cut and fill.
                for (var i = 1; i < street.Points.Count; i++)
                {
                    var run = Vector2.Distance(FramePoint(placement, street.Points[i - 1]),
                        FramePoint(placement, street.Points[i]));
                    if (run < 0.5f)
                        continue;
                    var grade = Mathf.Abs(street.Points[i].z - street.Points[i - 1].z) / run;
                    if (grade > designGrade)
                    {
                        designGrade = grade;
                        gradeAt = FramePoint(placement, street.Points[i]);
                    }
                }
            }

            placement.StreetError = streetError;
            if (designGrade > TownHardGrade)
                return Fail("street grade " + (designGrade * 100f).ToString("0.0") +
                            "% over B2 at " + gradeAt.x.ToString("0") + "," +
                            gradeAt.y.ToString("0"), out reason);
            if (streetError > TownStreetCutFillMeters)
                return Fail("street height differs " + streetError.ToString("0.0") +
                            " m from the template", out reason);
            return true;
        }

        private static Vector2 LotCentre(TownPlacement placement, TownTemplateLot lot)
        {
            var centre = Vector2.zero;
            for (var i = 0; i < lot.Polygon.Count; i++)
                centre += FramePoint(placement, lot.Polygon[i]);
            return centre / lot.Polygon.Count;
        }

        private static bool Fail(string why, out string reason)
        {
            reason = why;
            return false;
        }

        private static Vector2 FramePoint(TownPlacement placement, Vector3 local) =>
            FramePoint(placement, new Vector2(local.x, local.y));

        private static Vector2 FramePoint(TownPlacement placement, Vector2 local) =>
            placement.Centre + placement.AxisU * (local.x - placement.Template.SizeX * 0.5f) +
            placement.AxisV * (local.y - placement.Template.SizeY * 0.5f);

        private static float RealWallHeight(Surface surface, TownPlacement placement, TownTemplateWall wall)
        {
            var height = 0f;
            for (var i = 1; i < wall.Points.Count; i++)
            {
                var a = FramePoint(placement, wall.Points[i - 1]);
                var b = FramePoint(placement, wall.Points[i]);
                var middle = (a + b) * 0.5f;
                var normal = (b - a).normalized;
                normal = new Vector2(-normal.y, normal.x);
                height = Mathf.Max(height, Mathf.Abs(surface.HeightAt(middle + normal * 2f) -
                                                     surface.HeightAt(middle - normal * 2f)));
            }

            return height;
        }

        /// <summary>
        ///     +y points uphill; a module quarter-turn within 20 degrees wins, otherwise the real
        ///     direction is used. Returns the row axis u and the uphill axis v.
        /// </summary>
        public static void OrientTownTemplate(Vector2 uphill, Vector2 moduleU, out Vector2 axisU,
            out Vector2 axisV)
        {
            var bearing = Mathf.Atan2(uphill.y, uphill.x);
            var module = Mathf.Atan2(moduleU.y, moduleU.x);
            var best = module;
            var bestDelta = float.MaxValue;
            for (var turn = 0; turn < 4; turn++)
            {
                var candidate = module + turn * Mathf.PI * 0.5f;
                var delta = Mathf.Abs(Mathf.DeltaAngle(bearing * Mathf.Rad2Deg,
                    candidate * Mathf.Rad2Deg));
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = candidate;
                }
            }

            var angle = bestDelta <= 20f ? best : bearing;
            axisV = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            axisU = new Vector2(axisV.y, -axisV.x);
        }

        /// <summary>Worst real-ground street grade and worst pad change of a dropped candidate.</summary>
        private static void FillDropStats(Surface surface, TownDistrict district, Vector2 centre,
            TownTemplate template, TownTemplateDrop drop)
        {
            if (template == null)
                return;
            drop.RotationDegrees =
                Mathf.Atan2(district.AxisV.y, district.AxisV.x) * Mathf.Rad2Deg;
            var placement = new TownPlacement
            {
                Template = template, Centre = centre, AxisU = district.AxisU, AxisV = district.AxisV
            };
            var offsets = new List<float>();
            for (var l = 0; l < template.Lots.Count; l++)
                if (!template.Lots[l].IsOpen)
                    offsets.Add(surface.HeightAt(LotCentre(placement, template.Lots[l])) -
                                (template.Lots[l].PadZ - template.MinPadZ));
            var anchor = surface.HeightAt(centre);
            if (offsets.Count > 0)
            {
                offsets.Sort();
                anchor = offsets[offsets.Count / 2];
            }

            for (var l = 0; l < template.Lots.Count; l++)
            {
                if (template.Lots[l].IsOpen)
                    continue;
                var desired = anchor + (template.Lots[l].PadZ - template.MinPadZ);
                var change = Mathf.Abs(surface.HeightAt(LotCentre(placement, template.Lots[l])) -
                                       desired);
                if (change <= drop.WorstPadChangeMeters)
                    continue;
                drop.WorstPadChangeMeters = change;
                drop.WorstPadLot = template.Lots[l].Id;
            }

            for (var s = 0; s < template.Streets.Count; s++)
            {
                var street = template.Streets[s];
                for (var i = 1; i < street.Points.Count; i++)
                {
                    var a = FramePoint(placement, street.Points[i - 1]);
                    var b = FramePoint(placement, street.Points[i]);
                    var run = Vector2.Distance(a, b);
                    var steps = Mathf.Max(1, Mathf.CeilToInt(run / 10f));
                    var step = run / steps;
                    var previous = surface.HeightAt(a);
                    for (var k = 1; k <= steps; k++)
                    {
                        var point = Vector2.Lerp(a, b, k / (float)steps);
                        var height = surface.HeightAt(point);
                        var grade = Mathf.Abs(height - previous) / Mathf.Max(0.5f, step);
                        if (grade > drop.WorstStreetGradePercent)
                        {
                            drop.WorstStreetGradePercent = grade * 100f;
                            drop.WorstStreetAt = point;
                        }

                        previous = height;
                    }
                }
            }
        }

        private static bool QuadTouchesRect(Vector2[] quad, Rect rect)
        {
            for (var i = 0; i < 4; i++)
                if (rect.Contains(quad[i]) || rect.Contains((quad[i] + quad[(i + 1) % 4]) * 0.5f))
                    return true;
            var corners = new[]
            {
                new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax)
            };
            for (var i = 0; i < 4; i++)
                if (Inside(quad, corners[i]))
                    return true;
            return false;
        }

        private static bool QuadOverlapsBounds(Vector2[] quad, Rect rect, float margin)
        {
            var minX = quad[0].x;
            var maxX = quad[0].x;
            var minY = quad[0].y;
            var maxY = quad[0].y;
            for (var i = 1; i < 4; i++)
            {
                minX = Mathf.Min(minX, quad[i].x);
                maxX = Mathf.Max(maxX, quad[i].x);
                minY = Mathf.Min(minY, quad[i].y);
                maxY = Mathf.Max(maxY, quad[i].y);
            }

            return Mathf.Min(maxX, rect.xMax) - Mathf.Max(minX, rect.xMin) > margin &&
                   Mathf.Min(maxY, rect.yMax) - Mathf.Max(minY, rect.yMin) > margin;
        }

        private static bool Inside(Vector2[] quad, Vector2 point)
        {
            var inside = false;
            for (var i = 0; i < 4; i++)
            {
                var a = quad[i];
                var b = quad[(i + 1) % 4];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        private static bool QuadsOverlap(Vector2[] a, Vector2[] b)
        {
            for (var i = 0; i < 4; i++)
            {
                var normal = new Vector2(-(a[(i + 1) % 4].y - a[i].y), a[(i + 1) % 4].x - a[i].x);
                if (Separated(a, b, normal))
                    return false;
            }

            for (var i = 0; i < 4; i++)
            {
                var normal = new Vector2(-(b[(i + 1) % 4].y - b[i].y), b[(i + 1) % 4].x - b[i].x);
                if (Separated(a, b, normal))
                    return false;
            }

            return true;
        }

        private static bool Separated(Vector2[] a, Vector2[] b, Vector2 axis)
        {
            var minA = float.MaxValue;
            var maxA = float.MinValue;
            var minB = float.MaxValue;
            var maxB = float.MinValue;
            for (var i = 0; i < 4; i++)
            {
                var da = Vector2.Dot(a[i], axis);
                var db = Vector2.Dot(b[i], axis);
                minA = Mathf.Min(minA, da);
                maxA = Mathf.Max(maxA, da);
                minB = Mathf.Min(minB, db);
                maxB = Mathf.Max(maxB, db);
            }

            // Pieces packed edge to edge share a boundary exactly; a 5 cm tolerance keeps that
            // junction a join while a real overlap still counts.
            return maxA <= minB + 0.05f || maxB <= minA + 0.05f;
        }

        private static void AddTownWalls(Result result, Surface surface, TownPlacement placement,
            TownTemplatePlacement record)
        {
            for (var w = 0; w < placement.Template.Walls.Count; w++)
            {
                var source = placement.Template.Walls[w];
                var wall = new TownLayoutWall
                {
                    TemplateId = placement.Template.Id,
                    HeightM = Mathf.Max(source.HeightM, RealWallHeight(surface, placement, source))
                };
                for (var i = 0; i < source.Points.Count; i++)
                    wall.Points.Add(FramePoint(placement, source.Points[i]));
                result.Walls.Add(wall);
                record.LargestWallChange = Mathf.Max(record.LargestWallChange,
                    Mathf.Abs(wall.HeightM - source.HeightM));
            }
        }
    }
}
