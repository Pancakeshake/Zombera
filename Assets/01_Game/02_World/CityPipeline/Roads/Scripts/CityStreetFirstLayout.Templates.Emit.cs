using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    public static partial class CityStreetFirstLayout
    {
        private static void EmitTownPlacement(Result result, Surface surface, TownPlacement placement,
            ref int roadId, ref int blockId)
        {
            var template = placement.Template;
            var anchorY = placement.PadAnchorY;
            var record = new TownTemplatePlacement
            {
                TemplateId = template.Id, Centre = placement.Centre,
                // The gate's frame is the mirror of FramePoint: +180 and the flipped mirror flag
                // names the same placement, so the review's lot centres land on the real lots.
                RotationDegrees = Mathf.Atan2(placement.AxisV.y, placement.AxisV.x) * Mathf.Rad2Deg +
                    (placement.Mirrored ? 0f : 180f),
                Mirrored = !placement.Mirrored, DistrictId = placement.DistrictId,
                Ports = template.Ports.Count, AnchorY = anchorY,
                SeedConnectorMeters = placement.SeedConnectorMeters,
                LargestPadChange = placement.PadError, LargestStreetChange = placement.StreetError
            };
            var roadStart = result.Roads.Count;
            for (var s = 0; s < template.Streets.Count; s++)
            {
                var street = template.Streets[s];
                var points = new List<Vector2>(street.Points.Count);
                for (var i = 0; i < street.Points.Count; i++)
                    points.Add(FramePoint(placement, street.Points[i]));
                if (points.Count < 2)
                    continue;
                if (street.EdgeShared && SharedStreet(result.Roads, points))
                    continue;
                var road = new RoadPolyline
                {
                    id = roadId++, roadClass = street.Width >= 11f ? RoadClass.Arterial : RoadClass.Local,
                    widthMeters = street.Width
                };
                road.pointsXZ.AddRange(points);
                result.Roads.Add(road);
            }

            if (placement.SeedConnectorMeters > 0f)
                AddSeedConnector(result, placement, ref roadId);

            for (var p = 0; p < template.Ports.Count; p++)
            {
                var port = template.Ports[p];
                var point = FramePoint(placement, port.Point(template.SizeX, template.SizeY));
                if (PortMeets(result.Roads.GetRange(0, roadStart), point))
                {
                    record.PortsJoined++;
                    continue;
                }

                CloseTownPort(result.Roads, point, Mathf.Max(1, Mathf.RoundToInt(port.Width)));
                if (!PortEndsAt(result.Roads, point))
                    AddClosedPortStub(result, placement, port, point, ref roadId);
                record.PortsClosed++;
            }

            record.SharedEdges = placement.SharedEdges;
            for (var l = 0; l < template.Lots.Count; l++)
                if (!template.Lots[l].IsOpen)
                    result.Blocks.Add(TemplateLotBlock(template, template.Lots[l], placement, anchorY,
                        blockId++));
            record.Lots = template.Lots.Count - OpenLotCount(template);
            AddTownWalls(result, surface, placement, record);
            result.TemplatePlacements.Add(record);
        }

        private static void AddSeedConnector(Result result, TownPlacement placement, ref int roadId)
        {
            var best = float.MaxValue;
            var from = placement.Centre;
            for (var p = 0; p < placement.Template.Ports.Count; p++)
            {
                var port = placement.Template.Ports[p];
                var point = FramePoint(placement, port.Point(placement.Template.SizeX,
                    placement.Template.SizeY));
                var distance = Vector2.Distance(point, placement.SeedConnectorTo);
                if (distance < best)
                {
                    best = distance;
                    from = point;
                }
            }

            var road = new RoadPolyline
            {
                id = roadId++, roadClass = RoadClass.Local, widthMeters = 7.5f,
                isOrganicRiverBridge = placement.SeedBridge
            };
            road.pointsXZ.Add(from);
            road.pointsXZ.Add(placement.SeedConnectorTo);
            result.Roads.Add(road);
        }

        private static int OpenLotCount(TownTemplate template)
        {
            var open = 0;
            for (var i = 0; i < template.Lots.Count; i++)
                if (template.Lots[i].IsOpen)
                    open++;
            return open;
        }

        private static bool PortEndsAt(List<RoadPolyline> roads, Vector2 point)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                if (points.Count >= 2 && (Vector2.Distance(points[0], point) <= 0.5f ||
                                          Vector2.Distance(points[^1], point) <= 0.5f))
                    return true;
            }

            return false;
        }

        /// <summary>A boundary street is built once: a new edge street already on a road is skipped.</summary>
        private static bool SharedStreet(List<RoadPolyline> roads, List<Vector2> points)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var line = roads[r].pointsXZ;
                if (line.Count < 2)
                    continue;
                var on = true;
                for (var i = 0; i < points.Count && on; i++)
                {
                    var best = float.MaxValue;
                    for (var k = 1; k < line.Count; k++)
                        best = Mathf.Min(best,
                            TownTemplateValidator.DistanceToSegment(points[i], line[k - 1], line[k]));
                    on = best <= 0.6f;
                }

                if (on)
                    return true;
            }

            return false;
        }

        private static void AddClosedPortStub(Result result, TownPlacement placement, TownTemplatePort port,
            Vector2 point, ref int roadId)
        {
            var outward = placement.Outward(port);
            var stub = new RoadPolyline
            {
                id = roadId++, roadClass = RoadClass.Local,
                widthMeters = Mathf.Max(6f, port.Width), turnaroundRadiusMeters = TownBulbCloseMeters
            };
            stub.pointsXZ.Add(point);
            stub.pointsXZ.Add(point + outward * 14f);
            result.Roads.Add(stub);
        }

        private static CityNamedArea TemplateLotBlock(TownTemplate template, TownTemplateLot lot,
            TownPlacement placement, float anchorY, int id)
        {
            var world = new Vector2[lot.Polygon.Count];
            for (var i = 0; i < lot.Polygon.Count; i++)
                world[i] = FramePoint(placement, lot.Polygon[i]);
            var bounds = BoundsOf(world);
            var frontA = world[lot.FrontA];
            var frontB = world[lot.FrontB];
            var district = lot.Use switch
            {
                "shop" => CityDistrictType.Commercial,
                "park" => CityDistrictType.Park,
                _ => CityDistrictType.Residential
            };
            return new CityNamedArea
            {
                id = id, displayName = "Template", clusterName = string.Empty,
                districtType = district, boundsXZ = bounds, centerXZ = bounds.center,
                cityCenterXZ = placement.Centre, areaSquareMeters = bounds.width * bounds.height,
                outlineXZ = world, streetFirst = true, frontageOnly = true, lotScaleExplicit = true,
                OpenFrontage = new[] { frontA, frontB }, templateLot = true,
                templatePadZ = lot.PadZ, templatePadBaseY = anchorY
            };
        }

    }
}