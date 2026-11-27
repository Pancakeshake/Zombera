using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Reserves space for major coastal hubs before placing the rural network.
    public sealed partial class WorldSitePlanner
    {
        private static readonly float[] PrimaryCityScales = { 0.48f, 0.43f, 0.36f, 0.32f };
        private static readonly float[] SecondaryCityScales = { 0.4f, 0.36f, 0.32f };

        private void PlaceHierarchyType(in PlaceSitesByHierarchyArgs args, CitySiteType type, int displayIndex, int slot)
        {
            if (args.CoastDistanceAt != null)
            {
                if (type is CitySiteType.City or CitySiteType.Metropolis)
                    PlacePreferredCity(args, type, displayIndex, slot);
                else
                    PlaceRuralSite(args, type, displayIndex, slot);
                return;
            }
            if (slot >= args.OrderedTypes.Count - args.AdditionalCityCount)
                FitAdditionalCity(args, displayIndex, slot);
            else
                PlaceHierarchySlot(args, type, displayIndex, slot, 1f);
        }

        private void PlaceRuralSite(in PlaceSitesByHierarchyArgs args, CitySiteType type, int displayIndex, int slot)
        {
            var placement = CreateHierarchyPlacement(args, type, displayIndex, slot, 1f);
            PlaceSites(placement);
            if (args.Sites.Count == placement.Target)
                return;

            var compact = CreateHierarchyPlacement(args, type, displayIndex, slot, 0.8f);
            var inset = Vector2.one * compact.Clearance;
            var span = compact.Bounds.size - inset * 2f;
            if (span.x <= 0f || span.y <= 0f)
                return;

            var minimum = compact.Bounds.min + inset;
            if (TryCompactCityStream(compact, minimum, span, compact.LocalRng))
                return;
            TryScanSiteGrid(compact, minimum, span, 48);
        }

        private static int OrderCoastalCitySlot(in PlaceSitesByHierarchyArgs args, int slot)
        {
            if (args.CoastDistanceAt == null || slot < args.PrimaryCityCount)
                return slot;

            var index = slot - args.PrimaryCityCount;
            return index < args.AdditionalCityCount
                ? args.OrderedTypes.Count - args.AdditionalCityCount + index
                : slot - args.AdditionalCityCount;
        }

        private void PlacePreferredCity(in PlaceSitesByHierarchyArgs args, CitySiteType type, int displayIndex, int slot)
        {
            var corner = slot < Mathf.Min(4, args.PrimaryCityCount)
                ? (slot + (int)((uint)args.Seed % 4)) % 4
                : -1;
            if (TryPreferredCityScales(args, type, displayIndex, slot, corner, coastal: true))
                return;

            if (corner >= 0 && TryPreferredCityScales(args, type, displayIndex, slot, corner, coastal: false))
                return;

            if (corner >= 0 && TryPreferredCityScales(args, type, displayIndex, slot, -1, coastal: true))
                return;

            TryPreferredCityScales(args, type, displayIndex, slot, -1, coastal: false);
        }

        private bool TryPreferredCityScales(in PlaceSitesByHierarchyArgs args, CitySiteType type, int displayIndex,
            int slot, int corner, bool coastal)
        {
            var scales = slot < args.PrimaryCityCount ? PrimaryCityScales : SecondaryCityScales;
            foreach (var scale in scales)
            {
                var placement = CreateHierarchyPlacement(args, type, displayIndex, slot, scale);
                var candidates = BuildCityCandidates(placement, args.CoastDistanceAt, corner, coastal);
                if (TryRankedCityCandidates(placement, candidates))
                    return true;
            }
            return false;
        }

        private bool TryRankedCityCandidates(in PlaceSitesArgs placement, List<(Vector2 Center, float Score)> candidates)
        {
            foreach (var candidate in candidates)
                if (TryPlaceSite(placement, candidate.Center, recordRejection: false))
                    return true;
            return false;
        }

        private static List<(Vector2 Center, float Score)> BuildCityCandidates(in PlaceSitesArgs args,
            System.Func<Vector2, float> coastDistanceAt, int corner, bool coastal)
        {
            var candidates = new List<(Vector2 Center, float Score)>();
            var bounds = args.Bounds;
            var clearance = Vector2.one * args.Clearance;
            var min = bounds.min + clearance;
            var max = bounds.max - clearance;
            var anchor = bounds.center;
            if (corner >= 0)
                LimitToCorner(bounds, corner, ref min, ref max, out anchor);
            if (max.x <= min.x || max.y <= min.y)
                return candidates;

            var stepCount = corner >= 0 ? 16 : 32;
            var coastWeight = corner >= 0 ? 1.25f : 3f;
            var span = max - min;
            for (var index = 0; index < stepCount * stepCount; index++)
            {
                var cell = new Vector2(index % stepCount + args.LocalRng.NextFloat01(),
                    index / stepCount + args.LocalRng.NextFloat01()) / stepCount;
                var point = min + Vector2.Scale(span, cell);
                if (TryScoreCity(args, point, anchor, coastDistanceAt, coastal, coastWeight, out var score))
                    candidates.Add((point, score));
            }
            candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
            return candidates;
        }

        private static bool TryScoreCity(in PlaceSitesArgs args, Vector2 point, Vector2 anchor,
            System.Func<Vector2, float> coastDistanceAt, bool coastal, float coastWeight, out float score)
        {
            score = (point - anchor).magnitude;
            if (SiteSpacingBlocked(args, point))
                return false;

            var distance = coastDistanceAt(point);
            if (distance <= 0f)
                return false;
            if (!coastal)
                return true;

            // Allow for Manhattan shore distance and leave room for a dry city core.
            var radius = args.FootprintRadius;
            if (distance < radius * 0.55f || distance > radius * 1.3f + 180f)
                return false;
            score += Mathf.Abs(distance - radius) * coastWeight;
            return true;
        }

        private static void LimitToCorner(Rect bounds, int corner, ref Vector2 min, ref Vector2 max, out Vector2 anchor)
        {
            var east = corner % 2 == 1;
            var north = corner >= 2;
            var center = bounds.center;
            anchor = new Vector2(east ? bounds.xMax : bounds.xMin, north ? bounds.yMax : bounds.yMin);
            if (east)
                min.x = Mathf.Max(min.x, center.x);
            else
                max.x = Mathf.Min(max.x, center.x);
            if (north)
                min.y = Mathf.Max(min.y, center.y);
            else
                max.y = Mathf.Min(max.y, center.y);
        }
    }
}
