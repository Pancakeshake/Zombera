using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRegionalSitePlanner
    {
        // Precomputes the outline/access bounds that ClearsBusSite can actually touch.
        // A failed bounds test returns "clear" without changing any candidate decision.
        private sealed class BusSiteIndex
        {
            private readonly Rect[] _bounds;
            private readonly bool[] _present;

            public BusSiteIndex(List<RegionalSite> sites)
            {
                var count = sites?.Count ?? 0;
                _bounds = new Rect[count];
                _present = new bool[count];
                for (var i = 0; i < count; i++)
                    _bounds[i] = GeometryBounds(sites[i], out _present[i]);
            }

            public int Count => _bounds.Length;

            public bool MayTouch(int index, Vector2 point, float clearance)
            {
                if (index < 0 || index >= _bounds.Length || !_present[index])
                    return false;
                var margin = Mathf.Max(2f, Mathf.Abs(clearance) +
                    RegionalBusVehicleLayout.BayWidthMeters * 0.5f) + 0.1f;
                return BoundsNear(point, _bounds[index], margin);
            }

            private static Rect GeometryBounds(RegionalSite site, out bool present)
            {
                var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                var any = false;
                if (site?.Parts != null)
                    foreach (var part in site.Parts)
                    {
                        if (part == null || part.Kind == "BusBoardingPlatform")
                            continue;
                        AddBounds(part.Outline, ref min, ref max, ref any);
                    }
                if (site?.Access != null)
                    foreach (var access in site.Access)
                    {
                        if (access == null || access.Kind is not ("BusBayIn" or "BusBayOut"))
                            continue;
                        AddBounds(access.PointsXZ, ref min, ref max, ref any);
                    }
                present = any;
                return any ? Rect.MinMaxRect(min.x, min.y, max.x, max.y) : default;
            }

            private static void AddBounds(IReadOnlyList<Vector2> points, ref Vector2 min, ref Vector2 max, ref bool any)
            {
                if (points == null)
                    return;
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                    any = true;
                }
            }
        }

        private static bool BoundsNear(Vector2 point, Rect bounds, float margin)
        {
            var reach = Mathf.Abs(margin) + 0.05f;
            return point.x >= bounds.xMin - reach && point.x <= bounds.xMax + reach &&
                   point.y >= bounds.yMin - reach && point.y <= bounds.yMax + reach;
        }
    }
}
