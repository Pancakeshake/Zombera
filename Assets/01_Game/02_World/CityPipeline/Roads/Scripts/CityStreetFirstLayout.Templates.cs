using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // R62: a town's suburbs are packed from the tested lot-layout pieces, one shared orientation per
    // slope district. Pieces sit edge to edge on the 60 m module; a piece that cannot join the
    // fabric or hold the real ground is dropped, never left as an island on a long connector.
    public static partial class CityStreetFirstLayout
    {
        private const float TownModuleMeters = 60f;
        private const float TownSuburbNearMeters = 90f;
        private const float TownSuburbFarMeters = 540f;
        // Two town sites are at least 1140 m apart, so a piece kept within half that from its
        // own centre cannot reach a neighbour's lots.
        private const float TownBandMeters = 700f;
        private const float TownPortJoinMeters = 20f;
        private const float TownSeedConnectorMeters = 200f;
        private const float TownStreetCutFillMeters = 16f;
        private const float TownMaxWallMeters = 4f;
        // Every fitted lot pad must sit this close to the template's stepped pad.
        private const float TownPadFitMeters = 4f;
        private const float TownPadCutMeters = 20f;
        private const float TownSlopeWindowMeters = 180f;
        private const float TownBulbCloseMeters = 8f;
        private const float TownHardGrade = 0.15f;
        // R61 gave a town ten pieces; a packed district replaces the old stems, so it may need more.
        private const int TownMaxPieces = 30;

        private static void AddTownTemplates(Result result, Surface surface, Vector2 center, Vector2 u,
            Vector2 v, ref int roadId, ref int blockId)
        {
            var templates = CityTownTemplateLibrary.Load();
            if (templates.Count == 0)
                return;
            var core = CoreBounds(result.Blocks, center);
            var districts = BuildTownDistricts(surface, center, u, v, core, out var cells);
            foreach (var cell in cells.Values)
                result.CandidateBands[BandIndex(TownBand(cell.Slope))]++;
            result.TownDistricts.Clear();
            for (var d = 0; d < districts.Count; d++)
                result.TownDistricts.Add(new TownTemplateDistrict
                {
                    Id = districts[d].Id, RotationQuarter = districts[d].Rotation,
                    SlopePercent = districts[d].Slope, Band = districts[d].Band,
                    SpreadDegrees = districts[d].Spread, Cells = districts[d].Cells.Count
                });
            var placed = new List<TownPlacement>();
            for (var d = 0; d < districts.Count && placed.Count < TownMaxPieces; d++)
            {
                var district = districts[d];
                TownPlacement seed = null;
                for (var c = 0; c < district.Cells.Count && seed == null; c++)
                {
                    var cell = district.Cells[c];
                    if (InPlacedFootprint(placed, cell.Centre))
                        continue;
                    var options = TownPickOrder(templates, TownBand(cell.Slope), cell.Slope, center,
                        district.Id, placed);
                    seed = TryPackTownPiece(surface, result, district, cell.Centre, cell.Slope,
                        options, core, placed, true, out var reason, out var tried);
                    // A large gentle piece beside the centre is not a bad fit: slide it outward
                    // until its footprint clears the core, then fit the same ground again.
                    if (seed == null && reason != null && reason.Contains("centre"))
                    {
                        var outward = cell.Centre - center;
                        if (outward.sqrMagnitude > 1f)
                        {
                            outward.Normalize();
                            for (var shift = 1; shift <= 6 && seed == null; shift++)
                            {
                                var moved = cell.Centre + outward * (shift * 30f);
                                seed = TryPackTownPiece(surface, result, district, moved, cell.Slope,
                                    options, core, placed, true, out var movedReason, out tried);
                                if (seed == null && movedReason != null)
                                    reason = movedReason;
                            }
                        }
                    }

                    if (seed == null)
                    {
                        var drop = Drop(tried == null ? null : tried.Id, cell.Centre, reason);
                        FillDropStats(surface, district, cell.Centre, tried, drop);
                        result.TemplateDrops.Add(drop);
                    }
                }

                if (seed == null)
                    continue;
                EmitTownPlacement(result, surface, seed, ref roadId, ref blockId);
                placed.Add(seed);
                district.Pieces++;
                var frontier = new List<TownPlacement> { seed };
                while (placed.Count < TownMaxPieces && frontier.Count > 0)
                {
                    var from = frontier[0];
                    frontier.RemoveAt(0);
                    for (var edge = 0; edge < 4 && placed.Count < TownMaxPieces; edge++)
                    {
                        var alongU = edge < 2;
                        var axis = alongU ? district.AxisU : district.AxisV;
                        var normal = edge % 2 == 0 ? axis : -axis;
                        var template = BestTownNeighbour(surface, templates, result, district, from,
                            normal, alongU, core, center, placed, out var reason, out var tried);
                        if (template == null)
                        {
                            var at = from.Centre + normal * (from.Template.SizeX + 180f) * 0.5f;
                            var drop = Drop(tried == null ? null : tried.Id, at, reason);
                            result.TemplateDrops.Add(drop);
                            continue;
                        }

                        EmitTownPlacement(result, surface, template, ref roadId, ref blockId);
                        placed.Add(template);
                        frontier.Add(template);
                        district.Pieces++;
                    }
                }

                AddRiverBankSeeds(result, surface, templates, district, core, center, placed,
                    ref roadId, ref blockId);
                result.TownDistricts[district.Id].Pieces = district.Pieces;
            }

            for (var i = 0; i < placed.Count; i++)
            {
                placed[i].SharedEdges = 0;
                for (var j = 0; j < placed.Count; j++)
                    if (i != j && SharesEdge(placed[i].Quad, placed[j].Quad, placed[i].AxisU,
                            placed[i].AxisV))
                        placed[i].SharedEdges++;
                result.TemplatePlacements[i].SharedEdges = placed[i].SharedEdges;
            }

            AddTownGapLots(result, surface, placed, ref blockId);
        }


        private static int BandIndex(string band) => band switch
        {
            "flat" => 0, "gentle" => 1, "rolling" => 2, _ => 3
        };

        private static TownTemplateDrop Drop(string id, Vector2 centre, string reason) => new()
        {
            TemplateId = id, Centre = centre, Reason = reason
        };

        private static Rect CoreBounds(List<CityNamedArea> blocks, Vector2 center)
        {
            if (blocks.Count == 0)
                return Rect.MinMaxRect(center.x - 90f, center.y - 70f, center.x + 90f, center.y + 70f);
            var bounds = blocks[0].boundsXZ;
            for (var i = 1; i < blocks.Count; i++)
                bounds = Rect.MinMaxRect(Mathf.Min(bounds.xMin, blocks[i].boundsXZ.xMin),
                    Mathf.Min(bounds.yMin, blocks[i].boundsXZ.yMin),
                    Mathf.Max(bounds.xMax, blocks[i].boundsXZ.xMax),
                    Mathf.Max(bounds.yMax, blocks[i].boundsXZ.yMax));
            return bounds;
        }

        private static Rect Expanded(Rect rect, float by) =>
            Rect.MinMaxRect(rect.xMin - by, rect.yMin - by, rect.xMax + by, rect.yMax + by);

        private static bool TownPointOk(Surface surface, Vector2 point) =>
            !surface.IsWetAt(point) && !surface.IsCarvedWet(point);

        private static bool TownStreetPointOk(Surface surface, Vector2 point) =>
            !surface.IsWetAt(point) && !surface.IsCarvedWet(point) &&
            !surface.NearOceanOrLake(point, 10f);

        /// <summary>
        ///     Try a template at one free module corner. The footprint must cover only this district's
        ///     free cells; then the real ground, water, existing lots and ports decide.
        /// </summary>
        private static TownPlacement TryPackTownPiece(Surface surface, Result result,
            TownDistrict district, Vector2 centre, float slope, List<TownTemplate> options, Rect core,
            List<TownPlacement> placed, bool seed, out string reason, out TownTemplate tried,
            bool requireBridge = false)
        {
            reason = null;
            tried = options.Count > 0 ? options[0] : null;
            for (var o = 0; o < options.Count; o++)
            {
                var template = options[o];
                tried = template;
                if (slope < template.GradeMin - 1f || slope > template.GradeMax + 1f)
                {
                    if (reason == null)
                        reason = "slope " + slope.ToString("0.0") + "% outside " + template.Id;
                    continue;
                }

                for (var mirror = 0; mirror < 2; mirror++)
                {
                    var placement = BuildPlacement(centre, district, template, mirror);
                    if (!TownFootprintOk(surface, result, placement, core, placed, out var why))
                    {
                        if (reason == null)
                            reason = why;
                        continue;
                    }
                    CountTownPorts(result, placement);
                    CountSharedEdges(placement, placed);
                    if (placement.PortsJoined == 0 && placement.SharedEdges == 0)
                    {
                        if (!seed)
                        {
                            if (reason == null)
                                reason = "not joined to the fabric";
                            continue;
                        }

                        var reach = NearestRoadDistance(result.Roads, placement, out var target);
                        if (reach > TownSeedConnectorMeters)
                        {
                            if (reason == null)
                                reason = "no street to join";
                            continue;
                        }

                        if (!TownConnector(surface, result.Roads, placement, out target, out var bridge) ||
                            (requireBridge && !bridge))
                        {
                            if (reason == null)
                                reason = "no legal bridge to the town";
                            continue;
                        }

                        placement.SeedConnectorMeters = reach;
                        placement.SeedConnectorTo = target;
                        placement.SeedBridge = bridge;
                    }

                    return placement;
                }
            }

            return null;
        }

        /// <summary>
        ///     Packs the next piece against one edge of a placed piece, sliding it along that edge
        ///     until one of its ports meets a port of that piece: the two streets are one road.
        /// </summary>
        private static TownPlacement BestTownNeighbour(Surface surface, IReadOnlyList<TownTemplate> templates,
            Result result, TownDistrict district, TownPlacement from, Vector2 normal, bool alongU,
            Rect core, Vector2 townCentre, List<TownPlacement> placed, out string reason,
            out TownTemplate tried)
        {
            reason = null;
            tried = null;
            var at = from.Centre + normal * (alongU ? from.Template.SizeX : from.Template.SizeY) * 0.5f;
            var slope = MeasureTownSlope(surface, at, out _);
            var band = TownBand(slope);
            var options = TownPickOrder(templates, band, slope, townCentre, district.Id, placed);
            var portTried = false;
            for (var o = 0; o < options.Count; o++)
            {
                var template = options[o];
                tried = template;
                if (slope < template.GradeMin - 1f || slope > template.GradeMax + 1f)
                {
                    if (reason == null)
                        reason = "slope " + slope.ToString("0.0") + "% outside " + template.Id;
                    continue;
                }

                for (var mirror = 0; mirror < 2; mirror++)
                {
                    if (!TownPortJoin(from, district, template, mirror, normal, out var centre))
                        continue;
                    portTried = true;
                    var placement = BuildPlacement(centre, district, template, mirror);
                    if (!TownFootprintOk(surface, result, placement, core, placed, out var why))
                    {
                        if (reason == null)
                            reason = why;
                        continue;
                    }
                    CountTownPorts(result, placement);
                    CountSharedEdges(placement, placed);
                    if (placement.SharedEdges == 0)
                    {
                        if (reason == null)
                            reason = "does not share the edge";
                        continue;
                    }

                    return placement;
                }
            }

            // A neighbour whose ports do not meet still packs flush: the old edge-to-edge rule is
            // the fallback, so a district is not cut to one piece where no port pair exists.
            var flush = TryFlushNeighbour(surface, result, district, from, normal, alongU, core,
                placed, options, out tried);
            if (flush != null)
                return flush;
            if (!portTried && reason == null)
                reason = "no port meets";
            return null;
        }

        /// <summary>R98 fallback: a piece flush against the edge, sharing it, with no port pair.</summary>
        private static TownPlacement TryFlushNeighbour(Surface surface, Result result,
            TownDistrict district, TownPlacement from, Vector2 normal, bool alongU, Rect core,
            List<TownPlacement> placed, List<TownTemplate> options, out TownTemplate tried)
        {
            tried = options.Count > 0 ? options[0] : null;
            for (var o = 0; o < options.Count; o++)
            {
                var template = options[o];
                tried = template;
                var slope = MeasureTownSlope(surface, from.Centre + normal *
                    (alongU ? (from.Template.SizeX + template.SizeX) * 0.5f
                        : (from.Template.SizeY + template.SizeY) * 0.5f), out _);
                if (slope < template.GradeMin - 1f || slope > template.GradeMax + 1f)
                    continue;
                for (var mirror = 0; mirror < 2; mirror++)
                {
                    var centre = from.Centre + normal * (alongU
                        ? (from.Template.SizeX + template.SizeX) * 0.5f
                        : (from.Template.SizeY + template.SizeY) * 0.5f);
                    var placement = BuildPlacement(centre, district, template, mirror);
                    if (!TownFootprintOk(surface, result, placement, core, placed, out _))
                        continue;
                    CountTownPorts(result, placement);
                    CountSharedEdges(placement, placed);
                    if (placement.SharedEdges > 0)
                        return placement;
                }
            }

            return null;
        }

        /// <summary>
        ///     The candidate centre that puts one of its ports exactly on a port of the placed
        ///     piece facing the same edge. Widths must be one class and the two faces opposite.
        /// </summary>
        private static bool TownPortJoin(TownPlacement from, TownDistrict district,
            TownTemplate template, int mirror, Vector2 normal, out Vector2 centre)
        {
            centre = from.Centre;
            var axisU = mirror == 0 ? district.AxisU : -district.AxisU;
            var axisV = district.AxisV;
            for (var f = 0; f < from.Template.Ports.Count; f++)
            {
                var fromPort = from.Template.Ports[f];
                if (Vector2.Dot(PortOutward(from.AxisU, from.AxisV, fromPort), normal) < 0.999f)
                    continue;
                var fromPoint = FramePoint(from, fromPort.Point(from.Template.SizeX,
                    from.Template.SizeY));
                for (var c = 0; c < template.Ports.Count; c++)
                {
                    var port = template.Ports[c];
                    if (Vector2.Dot(PortOutward(axisU, axisV, port), normal) > -0.999f ||
                        TownPortClass(fromPort.Width) != TownPortClass(port.Width))
                        continue;
                    var local = port.Point(template.SizeX, template.SizeY);
                    centre = fromPoint - axisU * (local.x - template.SizeX * 0.5f) -
                             axisV * (local.y - template.SizeY * 0.5f);
                    return true;
                }
            }

            return false;
        }

        private static Vector2 PortOutward(Vector2 axisU, Vector2 axisV, TownTemplatePort port) =>
            (axisU * port.Outward.x + axisV * port.Outward.y).normalized;

        /// <summary>Test entry: the centre a candidate takes when its port joins one on the edge.</summary>
        public static bool TownPortJoinForTest(TownTemplate from, Vector2 fromCentre, Vector2 fromAxisU,
            Vector2 fromAxisV, TownTemplate candidate, int mirror, Vector2 normal, out Vector2 centre)
        {
            var district = new TownDistrict { AxisU = fromAxisU, AxisV = fromAxisV };
            var placement = new TownPlacement
            {
                Template = from, Centre = fromCentre, AxisU = fromAxisU, AxisV = fromAxisV
            };
            return TownPortJoin(placement, district, candidate, mirror, normal, out centre);
        }

        /// <summary>The road class the street builder already uses: a 7.5 m and 10 m street are both local.</summary>
        private static int TownPortClass(float width) => width >= 11f ? 1 : 0;

        /// <summary>World centres of a template's lots for a placed piece, as the layout gate measures them.</summary>
        public static List<Vector2> TownLotCentres(TownTemplate template, Vector2 centre,
            float rotationDegrees, bool mirrored)
        {
            var angle = rotationDegrees * Mathf.Deg2Rad;
            var axisV = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var axisU = new Vector2(-axisV.y, axisV.x);
            // The layout gate mirrors the rotation axis, not the cross axis: match its measure so
            // a piece the review cannot place is dropped here, not reported as empty.
            if (mirrored)
                axisV = -axisV;
            var centres = new List<Vector2>(template.Lots.Count);
            for (var l = 0; l < template.Lots.Count; l++)
            {
                var polygon = template.Lots[l].Polygon;
                if (polygon.Count == 0)
                    continue;
                var sum = Vector2.zero;
                for (var p = 0; p < polygon.Count; p++)
                    sum += centre + axisU * (polygon[p].x - template.SizeX * 0.5f) +
                           axisV * (polygon[p].y - template.SizeY * 0.5f);
                centres.Add(sum / polygon.Count);
            }

            return centres;
        }

        /// <summary>World points of a placed piece's ports, for the per-seed usage table.</summary>
        public static List<(Vector2 Point, float Width)> TownPortPoints(TownTemplate template,
            Vector2 centre, float rotationDegrees, bool mirrored)
        {
            var angle = rotationDegrees * Mathf.Deg2Rad;
            var axisV = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var axisU = new Vector2(-axisV.y, axisV.x);
            if (mirrored)
                axisV = -axisV;
            var points = new List<(Vector2, float)>(template.Ports.Count);
            for (var p = 0; p < template.Ports.Count; p++)
            {
                var local = template.Ports[p].Point(template.SizeX, template.SizeY);
                points.Add((centre + axisU * (local.x - template.SizeX * 0.5f) +
                            axisV * (local.y - template.SizeY * 0.5f), template.Ports[p].Width));
            }

            return points;
        }

        private static TownPlacement BuildPlacement(Vector2 centre, TownDistrict district,
            TownTemplate template, int mirror)
        {
            var axisU = mirror == 0 ? district.AxisU : -district.AxisU;
            return new TownPlacement
            {
                Template = template, DistrictId = district.Id, Centre = centre,
                AxisU = axisU, AxisV = district.AxisV, Mirrored = mirror == 1
            };
        }

        private static bool InPlacedFootprint(List<TownPlacement> placed, Vector2 point)
        {
            for (var i = 0; i < placed.Count; i++)
                if (Inside(placed[i].Quad, point))
                    return true;
            return false;
        }

        private static void CountSharedEdges(TownPlacement placement, List<TownPlacement> placed)
        {
            placement.SharedEdges = 0;
            for (var i = 0; i < placed.Count; i++)
                if (SharesEdge(placement.Quad, placed[i].Quad, placement.AxisU, placement.AxisV))
                    placement.SharedEdges++;
        }

        private static bool SharesEdge(Vector2[] a, Vector2[] b, Vector2 axisU, Vector2 axisV)
        {
            TownBounds(a, axisU, axisV, out var aminU, out var amaxU, out var aminV, out var amaxV);
            TownBounds(b, axisU, axisV, out var bminU, out var bmaxU, out var bminV, out var bmaxV);
            var overlapU = Mathf.Min(amaxU, bmaxU) - Mathf.Max(aminU, bminU);
            var overlapV = Mathf.Min(amaxV, bmaxV) - Mathf.Max(aminV, bminV);
            return (Mathf.Abs(overlapU) <= 2f && overlapV > 10f) ||
                   (Mathf.Abs(overlapV) <= 2f && overlapU > 10f);
        }

        private static void TownBounds(Vector2[] quad, Vector2 axisU, Vector2 axisV, out float minU,
            out float maxU, out float minV, out float maxV)
        {
            minU = maxU = Vector2.Dot(quad[0], axisU);
            minV = maxV = Vector2.Dot(quad[0], axisV);
            for (var i = 1; i < 4; i++)
            {
                var u = Vector2.Dot(quad[i], axisU);
                var v = Vector2.Dot(quad[i], axisV);
                minU = Mathf.Min(minU, u);
                maxU = Mathf.Max(maxU, u);
                minV = Mathf.Min(minV, v);
                maxV = Mathf.Max(maxV, v);
            }
        }

        private static float NearestRoadDistance(List<RoadPolyline> roads, TownPlacement placement,
            out Vector2 target)
        {
            target = placement.Centre;
            var best = float.MaxValue;
            for (var p = 0; p < placement.Template.Ports.Count; p++)
            {
                var port = placement.Template.Ports[p];
                var point = FramePoint(placement, port.Point(placement.Template.SizeX,
                    placement.Template.SizeY));
                for (var r = 0; r < roads.Count; r++)
                {
                    var line = roads[r].pointsXZ;
                    for (var i = 1; i < line.Count; i++)
                    {
                        var closest = ClosestTownRoadPoint(point, line[i - 1], line[i]);
                        var distance = Vector2.Distance(point, closest);
                        if (distance >= best)
                            continue;
                        best = distance;
                        target = closest;
                    }
                }
            }

            return best;
        }

        private static Vector2 ClosestTownRoadPoint(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }

        private static void CountTownPorts(Result result, TownPlacement placement)
        {
            placement.PortsJoined = 0;
            for (var p = 0; p < placement.Template.Ports.Count; p++)
            {
                var port = placement.Template.Ports[p];
                var point = FramePoint(placement, port.Point(placement.Template.SizeX,
                    placement.Template.SizeY));
                if (PortMeets(result.Roads, point))
                    placement.PortsJoined++;
            }
        }

        /// <summary>A port meets a street when the street runs within the join reach of the port.</summary>
        public static bool PortMeets(IReadOnlyList<RoadPolyline> roads, Vector2 point)
        {
            if (roads == null)
                return false;
            for (var r = 0; r < roads.Count; r++)
            {
                var line = roads[r].pointsXZ;
                for (var i = 1; i < line.Count; i++)
                    if (TownTemplateValidator.DistanceToSegment(point, line[i - 1], line[i]) <=
                        TownPortJoinMeters)
                        return true;
            }

            return false;
        }

        /// <summary>Close an unmatched port: the street ends in a turning circle at the port.</summary>
        public static void CloseTownPort(List<RoadPolyline> roads, Vector2 port, int width)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                if (points.Count < 2)
                    continue;
                if (Vector2.Distance(points[0], port) <= 0.5f ||
                    Vector2.Distance(points[^1], port) <= 0.5f)
                {
                    roads[r].turnaroundRadiusMeters = TownBulbCloseMeters;
                    return;
                }
            }
        }

        private sealed class TownPlacement
        {
            public TownTemplate Template;
            public int DistrictId;
            public Vector2 Centre;
            public Vector2 AxisU;
            public Vector2 AxisV;
            public bool Mirrored;
            public bool SeedBridge;
            public int PortsJoined;
            public int SharedEdges;
            public float PadAnchorY;
            public float PadError;
            public float StreetError;
            public float SeedConnectorMeters;
            public Vector2 SeedConnectorTo;

            public Vector2 Outward(TownTemplatePort port) =>
                (AxisU * port.Outward.x + AxisV * port.Outward.y).normalized;

            public Vector2[] Quad
            {
                get
                {
                    var hx = Template.SizeX * 0.5f;
                    var hy = Template.SizeY * 0.5f;
                    return new[]
                    {
                        Centre - AxisU * hx - AxisV * hy, Centre + AxisU * hx - AxisV * hy,
                        Centre + AxisU * hx + AxisV * hy, Centre - AxisU * hx + AxisV * hy
                    };
                }
            }
        }
    }
}