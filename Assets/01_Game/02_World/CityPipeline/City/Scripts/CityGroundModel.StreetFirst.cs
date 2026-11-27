using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>
        ///     Rotated frontage lot: keep the lot's own axis and shrink the footprint until the ground
        ///     under it is dry, flatter than the slope limit, and needs no plinth over the kit's reach.
        /// </summary>
        internal static string LastStreetFirstFail;

        private static void Fail(string why)
        {
            LastStreetFirstFail ??= why;
        }

        private static bool TryChooseStreetFirstFootprint(LandformField field, LandformField natural, LandformField hill,
            LandformField ground, HydrologyPlan water, CityGroundLot lot, List<Vector2> baseFootprint,
            bool[] buildingMask, PavingGrid paving, bool stamped, out List<Vector2> chosen, out float pad, out float drop)
        {
            chosen = null;
            pad = 0f;
            drop = 0f;
            LastStreetFirstFail = null;
            if (baseFootprint.Count < 3)
                return false;
            var centre = default(Vector2);
            for (var i = 0; i < baseFootprint.Count; i++)
                centre += baseFootprint[i];
            centre /= baseFootprint.Count;
            var back = BackFromStreet(lot, centre);
            var moves = StreetBackShifts.Length * StreetSideShifts.Length;
            var side = new Vector2(back.y, -back.x);
            var front = FrontReach(lot, baseFootprint, centre, back);
            for (var t = 0; t < FootprintScales.Length * moves; t++)
            {
                var s = t / moves;
                var m = t % moves;
                // R32 (P15): a smaller piece keeps its front line; only the back shifts move it off the street
                var candidate = ScaleOutline(baseFootprint, centre, FootprintScales[s],
                    back * (StreetBackShifts[m / StreetSideShifts.Length] - front * (1f - FootprintScales[s])) + side * StreetSideShifts[m % StreetSideShifts.Length]);
                if (MinSide(candidate) < MinFootprintSideMeters)
                {
                    Fail("side");
                    continue;
                }
                if (!InsideLot(lot, candidate))
                {
                    Fail("lot");
                    continue;
                }
                if (!TryMeasure(ground, water, buildingMask, candidate, out var low, out var high, out var wet,
                        true) ||
                    wet || paving.Covers(candidate) || high - low > MaxFootDropMeters)
                {
                    Fail("wet=" + wet + " drop=" + (high - low).ToString("0.0") + " scale=" +
                         FootprintScales[s]);
                    continue;
                }
                if (!FitsHill(hill, candidate, baseFootprint))
                    continue;
                var slope = FootprintSlopePercent(natural, candidate);
                if (slope > MaxFootSlopePercent)
                {
                    Fail("slope=" + slope.ToString("0.0"));
                    continue;
                }
                TryMeasure(natural, null, null, candidate, out var naturalLow, out var naturalHigh, out _,
                    true);
                // A tested piece's pad steps cut the high side by design (the fit allows 20 m); that
                // cut is not a plinth. A plain lot still has to stay within the plinth limit.
                if (lot.TemplatePadZ < 0f && naturalHigh - naturalLow > MaxPlinthMeters)
                {
                    Fail("plinth=" + (naturalHigh - naturalLow).ToString("0.0"));
                    continue;
                }
                var candidatePad = Mathf.Min(high, naturalHigh);
                if (lot.TemplatePadZ >= 0f)
                {
                    // A stamped town anchors the piece to the ground the stamp writes; the
                    // switch-on path keeps its plan-time pad anchor byte for byte.
                    var designed = stamped
                        ? Sample(ground, centre) + lot.TemplatePadZ
                        : lot.TemplatePadBaseY + lot.TemplatePadZ;
                    candidatePad = Mathf.Min(candidatePad, designed);
                    if (naturalLow - candidatePad > MaxBuildingPadCutMeters)
                    {
                        Fail("cut=" + (naturalLow - candidatePad).ToString("0.0"));
                        continue;
                    }
                }

                if (high - candidatePad > MaxPadEarthworkMeters || candidatePad - low > MaxPadEarthworkMeters)
                {
                    Fail("earthwork");
                    continue;
                }
                chosen = candidate;
                pad = candidatePad;
                drop = high - low;
                lot.plinthMeters = naturalHigh - naturalLow;
                return true;
            }

            return false;
        }

        // R185f: the lot's front edge is the street centreline; a footprint may step back off the paving before it shrinks.
        private static readonly float[] StreetBackShifts = { 0f, 2f, 4f, 6f };
        private static readonly float[] StreetSideShifts = { 0f, -3f, 3f };

        private static Vector2 BackFromStreet(CityGroundLot lot, Vector2 centre)
        {
            if (lot.Street is not { Length: >= 2 } street || street[0] is not { Length: >= 2 } || street[1] is not { Length: >= 2 })
                return Vector2.zero;
            var a = new Vector2(street[0][0], street[0][1]);
            var along = new Vector2(street[1][0], street[1][1]) - a;
            if (along.sqrMagnitude < 1e-6f)
                return Vector2.zero;
            var normal = new Vector2(-along.y, along.x).normalized;
            return Vector2.Dot(centre - a, normal) < 0f ? -normal : normal;
        }

        private static float FrontReach(CityGroundLot lot, List<Vector2> points, Vector2 centre, Vector2 back)
        {
            var reach = 0f;
            if (lot.Centred)
                return reach;
            for (var i = 0; i < points.Count; i++)
                reach = Mathf.Max(reach, Vector2.Dot(centre - points[i], back));
            return reach;
        }

        private static List<Vector2> ScaleOutline(List<Vector2> points, Vector2 centre, float scale, Vector2 offset = default)
        {
            var result = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
                result.Add(centre + offset + (points[i] - centre) * scale);
            return result;
        }

        private static float MinSide(List<Vector2> points)
        {
            var min = points[0];
            var max = points[0];
            for (var i = 1; i < points.Count; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }

            return Mathf.Min(max.x - min.x, max.y - min.y);
        }
    }
}
