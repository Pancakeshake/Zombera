using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    /// R71 town stamp, used with <c>cityPadHeightCut</c> off: the town keeps its natural ground. Street beds and
    /// building pads are written by <c>Apply</c>; the switch-on path is untouched.
    /// </summary>
    public static partial class CityGroundModel
    {
        /// <summary>
        ///     Scaffold for the street layout pass: the natural ground of the pad footprint levelled to
        ///     its mean. It is replaced before the lots are planned, so it only keeps the grid from
        ///     retreating off a slope the way the old flat pad kept it.
        /// </summary>
        public static void GradeLayoutPlan(LandformField field, LandformField natural, HydrologyPlan water,
            float clearanceMeters, Rect padBounds, float level, bool[] keep = null)
        {
            if (field?.WorldHeights == null || natural?.WorldHeights == null ||
                natural.WorldHeights.Length != field.WorldHeights.Length)
                return;
            if (!TryBounds(field, padBounds, out var x0, out var x1, out var z0, out var z1))
                return;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (keep != null && keep[field.Index(x, z)])
                    continue;
                var point = field.CellCenterXZ(x, z);
                field.WorldHeights[field.Index(x, z)] =
                    Mathf.Max(level, FloorAt(natural, water, point, clearanceMeters));
            }
        }

        /// <summary>
        /// Restores the post-carve ground under the town, in the finished field and in <paramref name="surface"/>.
        /// </summary>
        /// <remarks>
        /// R173: no street heights are solved here. The shared solve sat a median 9 m off hill ground and cut the
        /// blocks toward it, while <c>Apply</c> wrote the final beds near the ground; houses lost their street level.
        /// </remarks>
        public static void StampTownGround(LandformField field, LandformField natural, LandformField surface, Rect padBounds, bool[] keep = null,
            HydrologyPlan water = null)
        {
            if (field?.WorldHeights == null || natural?.WorldHeights == null || surface?.WorldHeights == null ||
                natural.WorldHeights.Length != field.WorldHeights.Length ||
                surface.WorldHeights.Length != field.WorldHeights.Length)
                return;
            var before = water != null ? (float[])surface.WorldHeights.Clone() : null;
            RestoreNatural(field, natural, padBounds, keep);
            RestoreNatural(surface, natural, padBounds, keep);
            if (before != null)
                CapBesideWater(field, surface, before, water, padBounds, keep);
        }

        /// <summary>
        /// P15 R26: a zone plan's shaped ground bridges the carved river bank (6-7 m walls over the water). Within
        /// <see cref="BankKeepMeters"/> of water the stamp may not rise above the ground it replaced; past that the
        /// allowed rise grows at <see cref="BankRiseGrade"/>. Cuts are kept.
        /// </summary>
        private static void CapBesideWater(LandformField field, LandformField surface, float[] before, HydrologyPlan water, Rect padBounds, bool[] keep)
        {
            if (!TryBounds(field, padBounds, out var x0, out var x1, out var z0, out var z1))
                return;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                var rise = Mathf.Max(field.WorldHeights[index], surface.WorldHeights[index]) - before[index];
                if (rise <= 0.05f || (keep != null && keep[index]))
                    continue;
                var reach = BankKeepMeters + rise / BankRiseGrade;
                var cap = before[index] + Mathf.Max(0f, WetDistance(water, field.CellCenterXZ(x, z), reach) - BankKeepMeters) * BankRiseGrade;
                field.WorldHeights[index] = Mathf.Min(field.WorldHeights[index], cap);
                surface.WorldHeights[index] = Mathf.Min(surface.WorldHeights[index], cap);
            }
        }

        // Distance to the nearest wet water cell centre, or reach when none is that close.
        private static float WetDistance(HydrologyPlan water, Vector2 point, float reach)
        {
            if (water?.WaterClass == null)
                return reach;
            var cell = water.CellSizeMeters;
            var r = Mathf.CeilToInt(reach / cell);
            var cx = Mathf.FloorToInt((point.x - water.OriginXZ.x) / cell);
            var cz = Mathf.FloorToInt((point.y - water.OriginXZ.y) / cell);
            var best = reach * reach;
            for (var z = Mathf.Max(0, cz - r); z <= Mathf.Min(water.Height - 1, cz + r); z++)
            for (var x = Mathf.Max(0, cx - r); x <= Mathf.Min(water.Width - 1, cx + r); x++)
            {
                var index = water.Index(x, z);
                if (water.WaterClass[index] == WorldWaterClass.None && !(water.DepthMeters != null && water.DepthMeters[index] > 0.05f))
                    continue;
                var d = new Vector2(water.OriginXZ.x + (x + 0.5f) * cell - point.x, water.OriginXZ.y + (z + 0.5f) * cell - point.y).sqrMagnitude;
                best = Mathf.Min(best, d);
            }
            return Mathf.Sqrt(best);
        }

        private const float BankKeepMeters = 30f;
        private const float BankRiseGrade = 0.25f;

        /// <summary>
        /// P15 R16: post-carve has no rail bed (the tunnels stage cuts it), so the town restore erased rail cuts and banks
        /// inside towns. Put the bed back on the pad's slope ring only: inside the plateau, ground off post-carve reads as
        /// block grading.
        /// </summary>
        public static void RestoreRailBed(LandformField field, float[] railBed, LandformField carved, Rect padBounds,
            IReadOnlyList<(Vector2 A, Vector2 B)> rail, bool[] keep = null)
        {
            if (field?.WorldHeights == null || railBed == null || railBed.Length != field.WorldHeights.Length ||
                carved?.WorldHeights == null || carved.WorldHeights.Length != railBed.Length)
                return;
            // shortcut: the plateau is padBounds inset by the default slope (every lab pad uses 180 m); read it from the pad if a profile changes it.
            var inset = CityPadCoreUtility.DefaultPlateauSlopeMeters;
            var plateau = Rect.MinMaxRect(padBounds.xMin + inset, padBounds.yMin + inset, padBounds.xMax - inset, padBounds.yMax - inset);
            var railMask = MarkRail(field, rail, RailClearanceMeters);
            for (var z = 0; z < field.Height; z++)
            for (var x = 0; x < field.Width; x++)
            {
                var index = field.Index(x, z);
                if (!railMask[index] || (keep != null && keep[index]) ||
                    Mathf.Abs(railBed[index] - carved.WorldHeights[index]) > RailKeepMaxMeters)
                    continue;
                var center = field.CellCenterXZ(x, z);
                if (padBounds.Contains(center) && !plateau.Contains(center))
                    field.WorldHeights[index] = railBed[index];
            }
        }

        /// <summary>
        /// Sets a marched street bed to the middle of the two grade-limited surfaces that touch the ground from above
        /// and from below. The forward march alone lags behind the ground after every steep stretch; the middle
        /// halves that gap and keeps the grade limit.
        /// </summary>
        private static void BalanceBed(LandformField field, List<(Vector2 Point, float Y)> sampled, float gradeLimit)
        {
            var count = sampled.Count;
            if (count < 2)
                return;
            var above = new float[count];
            var below = new float[count];
            for (var i = 0; i < count; i++)
                above[i] = below[i] = Sample(field, sampled[i].Point);
            for (var i = 1; i < count; i++)
                Reach(sampled, above, below, i, i - 1, gradeLimit);
            for (var i = count - 2; i >= 0; i--)
                Reach(sampled, above, below, i, i + 1, gradeLimit);
            for (var i = 0; i < count; i++)
                sampled[i] = (sampled[i].Point, (above[i] + below[i]) * 0.5f);
        }

        private static void Reach(List<(Vector2 Point, float Y)> sampled, float[] above, float[] below, int at, int from, float gradeLimit)
        {
            var reach = gradeLimit * Vector2.Distance(sampled[at].Point, sampled[from].Point);
            above[at] = Mathf.Max(above[at], above[from] - reach);
            below[at] = Mathf.Min(below[at], below[from] + reach);
        }

        private static void StampBed(LandformField field, LandformField natural, HydrologyPlan water,
            float clearanceMeters, Vector3 a, Vector3 b, float half, bool seal = false)
        {
            var pa = new Vector2(a.x, a.z);
            var pb = new Vector2(b.x, b.z);
            var min = Vector2.Min(pa, pb) - Vector2.one * half;
            var max = Vector2.Max(pa, pb) + Vector2.one * half;
            if (!TryBounds(field, Rect.MinMaxRect(min.x, min.y, max.x, max.y),
                    out var x0, out var x1, out var z0, out var z1))
                return;
            var delta = pb - pa;
            var length = delta.sqrMagnitude;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (IsWaterCell(water, index))
                    continue;
                var point = field.CellCenterXZ(x, z);
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - pa, delta) / length);
                if (Vector2.Distance(point, pa + delta * t) > half)
                    continue;
                var value = Mathf.Lerp(a.y, b.y, t);
                if (seal)
                {
                    field.WorldHeights[index] = value;
                    continue;
                }

                if (Mathf.Abs(value - Sample(natural, point)) > MaxRoadEarthworkMeters)
                    continue;
                field.WorldHeights[index] = Mathf.Max(value, FloorAt(natural, water, point, clearanceMeters));
            }
        }

        /// <summary>
        ///     R121: a later town's provisional grade can raise the ground over an earlier street
        ///     after its bed was solved, which reads as a buried street. Write every solved bed into
        ///     the finished field once more, skipping footprints, water and shore streets.
        /// </summary>
        public static void SealRoadBeds(LandformField field, HydrologyPlan water,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots)
        {
            if (field?.WorldHeights == null || roads == null)
                return;
            var footprint = lots == null ? new bool[field.WorldHeights.Length] : MarkFootprintCells(field, lots);
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                var profile = road?.profileY;
                if (points == null || profile == null || points.Count < 2 ||
                    profile.Count != points.Count || road.isOrganicRiverBridge || road.isShoreAccess ||
                    road.preserveWorldPath)
                    continue;
                var half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
                for (var i = 1; i < points.Count; i++)
                {
                    if (!Inside(field, points[i], footprint))
                        StampBed(field, null, water, 0f,
                            new Vector3(points[i - 1].x, profile[i - 1], points[i - 1].y),
                            new Vector3(points[i].x, profile[i], points[i].y), half, true);
                }
            }
        }

        private static bool Inside(LandformField field, Vector2 point, bool[] mask)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return mask[field.Index(x, z)];
        }

        /// <summary>P15 R9: a lot dropped after <c>Apply</c> leaves its pad behind; put the ground Apply stamped on back under it.</summary>
        public static void RestoreDroppedPads(LandformField field, LandformField ground, IReadOnlyList<CityGroundLot> lots)
        {
            if (field?.WorldHeights == null || ground?.WorldHeights == null || lots == null || lots.Count == 0 ||
                ground.WorldHeights.Length != field.WorldHeights.Length)
                return;
            var mask = MarkFootprintCells(field, lots);
            for (var i = 0; i < mask.Length; i++)
                if (mask[i])
                    field.WorldHeights[i] = ground.WorldHeights[i];
        }

        private static void RestoreNatural(LandformField field, LandformField natural, Rect padBounds, bool[] keep)
        {
            if (!TryBounds(field, padBounds, out var x0, out var x1, out var z0, out var z1))
                return;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                // An earlier town's building pad stays; this town's stamp would unlevel it.
                if (keep != null && keep[index])
                    continue;
                var value = natural.WorldHeights[index];
                if (!float.IsNaN(value) && !float.IsInfinity(value))
                    field.WorldHeights[index] = value;
            }
        }

        private static float FloorAt(LandformField natural, HydrologyPlan water, Vector2 point,
            float clearanceMeters)
        {
            var ground = Sample(natural, point);
            if (water?.WaterClass == null || water.SurfaceWorldY == null)
                return ground;
            var x = Mathf.FloorToInt((point.x - water.OriginXZ.x) / water.CellSizeMeters);
            var z = Mathf.FloorToInt((point.y - water.OriginXZ.y) / water.CellSizeMeters);
            if (x < 0 || z < 0 || x >= water.Width || z >= water.Height)
                return ground;
            var index = water.Index(x, z);
            if (water.WaterClass[index] == WorldWaterClass.None &&
                !(water.DepthMeters != null && water.DepthMeters[index] > 0.05f))
                return ground;
            return Mathf.Max(ground, water.SurfaceWorldY[index] + clearanceMeters);
        }

        private static bool TryBounds(LandformField field, Rect bounds,
            out int x0, out int x1, out int z0, out int z1)
        {
            x0 = Mathf.Clamp(Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            z0 = Mathf.Clamp(Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            x1 = Mathf.Clamp(Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            z1 = Mathf.Clamp(Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return x1 >= x0 && z1 >= z0;
        }

        private static bool Inside(Vector2 point, Vector2[] polygon)
        {
            var inside = false;
            var j = polygon.Length - 1;
            for (var i = 0; i < polygon.Length; i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                j = i;
            }

            return inside;
        }
    }
}
