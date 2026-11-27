using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.City
{
    /// <summary>Applies local foundation blends and short front-yard approaches to Unity Terrain.</summary>
    internal sealed partial class CityPartialLotGrading
    {
        private const float ApproachHalfWidth = 0.55f;
        private const float ApproachFeather = 0.9f;

        public void ApplyFoundations()
        {
            if (_foundations.Count == 0)
                return;

            var bounds = _foundations[0].Lot;
            foreach (var foundation in _foundations)
                bounds = Union(bounds, foundation.Lot);
            if (!WorldTileInfoUtility.TryResolveAllTerrainsOverlapping(bounds, out var terrains))
                return;

            foreach (var terrain in terrains)
                ApplyTerrain(terrain);
        }

        private void ApplyTerrain(Terrain terrain)
        {
            var origin = terrain.transform.position;
            var size = terrain.terrainData.size;
            if (size.y <= 0f)
                return;
            var tile = new Rect(origin.x, origin.z, size.x, size.z);
            var patches = CollectPatches(tile, out var bounds);
            if (patches.Count == 0)
                return;
            var data = terrain.terrainData;
            var resolution = data.heightmapResolution;
            var spacing = tile.size / (resolution - 1);
            var min = ToSample(bounds.min, tile.min, spacing, resolution);
            var max = ToSample(bounds.max, tile.min, spacing, resolution) + Vector2Int.one;
            max = Vector2Int.Min(max, Vector2Int.one * (resolution - 1));
            var width = max.x - min.x + 1;
            var height = max.y - min.y + 1;
            var heights = data.GetHeights(min.x, min.y, width, height);
            var baseline = (float[,])heights.Clone();
            var priorities = new float[height, width];
            var roadSafety = Mathf.Max(spacing.x, spacing.y);
            var window = new TerrainPatchWindow(tile.min, spacing, min, max, origin.y, size.y,
                heights, baseline, priorities, roadSafety);
            var changed = false;
            foreach (var foundation in patches)
                changed |= ApplyPatch(tile, window, foundation);
            if (!changed)
                return;
#if UNITY_EDITOR
            if (_recordUndo)
                Undo.RegisterCompleteObjectUndo(data, "Grade city lot foundations");
#endif
            TerrainHeightFlattener.PrepareHeightmapWrite(terrain, heights, min.x, min.y, width, height);
            data.SetHeightsDelayLOD(min.x, min.y, heights);
            data.SyncHeightmap();
            terrain.Flush();
        }

        private List<Foundation> CollectPatches(Rect tile, out Rect bounds)
        {
            bounds = default;
            var patches = new List<Foundation>();
            foreach (var foundation in _foundations)
            {
                var clipped = Intersect(PatchBounds(foundation), tile);
                if (clipped.width <= 0f || clipped.height <= 0f)
                    continue;
                bounds = patches.Count == 0 ? clipped : Union(bounds, clipped);
                patches.Add(foundation);
            }
            return patches;
        }

        private bool ApplyPatch(Rect tile, TerrainPatchWindow window, Foundation foundation)
        {
            var bounds = Intersect(PatchBounds(foundation), tile);
            var first = Vector2Int.Max(window.Min, ToSample(bounds.min, tile.min, window.Spacing, int.MaxValue));
            var last = Vector2Int.Min(window.Max, ToSample(bounds.max, tile.min, window.Spacing, int.MaxValue) + Vector2Int.one);
            var changed = false;
            for (var z = first.y; z <= last.y; z++)
            for (var x = first.x; x <= last.x; x++)
            {
                var point = window.Origin + Vector2.Scale(window.Spacing, new Vector2(x, z));
                var row = z - window.Min.y;
                var column = x - window.Min.x;
                if (!TryResolveTerrainChange(foundation, point, window.RoadSafety, out var target,
                        out var weight, out var priority) || priority <= window.Priorities[row, column])
                    continue;
                window.Priorities[row, column] = priority;
                var current = window.Baseline[row, column] * window.HeightScale + window.OriginY;
                var delta = Mathf.Clamp(target - current, -MaximumCutOrFill, MaximumCutOrFill) * weight;
                var next = Mathf.Clamp01((current + delta - window.OriginY) / window.HeightScale);
                if (Mathf.Abs(window.Heights[row, column] - next) <= 0.000001f)
                    continue;
                window.Heights[row, column] = next;
                changed = true;
            }
            return changed;
        }

        private bool TryResolveTerrainChange(
            Foundation foundation, Vector2 point, float roadSafety, out float target, out float weight, out float priority)
        {
            target = weight = priority = 0f;
            if (!foundation.Lot.Contains(point) || RoadEdgeDistance(point) < roadSafety || _protectedWater(point))
                return false;
            var inside = foundation.Footprint.Contains(point);
            var offset = RectDistance(foundation.Footprint, point);
            var edgeFade = inside ? 1f : Mathf.Clamp01(InnerRectDistance(foundation.Lot, point) / FoundationFeather);
            var approach = ApproachAt(foundation, point);
            if (!inside && approach.Weight > 0f)
            {
                target = approach.Height;
                weight = approach.Weight * edgeFade;
                priority = 1f + weight;
                return weight > 0f;
            }
            target = foundation.Floor - FloorClearance;
            weight = (1f - Mathf.SmoothStep(0f, 1f, offset / FoundationFeather)) * edgeFade;
            priority = inside ? 3f : weight;
            return weight > 0f;
        }

        private static (float Height, float Weight) ApproachAt(Foundation foundation, Vector2 point)
        {
            var axis = foundation.Yard - foundation.Door;
            if (axis.sqrMagnitude < 0.01f)
                return default;
            var t = Mathf.Clamp01(Vector2.Dot(point - foundation.Door, axis) / axis.sqrMagnitude);
            var distance = Vector2.Distance(point, foundation.Door + axis * t);
            var weight = 1f - Mathf.SmoothStep(0f, 1f, (distance - ApproachHalfWidth) / ApproachFeather);
            return (Mathf.Lerp(foundation.DoorHeight, foundation.YardHeight, t) - FloorClearance, weight);
        }

        private static Rect PatchBounds(Foundation foundation)
        {
            var reach = Vector2.one * FoundationFeather;
            var footprint = Rect.MinMaxRect(foundation.Footprint.xMin - reach.x, foundation.Footprint.yMin - reach.y,
                foundation.Footprint.xMax + reach.x, foundation.Footprint.yMax + reach.y);
            var approach = Vector2.one * (ApproachHalfWidth + ApproachFeather);
            var min = Vector2.Min(foundation.Door, foundation.Yard) - approach;
            var max = Vector2.Max(foundation.Door, foundation.Yard) + approach;
            return Intersect(foundation.Lot, Union(footprint, Rect.MinMaxRect(min.x, min.y, max.x, max.y)));
        }

        private static float RectDistance(Rect rect, Vector2 point) =>
            Vector2.Distance(point, new Vector2(Mathf.Clamp(point.x, rect.xMin, rect.xMax),
                Mathf.Clamp(point.y, rect.yMin, rect.yMax)));

        private static float InnerRectDistance(Rect rect, Vector2 point) =>
            Mathf.Min(Mathf.Min(point.x - rect.xMin, rect.xMax - point.x),
                Mathf.Min(point.y - rect.yMin, rect.yMax - point.y));

        private static Vector2Int ToSample(Vector2 point, Vector2 origin, Vector2 spacing, int resolution) =>
            new(Mathf.Clamp(Mathf.FloorToInt((point.x - origin.x) / spacing.x), 0, resolution - 1),
                Mathf.Clamp(Mathf.FloorToInt((point.y - origin.y) / spacing.y), 0, resolution - 1));

        private static Rect Union(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
                Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        private static Rect Intersect(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
                Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        private readonly struct TerrainPatchWindow
        {
            public readonly Vector2 Origin, Spacing;
            public readonly Vector2Int Min, Max;
            public readonly float OriginY, HeightScale, RoadSafety;
            public readonly float[,] Heights, Baseline, Priorities;

            public TerrainPatchWindow(Vector2 origin, Vector2 spacing, Vector2Int min, Vector2Int max,
                float originY, float heightScale, float[,] heights, float[,] baseline, float[,] priorities, float roadSafety)
            {
                Origin = origin;
                Spacing = spacing;
                Min = min;
                Max = max;
                OriginY = originY;
                HeightScale = heightScale;
                Heights = heights;
                Baseline = baseline;
                Priorities = priorities;
                RoadSafety = roadSafety;
            }
        }
    }
}
