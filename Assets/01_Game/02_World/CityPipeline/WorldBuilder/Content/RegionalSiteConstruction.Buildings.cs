using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Keeps shelter and trade interiors walkable by leaving a real opening in the approach-facing wall.
    public static partial class RegionalSiteConstruction
    {
        private static bool IsEnclosedBuilding(string kind) =>
            kind is "Building" or "RangerStation" or "Cabin" or "BackcountryShelter" or
                "Farmhouse" or "Barn" or "Market" or "FeedStore" or "Mill" or "Warehouse" or "Cottage" or
                "RepairGarage" or "Motel" or "Amenities";

        private static void BuildCanopy(ulong siteId, Vector3[] vertices, List<RegionalBuiltPart> result,
            LandformField field)
        {
            var center = Vector3.zero;
            var roof = vertices[0].y;
            foreach (var vertex in vertices)
            {
                center += vertex;
                roof = Mathf.Max(roof, vertex.y);
            }
            center /= vertices.Length;
            roof += 4.2f;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i].y = roof;
                var inset = Vector3.Lerp(vertices[i], center, 0.08f);
                AddCanopyColumn(siteId, new Vector2(inset.x, inset.z), roof, field, result);
            }
        }

        private static void AddCanopyColumn(ulong siteId, Vector2 anchor, float roof, LandformField field,
            List<RegionalBuiltPart> result)
        {
            const float halfWidth = 0.2f;
            var outline = new[]
            {
                anchor + new Vector2(-halfWidth, -halfWidth), anchor + new Vector2(-halfWidth, halfWidth),
                anchor + new Vector2(halfWidth, halfWidth), anchor + new Vector2(halfWidth, -halfWidth)
            };
            var vertices = GroundVertices(outline, field, "CanopyColumn");
            var height = roof - vertices[0].y;
            if (height < 1f)
                return;
            var triangles = Face(vertices);
            Extrude(ref vertices, triangles, height);
            result.Add(new RegionalBuiltPart(siteId, "CanopyColumn", "Canopy support", vertices, triangles.ToArray(), true));
        }
        private static void BuildOpenBuilding(RegionalSite site, ref Vector3[] ground, List<int> triangles, float height)
        {
            var flat = ground[0].y;
            foreach (var vertex in ground)
                flat = Mathf.Max(flat, vertex.y);
            var eave = flat + height;
            var roof = (Vector3[])ground.Clone();
            for (var i = 0; i < roof.Length; i++)
                roof[i].y = eave;
            var mesh = new List<Vector3>(64);
            mesh.AddRange(ground);
            mesh.AddRange(roof);
            var floor = triangles.ToArray();
            foreach (var index in floor)
                triangles.Add(index + ground.Length);
            for (var i = 0; i < floor.Length; i += 3)
                triangles.AddRange(new[] { floor[i] + ground.Length, floor[i + 2] + ground.Length, floor[i + 1] + ground.Length });

            var opening = ApproachWall(site, ground);
            for (var i = 0; i < ground.Length; i++)
                AddBuildingWall(mesh, triangles, ground[i], ground[(i + 1) % ground.Length], eave, i == opening);
            ground = mesh.ToArray();
        }

        private static int ApproachWall(RegionalSite site, Vector3[] ground)
        {
            var target = site.Access.Count > 0 && site.Access[0].PointsXZ.Count > 0
                ? site.Access[0].PointsXZ[^1]
                : site.CenterXZ;
            var bestEdge = 0;
            var bestDistance = float.PositiveInfinity;
            for (var i = 0; i < ground.Length; i++)
            {
                var a = ground[i];
                var b = ground[(i + 1) % ground.Length];
                if ((a - b).sqrMagnitude < 2.8f * 2.8f)
                    continue;
                var center = (a + b) * 0.5f;
                var difference = new Vector2(center.x, center.z) - target;
                if (difference.sqrMagnitude >= bestDistance)
                    continue;
                bestDistance = difference.sqrMagnitude;
                bestEdge = i;
            }
            return bestEdge;
        }

        private static void AddBuildingWall(List<Vector3> mesh, List<int> triangles, Vector3 start, Vector3 end,
            float eave, bool opening)
        {
            var length = Vector2.Distance(new Vector2(start.x, start.z), new Vector2(end.x, end.z));
            if (!opening || length <= 2.8f)
            {
                AddWallFace(mesh, triangles, start, end, eave);
                return;
            }

            var edge = 0.9f / length;
            var left = Vector3.Lerp(start, end, 0.5f - edge);
            var right = Vector3.Lerp(start, end, 0.5f + edge);
            AddWallFace(mesh, triangles, start, left, eave);
            AddWallFace(mesh, triangles, right, end, eave);
            var lintel = Mathf.Max(left.y, right.y) + 2.2f;
            left.y = right.y = lintel;
            if (lintel < eave - 0.05f)
                AddWallFace(mesh, triangles, left, right, eave);
        }

        private static void AddWallFace(List<Vector3> mesh, List<int> triangles, Vector3 left, Vector3 right, float top)
        {
            var index = mesh.Count;
            mesh.Add(left);
            mesh.Add(right);
            mesh.Add(new Vector3(right.x, top, right.z));
            mesh.Add(new Vector3(left.x, top, left.z));
            triangles.AddRange(new[] { index, index + 1, index + 2, index, index + 2, index + 3,
                index, index + 2, index + 1, index, index + 3, index + 2 });
        }
    }
}
