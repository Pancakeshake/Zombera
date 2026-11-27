using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Fits landside facilities to the settled shore without moving the berth or changing the road network.
    public static partial class WorldRegionalSitePlanner
    {
        private readonly struct FerryTerminalPlot
        {
            public readonly Vector2 RoadPoint, Center, Waterward, Shelter;
            public readonly Vector2[] Walk;
            public readonly float Score, Size;
            public readonly float? Deck;

            public FerryTerminalPlot(Vector2 road, Vector2 center, Vector2 waterward, Vector2 shelter,
                Vector2[] walk, float score, float size, float? deck)
            {
                RoadPoint = road;
                Center = center;
                Waterward = waterward;
                Shelter = shelter;
                Walk = walk;
                Score = score;
                Size = size;
                Deck = deck;
            }
        }

        // Snapshot of the current site/part outlines for one synchronous terminal-planning pass.
        // RegionalSite and RegionalSitePart keep the caller-owned lists, so this lookup is rebuilt
        // from the live geometry at each terminal boundary instead of being stored on the model.
        private sealed class FerrySiteBounds
        {
            private readonly SiteBound[] _sites;

            private FerrySiteBounds(SiteBound[] sites) => _sites = sites;

            public static FerrySiteBounds Build(List<RegionalSite> sites)
            {
                var entries = new List<SiteBound>(sites.Count);
                foreach (var site in sites)
                {
                    if (site?.Parts == null)
                        continue;
                    var parts = new List<Rect>(site.Parts.Count);
                    var hasBounds = false;
                    var union = default(Rect);
                    foreach (var part in site.Parts)
                    {
                        if (!TryOutlineBounds(part?.Outline, out var partBounds))
                            continue;
                        parts.Add(partBounds);
                        if (!hasBounds)
                        {
                            union = partBounds;
                            hasBounds = true;
                            continue;
                        }
                        union = Rect.MinMaxRect(Mathf.Min(union.xMin, partBounds.xMin), Mathf.Min(union.yMin, partBounds.yMin),
                            Mathf.Max(union.xMax, partBounds.xMax), Mathf.Max(union.yMax, partBounds.yMax));
                    }
                    if (hasBounds)
                        entries.Add(new SiteBound(site.Id, union, parts.ToArray()));
                }
                return new FerrySiteBounds(entries.ToArray());
            }

            public bool Clears(Vector2 point, ulong ownId)
            {
                foreach (var entry in _sites)
                {
                    // The small extra margin keeps the skip conservative at float and boundary edges;
                    // the exact per-part bounds test below still decides every remaining candidate.
                    if (entry.Id == ownId || !BoundsTouch(entry.PartBounds, point, 2.01f))
                        continue;
                    foreach (var partBounds in entry.Parts)
                        if (BoundsTouch(partBounds, point, 2f))
                            return false;
                }
                return true;
            }

            private static bool TryOutlineBounds(IReadOnlyList<Vector2> outline, out Rect bounds)
            {
                if (outline == null || outline.Count < 3)
                {
                    bounds = default;
                    return false;
                }
                var min = outline[0];
                var max = min;
                for (var i = 1; i < outline.Count; i++)
                {
                    min = Vector2.Min(min, outline[i]);
                    max = Vector2.Max(max, outline[i]);
                }
                bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                return true;
            }

            private static bool BoundsTouch(Rect bounds, Vector2 point, float margin) =>
                point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
                point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin;

            private readonly struct SiteBound
            {
                public readonly ulong Id;
                public readonly Rect PartBounds;
                public readonly Rect[] Parts;

                public SiteBound(ulong id, Rect partBounds, Rect[] parts)
                {
                    Id = id;
                    PartBounds = partBounds;
                    Parts = parts;
                }
            }
        }

        private static void AddFerryTerminals(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (!RegionalFerryBoatLayout.TryGetDock(site, out var dock))
                    continue;
                var foot = FindFerryFootPath(site);
                var road = foot == null ? null : FindFerryAccessRoad(context.Roads, foot.RoadId);
                if (road == null)
                    continue;
                // Sites and parts hold caller-owned lists. Build the lookup from the current geometry
                // here, before planning this site. The only mutations in this loop are the terminal
                // replacements below, so the next site's lookup is rebuilt after that boundary.
                var bounds = FerrySiteBounds.Build(sites);
                if (FindFerryTerminal(in context, bounds, site, road, dock, foot.PointsXZ[0], out var plot))
                    sites[i] = BuildFerryTerminal(in context, site, road.id, plot);
                else if (BuildFootOnlyFerryTerminal(in context, bounds, site, road, dock, foot) is { } walkOnly)
                    sites[i] = walkOnly;
            }
        }

        private static bool FindFerryTerminal(in RegionalSiteContext context, FerrySiteBounds bounds,
            RegionalSite site, RoadPolyline road, RegionalFerryDock dock, Vector2 frontage, out FerryTerminalPlot best)
        {
            best = default;
            var score = float.PositiveInfinity;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                var a = road.pointsXZ[i - 1];
                var b = road.pointsXZ[i];
                var run = b - a;
                if (run.sqrMagnitude < 9f || CampDistanceToSegmentSq(frontage, a, b) > 95f * 95f)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(frontage - a, run) / run.sqrMagnitude);
                var projected = a + t * run;
                var along = run.normalized;
                var normal = SideOf(along);
                if (Vector2.Dot(normal, dock.ShoreXZ - projected) < 0f)
                    normal = -normal;
                ScanFerryRoadSegment(in context, bounds, site, road, dock, a, b, projected, normal, ref best, ref score);
                ScanFerryRoadSegment(in context, bounds, site, road, dock, a, b, projected, -normal, ref best, ref score);
            }
            return score < float.PositiveInfinity;
        }

        private static void ScanFerryRoadSegment(in RegionalSiteContext context, FerrySiteBounds bounds,
            RegionalSite site, RoadPolyline road, RegionalFerryDock dock, Vector2 a, Vector2 b, Vector2 projection,
            Vector2 normal, ref FerryTerminalPlot best, ref float score)
        {
            var along = (b - a).normalized;
            for (var step = -28; step <= 28; step++)
            {
                var front = projection + along * (step * 5f);
                if (Vector2.Dot(front - a, along) < 0f || Vector2.Dot(b - front, along) < 0f)
                    continue;
                for (var setback = 0; setback <= 3; setback++)
                {
                    var center = front + normal * (road.widthMeters * 0.5f + 7f + setback * 7f);
                    if (!TryFerryTerminalPlot(in context, bounds, site, road, dock, front, center, normal, out var candidate) ||
                        candidate.Score >= score)
                        continue;
                    best = candidate;
                    score = candidate.Score;
                }
            }
        }

        private static bool TryFerryTerminalPlot(in RegionalSiteContext context, FerrySiteBounds bounds,
            RegionalSite site, RoadPolyline road, RegionalFerryDock dock, Vector2 front, Vector2 center, Vector2 outward,
            out FerryTerminalPlot candidate)
        {
            candidate = default;
            if ((dock.ShoreXZ - center).sqrMagnitude > 200f * 200f)
                return false;
            if (TerminalPadFits(in context, bounds, site, road, center, outward, 10f, 11f, 0.20f) &&
                TerminalPathFits(in context, bounds, site, road, front, center - outward * 5.5f, 2.7f, 0.21f) &&
                FitFerryShelter(in context, bounds, site, road, dock, front, center, outward, 10f, null, out candidate))
                return true;
            if (!TryRaisedFerryParking(in context, bounds, site, road, front, center, outward, out var deck))
                return false;
            return FitFerryShelter(in context, bounds, site, road, dock, front, center, outward, 7.6f, deck, out candidate);
        }

        private static bool TryRaisedFerryParking(in RegionalSiteContext context, FerrySiteBounds bounds,
            RegionalSite site, RoadPolyline road, Vector2 front, Vector2 center, Vector2 outward, out float deck)
        {
            deck = 0f;
            if (!TerminalPadFits(in context, bounds, site, road, center, outward, 7.6f, 11f, 2f))
                return false;
            var side = SideOf(outward);
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            for (var x = -2; x <= 2; x++)
            for (var z = -2; z <= 2; z++)
            {
                var point = center + side * (x * 1.9f) + outward * (z * 2.75f);
                var y = HeightAt(in context, point);
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
            }
            deck = high + 0.14f;
            var edge = center - outward * 5.5f;
            if (deck - low > 5f)
                return false;
            return TryTerminalRamp(in context, bounds, site, road, front, edge, deck, out _);
        }

        private static bool FitFerryShelter(in RegionalSiteContext context, FerrySiteBounds bounds, RegionalSite site,
            RoadPolyline road, RegionalFerryDock dock, Vector2 front, Vector2 center, Vector2 outward,
            float size, float? deck, out FerryTerminalPlot candidate)
        {
            candidate = default;
            var side = SideOf(outward);
            var bestScore = float.PositiveInfinity;
            foreach (var offset in new[] { 8f, -8f, 12f, -12f })
            {
                var walkwaySide = side * (Mathf.Sign(offset) * (size * 0.5f));
                var start = center - outward * 2.8f + walkwaySide;
                var shelter = center + outward * 5.5f + side * offset;
                if (!TerminalPadFits(in context, bounds, site, road, shelter, outward, 4.2f, 3.4f, 0.31f))
                    continue;
                var queue = shelter + outward * 2.7f;
                var bend = center + outward * 8.2f + walkwaySide;
                if (deck.HasValue)
                {
                    start = center + outward * 5.5f;
                    bend = center + outward * 8.2f;
                    if (!CanJoinRaisedParking(in context, start, bend, deck.Value))
                        continue;
                }
                if (!TryFerryWalk(in context, bounds, site, road, dock, start, bend, queue, out var walk))
                    continue;
                var score = Vector2.Distance(queue, dock.ShoreXZ) + Mathf.Abs(offset) * 2f +
                    Vector2.Distance(front, site.Access[0].PointsXZ[0]) * 0.7f + (deck.HasValue ? 120f : 0f);
                if (score >= bestScore)
                    continue;
                bestScore = score;
                candidate = new FerryTerminalPlot(front, center, outward, shelter, walk, score, size, deck);
            }
            return bestScore < float.PositiveInfinity;
        }

        private static bool TryFerryWalk(in RegionalSiteContext context, FerrySiteBounds bounds, RegionalSite site,
            RoadPolyline road, RegionalFerryDock dock, Vector2 start, Vector2 bend, Vector2 queue, out Vector2[] walk)
        {
            walk = null;
            if (!TerminalPathFits(in context, bounds, site, road, start, bend, 1f, 0.36f) ||
                !TerminalPathFits(in context, bounds, site, road, bend, queue, 1f, 0.36f))
                return false;

            var ramp = dock.ShoreXZ - dock.WaterwardXZ * 4f;
            if (TerminalPathFits(in context, bounds, site, road, queue, ramp, 1f, 0.36f))
            {
                walk = new[] { start, bend, queue, ramp, dock.ShoreXZ };
                return true;
            }

            var original = site.Access[0].PointsXZ;
            foreach (var fraction in new[] { 0.75f, 0.55f, 0.35f })
            {
                var merge = Vector2.Lerp(original[0], ramp, fraction);
                if (!TerminalPathFits(in context, bounds, site, road, queue, merge, 1f, 0.36f))
                    continue;
                walk = new[] { start, bend, queue, merge, ramp, dock.ShoreXZ };
                return true;
            }
            return false;
        }

        private static bool TerminalPadFits(in RegionalSiteContext context, FerrySiteBounds bounds, RegionalSite site,
            RoadPolyline road, Vector2 center, Vector2 forward, float width, float length, float grade)
        {
            var side = SideOf(forward) * (width * 0.5f);
            var run = forward * (length * 0.5f);
            var height = HeightAt(in context, center);
            for (var x = -1; x <= 1; x++)
            for (var z = -1; z <= 1; z++)
            {
                var point = center + side * x + run * z;
                if (!TerminalGroundClear(in context, bounds, site, road, point, 1.4f) ||
                    !ClearsRegionalLine(point, road.pointsXZ, road.widthMeters * 0.5f + 0.55f) ||
                    Mathf.Abs(HeightAt(in context, point) - height) > grade * Vector2.Distance(point, center))
                    return false;
            }
            return true;
        }

        private static bool TerminalPathFits(in RegionalSiteContext context, FerrySiteBounds bounds, RegionalSite site,
            RoadPolyline road, Vector2 from, Vector2 to, float clearance, float grade)
        {
            var length = Vector2.Distance(from, to);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
            var previous = HeightAt(in context, from);
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(from, to, (float)i / steps);
                var height = HeightAt(in context, point);
                if (!TerminalGroundClear(in context, bounds, site, road, point, clearance) ||
                    Mathf.Abs(height - previous) > grade * length / steps)
                    return false;
                previous = height;
            }
            return true;
        }

        private static bool TerminalGroundClear(in RegionalSiteContext context, FerrySiteBounds bounds, RegionalSite own,
            RoadPolyline road, Vector2 point, float clearance)
        {
            if (!IsDry(in context, point, clearance) || !ClearsForeignShoreRoutes(in context, road, point, clearance))
                return false;
            return bounds.Clears(point, own.Id);
        }

        private static RegionalSite BuildFootOnlyFerryTerminal(in RegionalSiteContext context,
            FerrySiteBounds bounds, RegionalSite site, RoadPolyline road, RegionalFerryDock dock, RegionalAccess foot)
        {
            var roadEntry = foot.PointsXZ[0];
            var shore = dock.ShoreXZ;
            var forward = dock.WaterwardXZ;
            var side = SideOf(forward);
            var path = new[] { roadEntry, shore - forward * 4f, shore };
            foreach (var along in new[] { 3f, 8f, 15f, 24f, 36f })
            foreach (var offset in new[] { -4f, 4f, -6f, 6f, -9f, 9f })
            {
                var branch = shore - forward * along;
                var pad = branch + side * offset;
                if (!TerminalPadFits(in context, bounds, site, road, pad, forward, 4.2f, 3.4f, 0.38f) ||
                    !TerminalPathFits(in context, bounds, site, road, branch, pad, 1f, 0.42f))
                    continue;
                var parts = new List<RegionalSitePart>(site.Parts)
                {
                    new("FerryShelter", "Covered waiting shelter", GroundOutline(pad, forward, 4.2f, 3.4f))
                };
                var access = new List<RegionalAccess>(site.Access)
                {
                    new("FerryTerminalWalk", road.id, path),
                    new("FerryShelterWalk", road.id, new[] { branch, pad })
                };
                return new RegionalSite(site.Id, site.Kind, site.CenterXZ, site.Outline,
                    parts.AsReadOnly(), access.AsReadOnly());
            }
            return null;
        }
        private static RegionalSite BuildFerryTerminal(in RegionalSiteContext context, RegionalSite site, int roadId, FerryTerminalPlot plot)
        {
            var parts = new List<RegionalSitePart>(site.Parts)
            {
                new("FerryParking", "Terminal parking and maneuvering aisle", GroundOutline(plot.Center, plot.Waterward, plot.Size, 11f), plot.Deck),
                new("FerryShelter", "Covered waiting shelter", GroundOutline(plot.Shelter, plot.Waterward, 4.2f, 3.4f))
            };
            var side = SideOf(plot.Waterward);
            var bays = plot.Deck.HasValue ? 2 : 3;
            for (var i = 0; i < bays; i++)
            {
                var center = plot.Center + side * ((i - (bays - 1) * 0.5f) * 2.9f) + plot.Waterward * 2.9f;
                parts.Add(new RegionalSitePart("FerryParkingBay", $"Parking bay {i + 1}",
                    GroundOutline(center, plot.Waterward, 2.7f, 5f), plot.Deck));
            }

            var access = new List<RegionalAccess>(site.Access)
            {
                BuildTerminalDrive(in context, roadId, plot),
                new("FerryTerminalWalk", roadId, plot.Walk, WalkElevation(in context, plot)),
                new("FerryShelterWalk", roadId, new[] { plot.Shelter + plot.Waterward * 2.7f,
                    plot.Shelter + plot.Waterward * 0.8f })
            };
            return new RegionalSite(site.Id, site.Kind, site.CenterXZ, site.Outline, parts.AsReadOnly(), access.AsReadOnly());
        }
    }
}
