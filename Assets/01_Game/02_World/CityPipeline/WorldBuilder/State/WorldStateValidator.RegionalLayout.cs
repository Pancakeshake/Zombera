using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    public static partial class WorldStateValidator
    {
        private static void ValidateRegionalLayout(RegionalLayoutState layout, WorldValidationReport report)
        {
            const string path = "$.regionalLayout";
            if (layout == null)
                return;
            if (layout.roads == null || layout.sites == null || layout.parts == null || layout.dryJunctions == null)
            {
                Add(report, GeometryInvalid, default, path, "Regional layout is missing a required collection.");
                return;
            }

            var roads = new HashSet<int>();
            foreach (var road in layout.roads)
            {
                if (road == null || road.pointsXZ is not { Count: >= 2 } ||
                    !IsFinite(road.widthMeters) || road.widthMeters < 0f || !ValidRegionalPoints(road.pointsXZ))
                {
                    Add(report, GeometryInvalid, default, path + ".roads", "Invalid regional road geometry.");
                    return;
                }
                roads.Add(road.id);
            }

            var sites = new HashSet<string>(StringComparer.Ordinal);
            foreach (var site in layout.sites)
                if (!ValidateRegionalSite(site, roads, sites, report))
                    return;

            if (!ValidRegionalPoints(layout.dryJunctions))
                Add(report, GeometryInvalid, default, path + ".dryJunctions", "Invalid regional junction.");
            ValidateRegionalRailServices(layout, report);
            foreach (var part in layout.parts)
                if (!ValidateRegionalPart(part, sites, report))
                    return;
        }

        private static bool ValidateRegionalSite(RegionalLayoutSite site, HashSet<int> roads, HashSet<string> sites,
            WorldValidationReport report)
        {
            const string path = "$.regionalLayout.sites";
            if (site == null || !ValidRegionalId(site.id) || !sites.Add(site.id) ||
                !Enum.IsDefined(typeof(RegionalSiteKind), site.kind) || !IsFinite(site.center.x) ||
                !IsFinite(site.center.y) || site.outline is not { Length: >= 3 } ||
                !ValidRegionalPoints(site.outline) || site.access == null)
            {
                Add(report, GeometryInvalid, default, path, "Invalid or duplicate regional site.");
                return false;
            }

            foreach (var access in site.access)
            {
                if (access == null || string.IsNullOrEmpty(access.kind) || !roads.Contains(access.roadId) ||
                    access.points is not { Length: >= 2 } || !ValidRegionalPoints(access.points))
                {
                    Add(report, GeometryInvalid, default, path + ".access", "Invalid regional access route.");
                    return false;
                }
            }
            return true;
        }

        private static bool ValidateRegionalPart(RegionalLayoutPart part, HashSet<string> sites,
            WorldValidationReport report)
        {
            const string path = "$.regionalLayout.parts";
            if (part == null || !sites.Contains(part.siteId) || string.IsNullOrEmpty(part.kind) ||
                part.vertices is not { Length: >= 3 } || part.triangles is not { Length: >= 3 } ||
                part.triangles.Length % 3 != 0)
            {
                Add(report, GeometryInvalid, default, path, "Invalid regional site mesh.");
                return false;
            }
            foreach (var vertex in part.vertices)
                RequireFinite(vertex, path, default, report);
            foreach (var index in part.triangles)
            {
                if ((uint)index < (uint)part.vertices.Length)
                    continue;
                Add(report, GeometryInvalid, default, path, "A regional mesh triangle references a missing vertex.");
                return false;
            }
            return true;
        }

        private static bool ValidRegionalId(string id) =>
            id is { Length: 16 } && ulong.TryParse(id, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var value) && value != 0;

        private static bool ValidRegionalPoints(IReadOnlyList<Vector2> points)
        {
            foreach (var point in points)
                if (!IsFinite(point.x) || !IsFinite(point.y))
                    return false;
            return true;
        }
    }
}
