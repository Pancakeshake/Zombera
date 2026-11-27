using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>One lot-terrain zone polygon; Kind is the kebab-case name the lot-terrain export writes.</summary>
    public readonly struct GardenZone
    {
        public readonly string Kind;
        public readonly Vector2[] Outline;

        public GardenZone(string kind, Vector2[] outline)
        {
            Kind = kind;
            Outline = outline;
        }
    }

    /// <summary>One accepted front-hedge run along the street edge; the 2 m pieces between the ends are the hedge.</summary>
    public readonly struct GardenHedgeRun
    {
        public readonly Vector2 Start;
        public readonly Vector2 End;

        public GardenHedgeRun(Vector2 start, Vector2 end)
        {
            Start = start;
            End = end;
        }
    }

    /// <summary>One plant decided by <see cref="CityLotGardenPlanner" />. Role is shrub or tree.</summary>
    public readonly struct GardenPick
    {
        public readonly string Name;
        public readonly string Role;
        public readonly float X;
        public readonly float Z;
        public readonly float YawDegrees;
        public readonly float Scale;

        public GardenPick(string name, string role, float x, float z, float yawDegrees, float scale)
        {
            Name = name;
            Role = role;
            X = x;
            Z = z;
            YawDegrees = yawDegrees;
            Scale = scale;
        }
    }

    /// <summary>
    ///     Pure per-lot garden plan: a clipped front hedge, front/side shrubs and back-yard trees.
    ///     Everything stays inside the lot rect; blocked zones, walls and the street tree verge are avoided.
    /// </summary>
    public static class CityLotGardenPlanner
    {
        private const int MaxTries = 12;
        private const float HedgeInset = 0.6f;
        private const float HedgeMinFrontage = 8f;
        private const float HedgePieceSpacing = 2f;
        private const float HedgeDrivewayGap = 1.5f;
        private const float HedgeWallClearance = 1f;
        private const float ShrubBlockedClearance = 1f;
        private const float ShrubWallClearance = 1f;
        private const float ShrubHedgeClearance = 1.5f;
        private const float ShrubPickClearance = 1.2f;
        private const float TreeBlockedClearance = 2f;
        private const float TreeEdgeClearance = 1.5f;
        private const float TreeTreeClearance = 4f;
        private const float TreeShrubClearance = 1.5f;
        private const float MinScale = 0.85f;
        private const float ScaleSpread = 0.3f;

        private static readonly string[] ShrubNames = { "SM_Shrub_Mound", "SM_Shrub_Upright", "SM_Shrub_Spiky" };

        private static readonly string[] TreeNames = { "SM_Tree_Street", "SM_Tree_Palm", "SM_Tree_Gum" };

        public static void Plan(Rect lotRect, BlockFace streetFace, IReadOnlyList<GardenZone> zones,
            IReadOnlyList<Vector2[]> walls, System.Random rng, List<GardenPick> output, List<GardenHedgeRun> hedges)
        {
            output.Clear();
            hedges.Clear();
            if (zones == null || zones.Count == 0)
                return;

            var hasHedge = FrontageLength(lotRect, streetFace) >= HedgeMinFrontage;
            if (hasHedge)
                AddHedge(lotRect, streetFace, zones, walls, hedges);
            AddShrubs(lotRect, streetFace, zones, walls, hasHedge, rng, output);
            AddTrees(lotRect, zones, walls, rng, output);
        }

        /// <summary>Half the larger horizontal size in the street-furniture kit manifest; 0 for an unknown name.</summary>
        public static float CrownRadius(string name) => name switch
        {
            "SM_Tree_Street" => 2.59f,
            "SM_Tree_Palm" => 2.87f,
            "SM_Tree_Gum" => 4.82f,
            _ => 0f
        };

        private static void AddHedge(Rect lot, BlockFace face, IReadOnlyList<GardenZone> zones,
            IReadOnlyList<Vector2[]> walls, List<GardenHedgeRun> hedges)
        {
            var length = FrontageLength(lot, face);
            var span = length - HedgeInset * 2f;
            var count = Mathf.CeilToInt(span / HedgePieceSpacing) + 1;
            var step = span / (count - 1);
            var first = -1;
            for (var i = 0; i < count; i++)
            {
                if (HedgeAllowed(EdgePoint(lot, face, HedgeInset + step * i), zones, walls))
                {
                    if (first < 0)
                        first = i;
                    continue;
                }

                EmitHedgeRun(lot, face, length, first, i - 1, step, hedges);
                first = -1;
            }
            EmitHedgeRun(lot, face, length, first, count - 1, step, hedges);
        }

        private static void EmitHedgeRun(Rect lot, BlockFace face, float length, int first, int last, float step,
            List<GardenHedgeRun> hedges)
        {
            if (first < 0 || last < first)
                return;

            var start = Mathf.Clamp(HedgeInset + step * first - 1f, HedgeInset, length - HedgeInset);
            var end = Mathf.Clamp(HedgeInset + step * last + 1f, HedgeInset, length - HedgeInset);
            var run = new GardenHedgeRun(EdgePoint(lot, face, start), EdgePoint(lot, face, end));
            if (Vector2.Distance(run.Start, run.End) >= 1f)
                hedges.Add(run);
        }

        private static void AddShrubs(Rect lot, BlockFace face, IReadOnlyList<GardenZone> zones,
            IReadOnlyList<Vector2[]> walls, bool hasHedge, System.Random rng, List<GardenPick> output)
        {
            var candidates = ZoneIndices(zones, IsShrubZone);
            if (candidates.Count == 0)
                return;

            var length = FrontageLength(lot, face);
            var hedgeStart = hasHedge ? EdgePoint(lot, face, HedgeInset) : default;
            var hedgeEnd = hasHedge ? EdgePoint(lot, face, length - HedgeInset) : default;
            var count = 3 + rng.Next(3);
            for (var n = 0; n < count; n++)
            {
                for (var t = 0; t < MaxTries; t++)
                {
                    var zone = zones[candidates[NextIndex(rng, candidates.Count)]];
                    var point = RandomInBounds(rng, zone.Outline);
                    if (!ShrubAllowed(lot, zone, point, zones, walls, hasHedge, hedgeStart, hedgeEnd, output))
                        continue;

                    output.Add(MakePick("shrub", ShrubNames, rng, point));
                    break;
                }
            }
        }

        private static void AddTrees(Rect lot, IReadOnlyList<GardenZone> zones, IReadOnlyList<Vector2[]> walls,
            System.Random rng, List<GardenPick> output)
        {
            var candidates = ZoneIndices(zones, IsBackyard);
            if (candidates.Count == 0)
                return;

            var count = 1 + rng.Next(2);
            for (var n = 0; n < count; n++)
            {
                for (var t = 0; t < MaxTries; t++)
                {
                    var zone = zones[candidates[NextIndex(rng, candidates.Count)]];
                    var point = RandomInBounds(rng, zone.Outline);
                    var nameIndex = NextIndex(rng, TreeNames.Length);
                    var yaw = (float)(rng.NextDouble() * 360d);
                    var scale = MinScale + (float)rng.NextDouble() * ScaleSpread;
                    var name = PickTreeName(point, zones, nameIndex, scale);
                    if (name == null || !TreeAllowed(lot, zone, point, zones, walls, output))
                        continue;

                    output.Add(new GardenPick(name, "tree", point.x, point.y, yaw, scale));
                    break;
                }
            }
        }

        // The building footprint wins; a lot with no building zone falls back to the pad under it.
        private static string PickTreeName(Vector2 point, IReadOnlyList<GardenZone> zones, int index, float scale)
        {
            var distance = MinDistanceToKind(point, zones, "building");
            if (distance >= float.MaxValue)
                distance = MinDistanceToKind(point, zones, "building-pad");
            var name = TreeNames[index];
            if (distance >= CrownRadius(name) * scale + 1f)
                return name;
            return distance >= CrownRadius(TreeNames[0]) * scale + 1f ? TreeNames[0] : null;
        }

        private static bool HedgeAllowed(Vector2 point, IReadOnlyList<GardenZone> zones,
            IReadOnlyList<Vector2[]> walls)
        {
            if (InsideBlocked(point, zones))
                return false;
            if (MinDistanceToKind(point, zones, "driveway") < HedgeDrivewayGap)
                return false;
            if (MinDistanceToKind(point, zones, "footpath") < HedgeDrivewayGap)
                return false;
            return MinWallDistance(point, walls) >= HedgeWallClearance;
        }

        private static bool ShrubAllowed(Rect lot, GardenZone zone, Vector2 point,
            IReadOnlyList<GardenZone> zones, IReadOnlyList<Vector2[]> walls, bool hasHedge,
            Vector2 hedgeStart, Vector2 hedgeEnd, List<GardenPick> earlier)
        {
            if (!InsideRect(lot, point) || !PointInPolygon(point, zone.Outline))
                return false;
            if (MinBlockedDistance(point, zones) < ShrubBlockedClearance)
                return false;
            if (MinWallDistance(point, walls) < ShrubWallClearance)
                return false;
            if (hasHedge && SegmentDistance(point, hedgeStart, hedgeEnd) < ShrubHedgeClearance)
                return false;
            return MinPickDistance(point, earlier) >= ShrubPickClearance;
        }

        private static bool TreeAllowed(Rect lot, GardenZone zone, Vector2 point,
            IReadOnlyList<GardenZone> zones, IReadOnlyList<Vector2[]> walls, List<GardenPick> earlier)
        {
            if (!InsideRect(lot, point) || !PointInPolygon(point, zone.Outline))
                return false;
            if (MinDistanceToKind(point, zones, "driveway") < TreeBlockedClearance)
                return false;
            if (MinDistanceToKind(point, zones, "footpath") < TreeBlockedClearance)
                return false;
            if (MinWallDistance(point, walls) < TreeBlockedClearance)
                return false;
            if (RectEdgeDistance(lot, point) < TreeEdgeClearance)
                return false;
            if (MinRoleDistance(point, earlier, "tree") < TreeTreeClearance)
                return false;
            return MinRoleDistance(point, earlier, "shrub") >= TreeShrubClearance;
        }

        private static GardenPick MakePick(string role, string[] names, System.Random rng, Vector2 point) =>
            new GardenPick(names[rng.Next(names.Length)], role, point.x, point.y,
                (float)(rng.NextDouble() * 360d), MinScale + (float)rng.NextDouble() * ScaleSpread);

        private static List<int> ZoneIndices(IReadOnlyList<GardenZone> zones, Func<string, bool> match)
        {
            var indices = new List<int>();
            for (var i = 0; i < zones.Count; i++)
                if (match(zones[i].Kind))
                    indices.Add(i);
            return indices;
        }

        private static int NextIndex(System.Random rng, int count) => (int)(rng.NextDouble() * count);

        private static Vector2 RandomInBounds(System.Random rng, Vector2[] outline)
        {
            var bounds = OutlineBounds(outline);
            var u = (float)rng.NextDouble();
            var v = (float)rng.NextDouble();
            return new Vector2(Mathf.Lerp(bounds.xMin, bounds.xMax, u), Mathf.Lerp(bounds.yMin, bounds.yMax, v));
        }

        private static Rect OutlineBounds(Vector2[] outline)
        {
            if (outline == null || outline.Length == 0)
                return default;

            var minX = outline[0].x;
            var minY = outline[0].y;
            var maxX = minX;
            var maxY = minY;
            for (var i = 1; i < outline.Length; i++)
            {
                minX = Mathf.Min(minX, outline[i].x);
                minY = Mathf.Min(minY, outline[i].y);
                maxX = Mathf.Max(maxX, outline[i].x);
                maxY = Mathf.Max(maxY, outline[i].y);
            }

            return Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        private static float FrontageLength(Rect lot, BlockFace face) =>
            face is BlockFace.South or BlockFace.North ? lot.width : lot.height;

        private static Vector2 EdgePoint(Rect lot, BlockFace face, float along) => face switch
        {
            BlockFace.South => new Vector2(lot.xMin + along, lot.yMin + HedgeInset),
            BlockFace.North => new Vector2(lot.xMin + along, lot.yMax - HedgeInset),
            BlockFace.West => new Vector2(lot.xMin + HedgeInset, lot.yMin + along),
            _ => new Vector2(lot.xMax - HedgeInset, lot.yMin + along)
        };

        private static bool IsShrubZone(string kind) =>
            kind != null && (kind.StartsWith("front-yard", StringComparison.OrdinalIgnoreCase) ||
                             kind.StartsWith("side-yard-", StringComparison.OrdinalIgnoreCase));

        private static bool IsBackyard(string kind) =>
            string.Equals(kind, "backyard", StringComparison.OrdinalIgnoreCase);

        private static bool IsBlocked(string kind) =>
            string.Equals(kind, "driveway", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "footpath", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, "building-pad", StringComparison.OrdinalIgnoreCase);

        private static bool InsideBlocked(Vector2 point, IReadOnlyList<GardenZone> zones)
        {
            for (var i = 0; i < zones.Count; i++)
                if (IsBlocked(zones[i].Kind) && PointInPolygon(point, zones[i].Outline))
                    return true;
            return false;
        }

        private static float MinBlockedDistance(Vector2 point, IReadOnlyList<GardenZone> zones)
        {
            var best = float.MaxValue;
            for (var i = 0; i < zones.Count; i++)
            {
                if (!IsBlocked(zones[i].Kind))
                    continue;
                var distance = PolygonDistance(point, zones[i].Outline);
                if (distance < best)
                    best = distance;
            }
            return best;
        }

        private static float MinDistanceToKind(Vector2 point, IReadOnlyList<GardenZone> zones, string kind)
        {
            var best = float.MaxValue;
            for (var i = 0; i < zones.Count; i++)
            {
                if (!string.Equals(zones[i].Kind, kind, StringComparison.OrdinalIgnoreCase))
                    continue;
                var distance = PolygonDistance(point, zones[i].Outline);
                if (distance < best)
                    best = distance;
            }
            return best;
        }

        private static float MinWallDistance(Vector2 point, IReadOnlyList<Vector2[]> walls)
        {
            if (walls == null)
                return float.MaxValue;

            var best = float.MaxValue;
            for (var w = 0; w < walls.Count; w++)
            {
                var wall = walls[w];
                if (wall == null || wall.Length == 0)
                    continue;
                if (wall.Length == 1)
                {
                    best = Mathf.Min(best, Vector2.Distance(point, wall[0]));
                    continue;
                }
                for (var i = 1; i < wall.Length; i++)
                    best = Mathf.Min(best, SegmentDistance(point, wall[i - 1], wall[i]));
            }
            return best;
        }

        private static float MinPickDistance(Vector2 point, List<GardenPick> picks)
        {
            var best = float.MaxValue;
            for (var i = 0; i < picks.Count; i++)
                best = Mathf.Min(best, Vector2.Distance(point, new Vector2(picks[i].X, picks[i].Z)));
            return best;
        }

        private static float MinRoleDistance(Vector2 point, List<GardenPick> picks, string role)
        {
            var best = float.MaxValue;
            for (var i = 0; i < picks.Count; i++)
            {
                if (!string.Equals(picks[i].Role, role, StringComparison.Ordinal))
                    continue;
                best = Mathf.Min(best, Vector2.Distance(point, new Vector2(picks[i].X, picks[i].Z)));
            }
            return best;
        }

        private static float PolygonDistance(Vector2 point, Vector2[] outline)
        {
            if (outline == null || outline.Length < 2)
                return float.MaxValue;
            if (PointInPolygon(point, outline))
                return 0f;

            var best = float.MaxValue;
            for (var i = 0; i < outline.Length; i++)
            {
                var previous = outline[i == 0 ? outline.Length - 1 : i - 1];
                best = Mathf.Min(best, SegmentDistance(point, previous, outline[i]));
            }
            return best;
        }

        private static float SegmentDistance(Vector2 point, Vector2 a, Vector2 b)
        {
            var segment = b - a;
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= 1e-12f)
                return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSquared);
            return Vector2.Distance(point, a + segment * t);
        }

        private static bool InsideRect(Rect lot, Vector2 point) =>
            point.x >= lot.xMin && point.x <= lot.xMax && point.y >= lot.yMin && point.y <= lot.yMax;

        private static float RectEdgeDistance(Rect lot, Vector2 point) =>
            Mathf.Min(Mathf.Min(point.x - lot.xMin, lot.xMax - point.x),
                Mathf.Min(point.y - lot.yMin, lot.yMax - point.y));

        private static bool PointInPolygon(Vector2 point, Vector2[] polygon)
        {
            if (polygon == null || polygon.Length < 3)
                return false;

            var inside = false;
            for (var i = 0; i < polygon.Length; i++)
            {
                var j = i == 0 ? polygon.Length - 1 : i - 1;
                if (polygon[i].y > point.y == polygon[j].y > point.y)
                    continue;
                var crossingX = (polygon[j].x - polygon[i].x) * (point.y - polygon[i].y) /
                                (polygon[j].y - polygon[i].y) + polygon[i].x;
                if (point.x < crossingX)
                    inside = !inside;
            }
            return inside;
        }
    }
}
