using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // R143: a town built from kit pieces reaches its far bank the same way the grid does. A piece
    // starts on the far bank only when a legal bridge joins one of its ports to a street node on the
    // near bank; without one the far bank stays open ground. The bridge is the same river-span test.
    public static partial class CityStreetFirstLayout
    {
        /// <summary>
        ///     Pack a piece beyond the river from the town centre. The candidate must be on the far
        ///     bank and its connector must be a legal bridge, so no detached river island is seeded.
        /// </summary>
        private static void AddRiverBankSeeds(Result result, Surface surface,
            IReadOnlyList<TownTemplate> templates, TownDistrict district, Rect core, Vector2 center,
            List<TownPlacement> placed, ref int roadId, ref int blockId)
        {
            var seeded = 0;
            for (var c = 0; c < district.Cells.Count && placed.Count < TownMaxPieces && seeded < 3; c++)
            {
                var cell = district.Cells[c];
                if (InPlacedFootprint(placed, cell.Centre) ||
                    !CrossesRiver(surface, center, cell.Centre))
                    continue;
                var options = TownPickOrder(templates, TownBand(cell.Slope), cell.Slope, center,
                    district.Id, placed);
                var seed = TryPackTownPiece(surface, result, district, cell.Centre, cell.Slope,
                    options, core, placed, true, out _, out _, true);
                if (seed == null)
                    continue;
                EmitTownPlacement(result, surface, seed, ref roadId, ref blockId);
                placed.Add(seed);
                district.Pieces++;
                seeded++;
                GrowFromTownSeed(result, surface, templates, district, core, center, placed, seed,
                    ref roadId, ref blockId);
            }
        }

        private static void GrowFromTownSeed(Result result, Surface surface,
            IReadOnlyList<TownTemplate> templates, TownDistrict district, Rect core, Vector2 center,
            List<TownPlacement> placed, TownPlacement seed, ref int roadId, ref int blockId)
        {
            var frontier = new List<TownPlacement> { seed };
            while (placed.Count < TownMaxPieces && frontier.Count > 0)
            {
                var from = frontier[0];
                frontier.RemoveAt(0);
                for (var edge = 0; edge < 4 && placed.Count < TownMaxPieces; edge++)
                {
                    var alongU = edge < 2;
                    var axis = alongU ? district.AxisU : district.AxisV;
                    var template = BestTownNeighbour(surface, templates, result, district, from,
                        edge % 2 == 0 ? axis : -axis, alongU, core, center, placed, out _, out _);
                    if (template == null)
                        continue;
                    EmitTownPlacement(result, surface, template, ref roadId, ref blockId);
                    placed.Add(template);
                    frontier.Add(template);
                    district.Pieces++;
                }
            }
        }

        /// <summary>
        ///     The nearest street node reachable without crossing water, or across a single legal
        ///     river run. A connector that would stand on water is refused here, before it is built.
        /// </summary>
        private static bool TownConnector(Surface surface, List<RoadPolyline> roads,
            TownPlacement placement, out Vector2 target, out bool bridge)
        {
            target = placement.Centre;
            bridge = false;
            var best = float.MaxValue;
            var found = false;
            for (var p = 0; p < placement.Template.Ports.Count; p++)
            {
                var port = placement.Template.Ports[p];
                var from = FramePoint(placement, port.Point(placement.Template.SizeX,
                    placement.Template.SizeY));
                for (var r = 0; r < roads.Count; r++)
                {
                    var points = roads[r].pointsXZ;
                    for (var i = 0; i < points.Count; i++)
                    {
                        var distance = Vector2.Distance(from, points[i]);
                        if (distance >= best || distance > TownSeedConnectorMeters)
                            continue;
                        var wet = WetRun(surface, from, points[i], out _, out _, out _, out _,
                            out _);
                        if (wet && !LegalBridge(surface, from, points[i]))
                            continue;
                        best = distance;
                        target = points[i];
                        bridge = wet;
                        found = true;
                    }
                }
            }

            return found;
        }
    }
}
