using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class RegionalSiteConstruction
    {
        private static void BuildFerryPier(ulong siteId, RegionalFerryDock dock, LandformField field,
            float seaLevel, List<RegionalBuiltPart> result)
        {
            const float halfWidth = 3f;
            const float flatLanding = 4f;
            var length = Vector2.Distance(dock.ShoreXZ, dock.BerthXZ);
            var side = new Vector2(-dock.WaterwardXZ.y, dock.WaterwardXZ.x);
            var seaDeck = seaLevel + RegionalFerryBoatLayout.DeckAboveWaterMeters;
            var count = Mathf.Max(2, Mathf.CeilToInt(length / 2f));
            var vertices = new Vector3[2 * (count + 1)];
            var triangles = new List<int>(count * 6);
            var bank = Height(field, dock.ShoreXZ) + 0.10f;
            var heights = new float[count + 1];
            for (var i = 0; i <= count; i++)
            {
                var distance = length * i / count;
                var center = dock.ShoreXZ + dock.WaterwardXZ * distance;
                var width = Mathf.Lerp(0.9f, halfWidth, Mathf.Clamp01(distance / 10f));
                var left = center - side * width;
                var right = center + side * width;
                heights[i] = PierHeight(field, distance, length, flatLanding, bank, seaDeck, left, right);
                vertices[2 * i] = new Vector3(left.x, 0f, left.y);
                vertices[2 * i + 1] = new Vector3(right.x, 0f, right.y);
                if (i < count)
                    triangles.AddRange(new[] { 2 * i, 2 * i + 1, 2 * i + 2, 2 * i + 1, 2 * i + 3, 2 * i + 2 });
            }
            LimitPierGrades(heights, length / count, 0.42f);
            for (var i = 0; i < heights.Length; i++)
                vertices[2 * i].y = vertices[2 * i + 1].y = heights[i];
            AddPierApproach(siteId, dock, vertices[0].y, field, result);
            result.Add(new RegionalBuiltPart(siteId, "FerryLanding", "Ferry boarding pier", vertices,
                triangles.ToArray(), true));
            AddFerryPierSupports(siteId, vertices, field, result);
        }

        internal static void LimitPierGrades(float[] heights, float stationLength, float maxGrade)
        {
            var rise = stationLength * maxGrade;
            for (var i = heights.Length - 2; i >= 0; i--)
                heights[i] = Mathf.Max(heights[i], heights[i + 1] - rise);
            for (var i = 1; i < heights.Length; i++)
                heights[i] = Mathf.Max(heights[i], heights[i - 1] - rise);
        }

        private static void AddPierApproach(ulong siteId, RegionalFerryDock dock, float pierHeight,
            LandformField field, List<RegionalBuiltPart> result)
        {
            var side = new Vector2(-dock.WaterwardXZ.y, dock.WaterwardXZ.x);
            var start = dock.ShoreXZ - dock.WaterwardXZ * 4f;
            var left = start - side * 0.9f;
            var right = start + side * 0.9f;
            var endLeft = dock.ShoreXZ - side * 0.9f;
            var endRight = dock.ShoreXZ + side * 0.9f;
            var vertices = new[]
            {
                Ground(field, left, 0.03f), Ground(field, right, 0.03f),
                new Vector3(endLeft.x, pierHeight, endLeft.y),
                new Vector3(endRight.x, pierHeight, endRight.y)
            };
            result.Add(new RegionalBuiltPart(siteId, "FerryPierApproach", "Shore approach", vertices,
                new[] { 0, 1, 2, 1, 3, 2 }, true));
        }
        private static float PierHeight(LandformField field, float distance, float length, float landing, float bank,
            float seaDeck, Vector2 left, Vector2 right)
        {
            if (distance < 0.01f)
                return bank;
            var run = Mathf.Max(0.1f, length - landing);
            var ramp = Mathf.Lerp(bank, seaDeck, Mathf.Clamp01(distance / run));
            var clearance = Mathf.Max(Height(field, left), Height(field, right)) + 0.08f;
            return Mathf.Max(ramp, clearance);
        }

        private static void AddFerryPierSupports(ulong siteId, Vector3[] tread, LandformField field,
            List<RegionalBuiltPart> result)
        {
            for (var i = 6; i < tread.Length - 2; i += 8)
            {
                AddFerryPile(siteId, Vector3.Lerp(tread[i], tread[i + 1], 0.17f), field, result);
                AddFerryPile(siteId, Vector3.Lerp(tread[i], tread[i + 1], 0.83f), field, result);
            }
        }

        private static void AddHarborJettySupports(ulong siteId, Vector3[] deck, LandformField field,
            List<RegionalBuiltPart> result)
        {
            var rows = Mathf.Max(2, Mathf.CeilToInt((deck[3] - deck[0]).magnitude / 9f));
            for (var row = 1; row <= rows; row++)
            {
                var t = row / (rows + 0.25f);
                var left = Vector3.Lerp(deck[0], deck[3], t);
                var right = Vector3.Lerp(deck[1], deck[2], t);
                AddFerryPile(siteId, Vector3.Lerp(left, right, 0.15f), field, result);
                AddFerryPile(siteId, Vector3.Lerp(left, right, 0.85f), field, result);
            }
        }

        private static void AddFerryPile(ulong siteId, Vector3 top, LandformField field, List<RegionalBuiltPart> result)
        {
            const float half = 0.17f;
            var anchor = new Vector2(top.x, top.z);
            var bottom = Height(field, anchor) - 0.20f;
            var rise = top.y - bottom;
            if (rise <= 0.6f)
                return;
            var vertices = new[]
            {
                new Vector3(top.x - half, bottom, top.z - half), new Vector3(top.x - half, bottom, top.z + half),
                new Vector3(top.x + half, bottom, top.z + half), new Vector3(top.x + half, bottom, top.z - half)
            };
            var triangles = Face(vertices);
            Extrude(ref vertices, triangles, rise);
            result.Add(new RegionalBuiltPart(siteId, "FerryPierPile", "Pier pile", vertices, triangles.ToArray(), false));
        }
    }
}
