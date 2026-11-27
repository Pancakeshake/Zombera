using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     One tested suburb piece: streets, lots, walls and its edge ports in a local frame where +y
    ///     is uphill. The JSON is fixed format (A:\ZomberaTemp\wb-par\lot-templates), so the loader
    ///     re-runs the two checks placement depends on: no two lots overlap, and every lot fronts the
    ///     street it names.
    /// </summary>
    public sealed class TownTemplate
    {
        public string Id;
        public string Kind;
        public string SlopeBand;
        public float GradeMin;
        public float GradeMax;
        public float SizeX;
        public float SizeY;
        public readonly List<TownTemplatePort> Ports = new();
        public readonly List<TownTemplateStreet> Streets = new();
        public readonly List<TownTemplateLot> Lots = new();
        public readonly List<TownTemplateWall> Walls = new();
        public float MinPadZ;

        public TownTemplateStreet Street(string id)
        {
            for (var i = 0; i < Streets.Count; i++)
                if (string.Equals(Streets[i].Id, id, StringComparison.Ordinal))
                    return Streets[i];
            return null;
        }
    }

    public sealed class TownTemplatePort
    {
        public string Edge;
        public float Offset;
        public float Width;
        public string Role;

        public Vector2 Point(float sizeX, float sizeY) => Edge switch
        {
            "W" => new Vector2(0f, Offset),
            "E" => new Vector2(sizeX, Offset),
            "S" => new Vector2(Offset, 0f),
            _ => new Vector2(Offset, sizeY)
        };

        public Vector2 Outward => Edge switch
        {
            "W" => Vector2.left,
            "E" => Vector2.right,
            "S" => Vector2.down,
            _ => Vector2.up
        };
    }

    public sealed class TownTemplateStreet
    {
        public string Id;
        public float Width;
        public readonly List<Vector3> Points = new();
        public string EndCap;
        public float CapRadius;
        public bool EdgeShared;
    }

    public sealed class TownTemplateLot
    {
        public string Id;
        public readonly List<Vector2> Polygon = new();
        public string FrontStreet;
        public int FrontA;
        public int FrontB;
        public float PadZ;
        public string Use;

        public bool IsOpen =>
            string.Equals(Use, "open", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Use, "park", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class TownTemplateWall
    {
        public readonly List<Vector2> Points = new();
        public float HeightM;
        public string Retains;
    }

    /// <summary>Reads one template file's text. Validation is separate so a test can feed a mutant.</summary>
    public static class TownTemplateParser
    {
        public static TownTemplate Parse(string text)
        {
            var root = TownTemplateJson.Parse(text) as Dictionary<string, object>;
            if (root == null)
                throw new FormatException("template root is not an object");
            var template = new TownTemplate
            {
                Id = Text(root, "id"),
                Kind = Text(root, "kind"),
                SlopeBand = Text(root, "slopeBand")
            };
            var size = Numbers(root, "size");
            if (size.Count >= 2)
            {
                template.SizeX = (float)size[0];
                template.SizeY = (float)size[1];
            }

            var grade = Numbers(root, "gradeRangePercent");
            if (grade.Count >= 2)
            {
                template.GradeMin = (float)grade[0];
                template.GradeMax = (float)grade[1];
            }

            foreach (var entry in Objects(root, "ports"))
                template.Ports.Add(new TownTemplatePort
                {
                    Edge = Text(entry, "edge"), Offset = (float)Number(entry, "offset"),
                    Width = (float)Number(entry, "width"), Role = Text(entry, "role")
                });
            foreach (var entry in Objects(root, "streets"))
            {
                var street = new TownTemplateStreet
                {
                    Id = Text(entry, "id"), Width = (float)Number(entry, "width"),
                    EndCap = Text(entry, "endCap"), CapRadius = (float)Number(entry, "capRadius"),
                    EdgeShared = Flag(entry, "edgeShared")
                };
                foreach (var point in Arrays(entry, "points"))
                    if (point.Count >= 2)
                        street.Points.Add(new Vector3((float)point[0], (float)point[1],
                            point.Count > 2 ? (float)point[2] : 0f));
                template.Streets.Add(street);
            }

            foreach (var entry in Objects(root, "lots"))
            {
                var lot = new TownTemplateLot
                {
                    Id = Text(entry, "id"), FrontStreet = Text(entry, "frontStreet"),
                    PadZ = (float)Number(entry, "padZ"), Use = Text(entry, "use")
                };
                var edge = Numbers(entry, "frontEdge");
                if (edge.Count >= 2)
                {
                    lot.FrontA = (int)edge[0];
                    lot.FrontB = (int)edge[1];
                }

                foreach (var point in Arrays(entry, "polygon"))
                    if (point.Count >= 2)
                        lot.Polygon.Add(new Vector2((float)point[0], (float)point[1]));
                template.Lots.Add(lot);
            }

            foreach (var entry in Objects(root, "walls"))
            {
                var wall = new TownTemplateWall
                {
                    HeightM = (float)Number(entry, "heightM"), Retains = Text(entry, "retains")
                };
                foreach (var point in Arrays(entry, "points"))
                    if (point.Count >= 2)
                        wall.Points.Add(new Vector2((float)point[0], (float)point[1]));
                template.Walls.Add(wall);
            }

            template.MinPadZ = 0f;
            for (var i = 0; i < template.Lots.Count; i++)
                if (i == 0 || template.Lots[i].PadZ < template.MinPadZ)
                    template.MinPadZ = template.Lots[i].PadZ;
            return template;
        }

        private static string Text(Dictionary<string, object> value, string key) =>
            value.TryGetValue(key, out var found) ? found as string ?? string.Empty : string.Empty;

        private static double Number(Dictionary<string, object> value, string key) =>
            value.TryGetValue(key, out var found) && found is double number ? number : 0d;

        private static bool Flag(Dictionary<string, object> value, string key) =>
            value.TryGetValue(key, out var found) && found is bool flag && flag;

        private static List<double> Numbers(Dictionary<string, object> value, string key)
        {
            var result = new List<double>();
            if (!value.TryGetValue(key, out var found) || found is not List<object> list)
                return result;
            foreach (var item in list)
                if (item is double number)
                    result.Add(number);
            return result;
        }

        private static List<Dictionary<string, object>> Objects(Dictionary<string, object> value,
            string key)
        {
            var result = new List<Dictionary<string, object>>();
            if (!value.TryGetValue(key, out var found) || found is not List<object> list)
                return result;
            foreach (var item in list)
                if (item is Dictionary<string, object> entry)
                    result.Add(entry);
            return result;
        }

        private static List<List<double>> Arrays(Dictionary<string, object> value, string key)
        {
            var result = new List<List<double>>();
            if (!value.TryGetValue(key, out var found) || found is not List<object> list)
                return result;
            foreach (var item in list)
            {
                var point = new List<double>();
                if (item is List<object> numbers)
                    foreach (var number in numbers)
                        if (number is double single)
                            point.Add(single);
                result.Add(point);
            }

            return result;
        }
    }

    /// <summary>The two placement checks the pilot's checker guarantees, re-run at load time.</summary>
    public static class TownTemplateValidator
    {
        public static bool Validate(TownTemplate template, out string reason)
        {
            reason = null;
            if (template == null)
            {
                reason = "null template";
                return false;
            }

            if (template.SizeX < 60f || template.SizeY < 60f ||
                Mathf.Abs(template.SizeX % 60f) > 0.01f || Mathf.Abs(template.SizeY % 60f) > 0.01f)
                return Fail("size is not a multiple of 60 m", out reason);
            if (template.Streets.Count == 0 || template.Lots.Count == 0)
                return Fail("no streets or lots", out reason);
            for (var a = 0; a < template.Lots.Count; a++)
            {
                var lot = template.Lots[a];
                if (lot.Polygon.Count < 3)
                    return Fail(lot.Id + " has a degenerate polygon", out reason);
                for (var v = 0; v < lot.Polygon.Count; v++)
                    if (!Inside(lot.Polygon[v], template.SizeX, template.SizeY))
                        return Fail(lot.Id + " leaves the footprint", out reason);
                for (var b = a + 1; b < template.Lots.Count; b++)
                    if (Overlaps(lot.Polygon, template.Lots[b].Polygon))
                        return Fail(lot.Id + " overlaps " + template.Lots[b].Id, out reason);
                if (!FacesStreet(template, lot))
                    return Fail(lot.Id + " does not face " + lot.FrontStreet, out reason);
            }

            for (var i = 0; i < template.Walls.Count; i++)
                if (template.Walls[i].Points.Count < 2 || template.Walls[i].HeightM <= 0f)
                    return Fail("degenerate wall", out reason);
            return true;
        }

        private static bool Fail(string why, out string reason)
        {
            reason = why;
            return false;
        }

        private static bool Inside(Vector2 point, float sizeX, float sizeY) =>
            point.x >= -0.02f && point.y >= -0.02f && point.x <= sizeX + 0.02f &&
            point.y <= sizeY + 0.02f;

        public static bool Overlaps(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b)
        {
            for (var i = 0; i < a.Count; i++)
            for (var j = 0; j < b.Count; j++)
                if (SegmentsCross(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count]))
                    return true;
            // Lots that share an edge or a corner are neighbours, not overlaps: only a point that is
            // strictly inside the other polygon counts. (A centroid is not used: open pockets and
            // curved lots can be concave, and their centroid may lie outside their own polygon.)
            return StrictlyInside(a, b[0]) || StrictlyInside(b, a[0]) ||
                   StrictlyInside(a, b[b.Count / 2]) || StrictlyInside(b, a[a.Count / 2]);
        }

        private static bool StrictlyInside(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            if (!Contains(polygon, point))
                return false;
            // The pilot's polygons round boundary coordinates; a neighbour may look a few
            // centimetres inside. Ten centimetres of clearance is a real overlap, a seam is not.
            for (var i = 0; i < polygon.Count; i++)
                if (DistanceToSegment(point, polygon[i], polygon[(i + 1) % polygon.Count]) < 0.1f)
                    return false;
            return true;
        }

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var o1 = Cross(a, b, c);
            var o2 = Cross(a, b, d);
            var o3 = Cross(c, d, a);
            var o4 = Cross(c, d, b);
            // Shared boundaries differ by float noise at town scale: only a crossing well clear of
            // both lines counts, so neighbours are not reported as overlaps.
            return o1 * o2 < 0f && o3 * o4 < 0f && Mathf.Abs(o1) > 0.05f &&
                   Mathf.Abs(o2) > 0.05f && Mathf.Abs(o3) > 0.05f && Mathf.Abs(o4) > 0.05f;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 c) =>
            (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        private static bool Contains(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            var inside = false;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        private static bool FacesStreet(TownTemplate template, TownTemplateLot lot)
        {
            if (lot.FrontA < 0 || lot.FrontB < 0 || lot.FrontA >= lot.Polygon.Count ||
                lot.FrontB >= lot.Polygon.Count)
                return false;
            var street = template.Street(lot.FrontStreet);
            if (street == null || street.Points.Count < 2)
                return false;
            var front = (lot.Polygon[lot.FrontA] + lot.Polygon[lot.FrontB]) * 0.5f;
            var best = float.MaxValue;
            for (var i = 1; i < street.Points.Count; i++)
                best = Mathf.Min(best, DistanceToSegment(front, street.Points[i - 1],
                    street.Points[i]) - street.Width * 0.5f);
            return best <= 3f;
        }

        public static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }
    }
}
