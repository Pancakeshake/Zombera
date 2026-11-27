using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class CityStreetFirstLayout
    {
        /// <summary>
        ///     A piece edge that faces open land and already carries its tested street gets plain
        ///     frontage lots: the gap is filled by houses on the street, never another connector.
        /// </summary>
        private static void AddTownGapLots(Result result, Surface surface, List<TownPlacement> placed,
            ref int blockId)
        {
            for (var i = 0; i < placed.Count; i++)
            {
                var piece = placed[i];
                var quad = piece.Quad;
                for (var edge = 0; edge < 4; edge++)
                {
                    var a = quad[edge];
                    var b = quad[(edge + 1) % 4];
                    if (EdgeHasNeighbour(piece, placed, a, b))
                        continue;
                    var outward = (b - a).normalized;
                    outward = new Vector2(outward.y, -outward.x);
                    if (Vector2.Dot(outward, (a + b) * 0.5f - piece.Centre) < 0f)
                        outward = -outward;
                    if (!RoadOnEdge(result.Roads, a, b))
                        continue;
                    var c = b + outward * 27f;
                    var d = a + outward * 27f;
                    var bounds = BoundsOf(new[] { a, b, c, d });
                    var blocked = false;
                    for (var block = 0; block < result.Blocks.Count && !blocked; block++)
                        blocked = OverlapArea(result.Blocks[block].boundsXZ, bounds) > 1f;
                    if (blocked)
                        continue;
                    AddFrontage(result, surface, a, b, outward, 4.5f, 2f, 2f, ref blockId);
                }
            }

            AddGapFrontageAlongRoads(result, surface, ref blockId);
        }

        /// <summary>Plain lots on both sides of every town street, wherever no parcel already fronts it.</summary>
        private static void AddGapFrontageAlongRoads(Result result, Surface surface, ref int blockId)
        {
            var count = result.Roads.Count;
            for (var r = 0; r < count; r++)
            {
                var line = result.Roads[r].pointsXZ;
                for (var i = 1; i < line.Count; i++)
                {
                    var delta = line[i] - line[i - 1];
                    var run = delta.magnitude;
                    if (run < 18f)
                        continue;
                    var dir = delta / run;
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var outward = new Vector2(-dir.y, dir.x) * side;
                        // Fill the whole frontage at the lot module: five samples left most of a
                        // long connector as empty land between the centre and its pieces.
                        const float strip = 18f;
                        for (var at = strip * 0.5f; at + strip * 0.5f <= run; at += strip)
                        {
                            var mid = line[i - 1] + dir * at;
                            var from = mid - dir * 9f;
                            var to = mid + dir * 9f;
                            var quad = BoundsOf(new[]
                            {
                                from + outward * 4.5f, to + outward * 4.5f,
                                to + outward * 31.5f, from + outward * 31.5f
                            });
                            var low = float.MaxValue;
                            var high = float.MinValue;
                            for (var corner = 0; corner < 4; corner++)
                            {
                                var point = corner == 0 ? from + outward * 4.5f :
                                    corner == 1 ? to + outward * 4.5f :
                                    corner == 2 ? to + outward * 31.5f : from + outward * 31.5f;
                                var height = surface.HeightAt(point);
                                low = Mathf.Min(low, height);
                                high = Mathf.Max(high, height);
                            }

                            // A gap lot may need up to the template fill limit (4 m) of pad; deeper
                            // than that the ground is a bank, not a yard, and stays open.
                            if (high - low > 4f)
                                continue;
                            var blocked = false;
                            for (var b = 0; b < result.Blocks.Count && !blocked; b++)
                                blocked = OverlapArea(result.Blocks[b].boundsXZ, quad) > 1f;
                            if (blocked)
                                continue;
                            AddFrontage(result, surface, from, to, outward, 4.5f, 0f, 0f, ref blockId);
                        }
                    }
                }
            }
        }

        private static bool EdgeHasNeighbour(TownPlacement piece, List<TownPlacement> placed, Vector2 a,
            Vector2 b)
        {
            for (var i = 0; i < placed.Count; i++)
            {
                if (ReferenceEquals(placed[i], piece))
                    continue;
                var quad = placed[i].Quad;
                for (var edge = 0; edge < 4; edge++)
                {
                    var c = quad[edge];
                    var d = quad[(edge + 1) % 4];
                    if (Vector2.Distance(a, c) <= 2f && Vector2.Distance(b, d) <= 2f)
                        return true;
                    if (Vector2.Distance(a, d) <= 2f && Vector2.Distance(b, c) <= 2f)
                        return true;
                }
            }

            return false;
        }

        private static bool RoadOnEdge(List<RoadPolyline> roads, Vector2 a, Vector2 b)
        {
            var middle = (a + b) * 0.5f;
            for (var r = 0; r < roads.Count; r++)
            {
                var line = roads[r].pointsXZ;
                for (var i = 1; i < line.Count; i++)
                {
                    if (TownTemplateValidator.DistanceToSegment(a, line[i - 1], line[i]) > 2f ||
                        TownTemplateValidator.DistanceToSegment(b, line[i - 1], line[i]) > 2f ||
                        TownTemplateValidator.DistanceToSegment(middle, line[i - 1], line[i]) > 2f)
                        continue;
                    return true;
                }
            }

            return false;
        }
    }
}