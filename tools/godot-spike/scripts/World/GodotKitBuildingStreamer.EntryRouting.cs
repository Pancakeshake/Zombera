// Where a direct run conflicts with a neighbouring lot, test both side approaches from a level corner landing.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private static readonly float[] LandingOffsets = { 0.65f, 1.4f, 2.6f, 4.2f };

        private BuildingEntryAccess FitBestEntry(int record, Vector3 threshold, Vector3 outward, float width, bool vehicle)
        {
            var straight = BuildingEntryAccess.Fit(threshold, outward, width, vehicle, _entryGround);
            var best = straight;
            float bestCost = EntryCost(record, best);
            if (bestCost < 0.01f) return best;
            CheckCornerApproaches(record, straight, width, 0f, ref best, ref bestCost);
            if (bestCost < 1f) return best;
            foreach (float offset in LandingOffsets)
                CheckCornerApproaches(record, straight, width, offset, ref best, ref bestCost);
            if (bestCost < 1f) return best;
            float available = AvailableEntryDepth(record, straight);
            var compact = BuildingEntryAccess.Fit(threshold, outward, width, vehicle, _entryGround, available);
            return EntryCost(record, compact) < bestCost ? compact : best;
        }

        private void CheckCornerApproaches(int record, BuildingEntryAccess straight, float width, float offset,
            ref BuildingEntryAccess best, ref float bestCost)
        {
            for (int turn = -1; turn <= 1; turn += 2)
            {
                var candidate = BuildingEntryAccess.Fit(straight.Threshold, straight.Out, width, straight.Vehicle,
                    _entryGround, turn: turn, extraLanding: offset);
                float cost = EntryCost(record, candidate) + 0.02f + offset * 0.02f;
                if (cost >= bestCost) continue;
                best = candidate;
                bestCost = cost;
            }
        }

        private float AvailableEntryDepth(int record, BuildingEntryAccess p)
        {
            float lo = 0.55f, hi = p.Length;
            for (int i = 0; i < 6; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (EntryAreaClear(record, p.Threshold, p.Out, p.Width, mid)) lo = mid; else hi = mid;
            }
            return lo;
        }

        private bool RouteIsClear(int record, BuildingEntryAccess plan) =>
            EntryAreaClear(record, plan.Threshold, plan.Out, plan.Width, plan.Landing)
            && EntryAreaClear(record, plan.RunStart, plan.RunOut, plan.Width, plan.Run + plan.Toe);

        private float EntryCost(int record, BuildingEntryAccess p)
        {
            float slope = MathF.Abs(p.Rise) / p.Run;
            float slopeExcess = MathF.Max(0f, slope - (p.Vehicle ? 0.21f : 0.70f));
            float cost = slopeExcess * (p.Vehicle ? 160f : 20f);
            if (!EntryAreaClear(record, p.Threshold, p.Out, p.Width, p.Landing)) cost += 5f;
            if (!EntryAreaClear(record, p.RunStart, p.RunOut, p.Width, p.Run + p.Toe)) cost += 5f;
            // A hillside can rise through an otherwise valid straight run. Prefer the side that stays above grade.
            for (int i = 1; i <= 5; i++)
            {
                var point = p.RunStart + p.RunOut * (p.Run * i / 6f);
                p.TryHeight(point.X, point.Z, out float y);
                cost += 4f * MathF.Max(0f, _entryGround(point.X, point.Z) - y - 0.035f);
            }
            return cost + EntryCrossingCost(p);
        }

        private float EntryCrossingCost(BuildingEntryAccess p)
        {
            float worst = 0f;
            for (int side = -1; side <= 1; side++)
            {
                var basePoint = p.RunStart + p.RunRight * (side * (p.Width * 0.5f - 0.04f));
                for (int i = 0; i <= 6; i++)
                {
                    var at = basePoint + p.RunOut * ((p.Run + p.Toe) * i / 6f);
                    if (!TryGetEntryAccessY(at.X, at.Z, false, out float existing)) continue;
                    if (!p.TryHeight(at.X, at.Z, out float own)) continue;
                    worst = MathF.Max(worst, MathF.Abs(existing - own));
                }
            }
            return 8f * MathF.Max(0, worst - 0.065f);
        }

        private bool EntryAreaClear(int record, Vector3 start, Vector3 heading, float width, float length)
        {
            return EntryFootprintClear(record, start, heading, width, length);
        }
    }
}
