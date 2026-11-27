using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class RegionalSiteConstruction
    {
        private static void SetFerryTerminalElevation(Vector3[] vertices, float deck, string kind)
        {
            for (var i = 0; i < vertices.Length; i++)
                vertices[i].y = deck + (kind == "FerryParkingBay" ? 0.025f : 0f);
        }

        private static void AddFerryParkingSupports(ulong siteId, Vector3[] vertices, LandformField field,
            List<RegionalBuiltPart> result)
        {
            var center = (vertices[0] + vertices[2]) * 0.5f;
            foreach (var corner in vertices)
                AddFerryPile(siteId, Vector3.Lerp(corner, center, 0.12f), field, result);
        }
        private static void AddFerryRampSupports(ulong id, Vector3[] vertices, LandformField field,
            List<RegionalBuiltPart> result)
        {
            var left = Vector3.Lerp(vertices[0], vertices[^2], 0.5f);
            var right = Vector3.Lerp(vertices[1], vertices[^1], 0.5f);
            AddFerryPile(id, Vector3.Lerp(left, right, 0.15f), field, result);
            AddFerryPile(id, Vector3.Lerp(left, right, 0.85f), field, result);
        }
        private static void BuildFerryShelter(ulong siteId, IReadOnlyList<Vector2> outline, LandformField field,
            List<RegionalBuiltPart> result, string kind)
        {
            var posts = GroundVertices(outline, field, "FerryShelter");
            var roofTop = posts[0].y;
            var center = Vector2.zero;
            foreach (var p in posts)
            {
                roofTop = Mathf.Max(roofTop, p.y);
                center += new Vector2(p.x, p.z);
            }
            roofTop += 2.55f;
            center /= posts.Length;
            for (var i = 0; i < outline.Count; i++)
            {
                var post = Vector2.Lerp(outline[i], center, 0.10f);
                var bottom = Height(field, post);
                AddShelterBox(siteId, kind + "Post", "Shelter post", post,
                    Vector2.up, 0.16f, 0.16f, bottom, roofTop, result);
                posts[i].y = roofTop + (i < 2 ? 0.22f : 0f);
            }
            var triangles = Face(posts);
            Extrude(ref posts, triangles, 0.17f);
            result.Add(new RegionalBuiltPart(siteId, kind, "Shelter roof", posts, triangles.ToArray(), true));

            var axis = (outline[1] - outline[0]).normalized;
            var bench = Vector2.Lerp((outline[0] + outline[1]) * 0.5f, center, 0.36f);
            AddShelterBox(siteId, kind + "Bench", "Waiting bench", bench, axis, 0.43f, 2.4f,
                Height(field, bench), Height(field, bench) + 0.47f, result);
        }

        private static void AddShelterBox(ulong siteId, string kind, string name, Vector2 center,
            Vector2 axis, float width, float length, float bottom, float top, List<RegionalBuiltPart> result)
        {
            var side = new Vector2(-axis.y, axis.x) * (width * 0.5f);
            var run = axis * (length * 0.5f);
            var corners = new[] { center - side - run, center + side - run, center + side + run, center - side + run };
            var vertices = new Vector3[4];
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] = new Vector3(corners[i].x, bottom, corners[i].y);
            var triangles = Face(vertices);
            Extrude(ref vertices, triangles, top - bottom);
            result.Add(new RegionalBuiltPart(siteId, kind, name, vertices, triangles.ToArray(), true));
        }

        private static void AddParkingBayMarking(ulong siteId, string name, Vector3[] outline, List<RegionalBuiltPart> result)
        {
            const float stripe = 0.075f;
            for (var i = 0; i < 3; i++)
            {
                var index = (i + 1) % outline.Length;
                var next = (index + 1) % outline.Length;
                var inwardA = outline[(index + outline.Length - 1) % outline.Length];
                var inwardB = outline[(next + 1) % outline.Length];
                var a = outline[index];
                var b = outline[next];
                var vertices = new[] { a, b, Vector3.MoveTowards(b, inwardB, stripe), Vector3.MoveTowards(a, inwardA, stripe) };
                result.Add(new RegionalBuiltPart(siteId, "FerryParkingBay", name, vertices, Face(vertices).ToArray(), false));
            }
        }
    }
}
