using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Keeps city buildings, planting and fences out of the completed bus-stop geometry.
    internal sealed class RegionalBusReservations
    {
        private readonly List<Rect> _footprints = new();

        public static RegionalBusReservations Create(IReadOnlyList<RegionalSite> sites)
        {
            if (sites == null)
                return null;
            var reservations = new RegionalBusReservations();
            foreach (var site in sites)
                if (RegionalBusVehicleLayout.IsBusStop(site.Kind) && RegionalBusVehicleLayout.TryGetBay(site, out _))
                    reservations.Add(site);
            return reservations._footprints.Count > 0 ? reservations : null;
        }

        private void Add(RegionalSite site)
        {
            foreach (var part in site.Parts)
                AddOutline(part.Outline);
            foreach (var access in site.Access)
                AddAccess(access);
        }

        private void AddOutline(IReadOnlyList<Vector2> outline)
        {
            if (outline == null || outline.Count < 3)
                return;
            var minimum = outline[0];
            var maximum = outline[0];
            foreach (var point in outline)
            {
                minimum = Vector2.Min(minimum, point);
                maximum = Vector2.Max(maximum, point);
            }
            AddBounds(minimum, maximum, 0.5f);
        }

        private void AddAccess(RegionalAccess access)
        {
            var clearance = access.Kind switch
            {
                "BusBayIn" or "BusBayOut" => RegionalBusVehicleLayout.BayWidthMeters * 0.5f + 0.5f,
                "BusStopWalk" or "FootConnector" => 1.25f,
                _ => 0f
            };
            if (clearance <= 0f)
                return;
            var points = access.PointsXZ;
            for (var i = 1; i < points.Count; i++)
                AddBounds(Vector2.Min(points[i - 1], points[i]), Vector2.Max(points[i - 1], points[i]), clearance);
        }

        private void AddBounds(Vector2 minimum, Vector2 maximum, float margin) =>
            _footprints.Add(Rect.MinMaxRect(minimum.x - margin, minimum.y - margin,
                maximum.x + margin, maximum.y + margin));

        public bool Intersects(Rect area)
        {
            foreach (var footprint in _footprints)
                if (footprint.Overlaps(area))
                    return true;
            return false;
        }

        public bool Contains(Vector2 point, float margin) =>
            Intersects(Rect.MinMaxRect(point.x - margin, point.y - margin, point.x + margin, point.y + margin));
    }
}
