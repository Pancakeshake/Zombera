// CityGroundModel.Drape: after the last ground write, exported street profiles follow the ground the map publishes.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        // R28f: the stamped street floor (CityGroundModel 0.115); at 0.18 the viewer's streetGrade share (segments
        // over 12%) rose from 0 to 31%.
        private const float DrapeGrade = 0.115f;
        private const float DrapeToleranceMeters = 1f;
        // Gates fail a span more than 2 m under the ground.
        private const float DrapeClearMeters = 1.8f;
        private const float DrapeSampleMeters = 5f;

        /// <summary>R28 (P15): a street vertex more than a metre off the finished ground moves onto it, and the
        /// profile is then held to <see cref="DrapeGrade" /> so the drape makes no stairs. Water cells and
        /// river bridges keep their bed.</summary>
        public static void DrapeRoadProfiles(LandformField field, HydrologyPlan water, IReadOnlyList<RoadPolyline> roads)
        {
            if (field?.WorldHeights == null || roads == null)
                return;
            foreach (var road in roads)
                DrapeRoad(field, water, road);
        }

        private static void DrapeRoad(LandformField field, HydrologyPlan water, RoadPolyline road)
        {
            var points = road?.pointsXZ;
            var profile = road?.profileY;
            if (points == null || profile == null || profile.Count != points.Count || road.isOrganicRiverBridge)
                return;
            for (var i = 0; i < points.Count; i++)
            {
                // The map is read bilinearly between cell centres; the containing cell is up to a terrace step off.
                var ground = LandformFieldSampling.SampleBilinear(field, points[i].x, points[i].y);
                if (!IsWaterCell(water, Index(field, points[i])) && Mathf.Abs(profile[i] - ground) > DrapeToleranceMeters)
                    profile[i] = ground;
            }

            ClearChords(field, points, profile);
            RaiseToGrade(points, profile);
        }

        // R28b: a straight span between draped vertices dips under a ground bump (gateBuried reads every 5 m),
        // so both ends lift until the span is at most a metre under the ground.
        private static void ClearChords(LandformField field, IReadOnlyList<Vector2> points, List<float> profile)
        {
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var steps = Mathf.Max(1, (int)(Vector2.Distance(points[i], points[i + 1]) / DrapeSampleMeters));
                var lift = 0f;
                for (var k = 0; k <= steps; k++)
                {
                    var t = (float)k / steps;
                    var p = Vector2.Lerp(points[i], points[i + 1], t);
                    var chord = Mathf.Lerp(profile[i], profile[i + 1], t);
                    // R28g: cell-centre read only, as checkcore and (after P21) layout-gates read the ground.
                    lift = Mathf.Max(lift, LandformFieldSampling.SampleBilinear(field, p.x, p.y) - chord - DrapeClearMeters);
                }

                profile[i] += lift;
                profile[i + 1] += lift;
            }
        }

        // R28b: raise-only grade hold, forward then back. R28's forward clamp held climbs under the ground
        // (gateBuried x6); raising keeps every vertex on or over the ground.
        private static void RaiseToGrade(IReadOnlyList<Vector2> points, List<float> profile)
        {
            for (var i = 1; i < points.Count; i++)
                profile[i] = Mathf.Max(profile[i], profile[i - 1] - DrapeGrade * Vector2.Distance(points[i - 1], points[i]));
            for (var i = points.Count - 2; i >= 0; i--)
                profile[i] = Mathf.Max(profile[i], profile[i + 1] - DrapeGrade * Vector2.Distance(points[i + 1], points[i]));
        }
    }
}
