using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Ring-free road faces and junctions share the same street geometry.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const int OrganicStreetIdBase = 20000;
        private const int CurrentOrganicStreetIdBase = 94000;
        private const float OrganicOuterRow = 0.78f;

        internal static bool IsOrganicStreet(RoadPolyline road) =>
            road != null && road.roadClass == RoadClass.Local &&
            road.id % 100000 >= OrganicStreetIdBase;

        internal static bool IsCurrentOrganicStreet(RoadPolyline road) =>
            IsOrganicStreet(road) && road.id % 100000 >= CurrentOrganicStreetIdBase;

        internal sealed class OrganicStreetBlock
        {
            public OrganicStreetBlock(int gridX, int gridZ, List<Vector2> outline)
            {
                GridX = gridX;
                GridZ = gridZ;
                Outline = outline;
            }

            public int GridX { get; }
            public int GridZ { get; }
            public List<Vector2> Outline { get; }
            public List<(Vector2 Start, Vector2 End)> ExteriorEdges { get; } = new();
            public List<(Vector2 Start, Vector2 End)> OpenEdges { get; } = new();
            public bool IsResidentialFrontage { get; set; }
            public bool IsHarborFrontage { get; set; }
        }

        internal sealed class OrganicStreetLayout
        {
            public List<OrganicStreetBlock> Blocks { get; } = new();
            public List<(Vector2 Start, Vector2 End)> Streets { get; } = new();
            public List<RoadPolyline> DetailStreets { get; } = new();
            public HydrologyPlan Coast { get; set; }

            // WB-FIX 46: ids are assigned before the grade pass so a removed road keeps its id for
            // the report while no longer being emitted.
            public List<int> StreetIds { get; } = new();
            public List<int> GradeDroppedRoads { get; } = new();
            public List<int> GradeKeptForAccessRoads { get; } = new();
            public List<int> GradeLaneRoads { get; } = new();
            public int GradeLaneCandidates { get; set; }
            public int GradeLaneOverCap { get; set; }
            public float GradeLaneRejectedMaxPercent { get; set; }
            public List<(Vector2 A, Vector2 B)> GradeDroppedSegments { get; } = new();
            public int LostFrontageCases { get; set; }
            public int RefacedCases { get; set; }
        }

        private readonly struct OrganicRow
        {
            public OrganicRow(float z, float west, float main, float east, float westAngle, float eastAngle)
            {
                Z = z;
                West = west;
                Main = main;
                East = east;
                WestAngle = westAngle;
                EastAngle = eastAngle;
            }

            public float Z { get; }
            public float West { get; }
            public float Main { get; }
            public float East { get; }
            private float WestAngle { get; }
            private float EastAngle { get; }

            public Vector2 Point(float x) =>
                new(x, Z + (x - Main) * (x < Main ? WestAngle : EastAngle));
        }

        internal static OrganicStreetLayout BuildOrganicStreetLayout(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings,
            InlandWaterFootprintPlan water = null, bool shoreBend = true, bool repairNetwork = true,
            System.Func<Vector2, float> sampleTerrain = null)
        {
            if (!layout.UseOrganicStreetLayout || !layout.generateStreetGrid)
                return null;

            var reach = ResolveOrganicReach(layout, resolved);
            var width = ResolveUnifiedCityRoadWidthMeters(settings);
            var spacing = layout.randomizeBlockSpacing
                ? (layout.blockSpacingMinMeters + layout.blockSpacingMaxMeters) * 0.5f
                : layout.streetSpacingMeters;
            var clearance = Mathf.Max(28f, width * 2.8f);
            spacing = Mathf.Max(clearance * 2f, spacing);
            var halfRows = Mathf.Clamp(Mathf.RoundToInt(reach.y * OrganicOuterRow / spacing), 1, 16);
            var squares = PickSquareNeighborhoods(resolved.Seed, halfRows);
            var rows = BuildOrganicRows(layout, resolved, reach, halfRows, squares);
            var streetLayout = new OrganicStreetLayout();
            var rowKnots = new SortedSet<float>[rows.Length];
            for (var i = 0; i < rowKnots.Length; i++)
                rowKnots[i] = new SortedSet<float>();

            var plan = new OrganicNeighborhoodPlan(streetLayout, rows, rowKnots, spacing, squares, layout.centerXZ.x);
            var rng = CreateDerivedRng(resolved.Seed, 857);
            AddOrganicNeighborhood(plan, west: true, rng, layout.centerXZ.x);
            AddOrganicNeighborhood(plan, west: false, rng, layout.centerXZ.x);

            for (var row = 1; row < rows.Length; row++)
                streetLayout.Streets.Add((rows[row - 1].Point(rows[row - 1].Main), rows[row].Point(rows[row].Main)));

            AddOrganicRowStreets(plan);
            AddOrganicApproaches(streetLayout, layout, resolved, rows);
            AddOrganicCollectors(plan, resolved, width);
            AddOrganicOutlyingStreets(streetLayout, layout, resolved, width);
            AddOrganicCulDeSacs(streetLayout, layout, resolved, width);
            AddOrganicResidentialFrontages(streetLayout, layout, resolved, width,
                Zombera.World.City.CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings), rows);
            if (water != null)
            {
                ApplyOrganicRiverfront(streetLayout, layout, resolved, settings, water);
                ApplyOrganicCoast(streetLayout, layout, resolved, settings, water);
            }
            if (repairNetwork)
            {
                SplitLargeOrganicBlocks(streetLayout, width);
                JoinOrganicStreetNetwork(streetLayout, width);
                FinishOrganicStreetNetwork(streetLayout, layout, resolved, water, width);
            }

            // WB-FIX 17 (B2): cap every street to the design/hard grade inside the cut/fill
            // envelope, after the join repair so a dropped street cannot be reconnected.
            if (settings?.StreetCapOn == true && sampleTerrain != null)
                ApplyStreetGradeDrops(streetLayout, width, settings, sampleTerrain);
            return streetLayout;
        }

        private static Vector2 ResolveOrganicReach(CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved)
        {
            return new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters) * layout.arterialRingRadiusNormalized;
        }

        private static float ResolveOrganicMainX(float z, Vector2 reach, int seed)
        {
            var rng = CreateDerivedRng(seed, 811);
            var direction = (MixSeed(seed, 811) & 4) == 0 ? -1f : 1f;
            var slope = 0.36f + (float)rng.NextDouble() * 0.22f;
            var bend = ((float)rng.NextDouble() - 0.5f) * 0.24f;
            var meander = ((float)rng.NextDouble() - 0.5f) * 0.38f;
            var width = Mathf.Min(reach.x, reach.y * 1.8f);
            var interior = 1f - z * z / (OrganicOuterRow * OrganicOuterRow);
            return width * (direction * slope * z + bend * (1f - z * z) + meander * z * interior);
        }

        private static float ResolveOrganicRowZ(int index, int halfRows, System.Random rng, bool squareRow)
        {
            var isInterior = index != 0 && Mathf.Abs(index) != halfRows;
            var variation = isInterior ? ((float)rng.NextDouble() - 0.5f) * 0.26f : 0f;
            return (index + (squareRow ? 0f : variation)) * OrganicOuterRow / halfRows;
        }

        private static OrganicRow[] BuildOrganicRows(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, Vector2 reach, int halfRows,
            (int First, int Last)[] squares)
        {
            var rng = CreateDerivedRng(resolved.Seed, 829);
            var rows = new OrganicRow[halfRows * 2 + 1];
            var skew = ((float)rng.NextDouble() - 0.5f) * 0.42f;
            var angleScale = Mathf.Min(0.23f, reach.y / reach.x * 0.16f);
            var westAngle = SampleNeighborhoodAngle(rng, angleScale);
            var eastAngle = SampleNeighborhoodAngle(rng, angleScale);
            var transitionSlope = reach.y * OrganicOuterRow / halfRows * 0.28f / (reach.x * 1.8f);
            var westLobe = Mathf.Lerp(-0.18f, 0.18f, (float)rng.NextDouble());
            var eastLobe = Mathf.Lerp(-0.18f, 0.18f, (float)rng.NextDouble());
            for (var i = -halfRows; i <= halfRows; i++)
            {
                var row = i + halfRows;
                var westSquare = IsSquareRow(squares[0], row);
                var eastSquare = IsSquareRow(squares[1], row);
                var normalized = ResolveOrganicRowZ(i, halfRows, rng, westSquare || eastSquare);
                var west = SampleNeighborhoodReach(rng, normalized, westLobe);
                var east = SampleNeighborhoodReach(rng, normalized, eastLobe);
                var main = ResolveOrganicMainX(normalized, reach, resolved.Seed);
                rows[i + halfRows] = new OrganicRow(
                    layout.centerXZ.y + normalized * reach.y,
                    layout.centerXZ.x + Mathf.Min(-(west - skew * normalized) * reach.x, main - reach.x * 0.14f),
                    layout.centerXZ.x + main,
                    layout.centerXZ.x + Mathf.Max((east + skew * normalized) * reach.x, main + reach.x * 0.14f),
                    ResolveSquareTransitionSlope(westAngle * (i / (float)halfRows), squares[0], row, transitionSlope),
                    ResolveSquareTransitionSlope(eastAngle * (i / (float)halfRows), squares[1], row, transitionSlope));
            }

            return rows;
        }

        private static float ResolveSquareTransitionSlope(float slope, (int First, int Last) square,
            int row, float maxStep)
        {
            if (square.First < 0)
                return slope;

            var distance = Mathf.Max(Mathf.Max(square.First - row, row - square.Last), 0);
            var limit = distance * maxStep;
            return Mathf.Clamp(slope, -limit, limit);
        }

        private static float SampleNeighborhoodReach(System.Random rng, float z, float lobe) =>
            0.90f - Mathf.Abs(z) * 0.28f - (float)rng.NextDouble() * 0.12f + lobe * z;

        private static float SampleNeighborhoodAngle(System.Random rng, float scale) =>
            (rng.Next(2) == 0 ? -1f : 1f) * scale * (0.45f + (float)rng.NextDouble() * 0.55f);

        private static void AddOrganicLocalCuts(
            List<(float Bottom, float Top)> cuts, float left, float right, float spacing,
            (float Origin, float Drift) placement, System.Random rng)
        {
            var first = Mathf.Ceil((left - placement.Origin) / spacing + 0.48f);
            var last = Mathf.Floor((right - placement.Origin) / spacing - 0.48f);
            var skipped = last - first >= 2f && rng.NextDouble() < 0.36
                ? rng.Next(1, (int)(last - first))
                : -1;
            for (var i = 0; i < 32; i++)
            {
                var grid = placement.Origin + (first + i) * spacing;
                if (grid > right - spacing * 0.48f)
                    break;
                if (i == skipped)
                    continue;

                var x = Mathf.Clamp(grid + ((float)rng.NextDouble() - 0.5f) * spacing * 0.24f,
                    left + spacing * 0.48f, right - spacing * 0.48f);
                cuts.Add((x - placement.Drift, x + placement.Drift));
            }
        }

        private static void AddOrganicApproaches(
            OrganicStreetLayout streets, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, OrganicRow[] rows)
        {
            var middle = rows[rows.Length / 2];
            AddApproach(new Vector2(middle.West, middle.Z), Vector2.left);
            AddApproach(new Vector2(middle.East, middle.Z), Vector2.right);
            AddApproach(new Vector2(rows[0].Main, rows[0].Z), Vector2.down);
            AddApproach(new Vector2(rows[^1].Main, rows[^1].Z), Vector2.up);

            void AddApproach(Vector2 start, Vector2 outward)
            {
                if (TryResolveOrganicHighwayAnchor(layout, resolved, layout.centerXZ + outward, out var anchor, out _))
                    streets.Streets.Add((start, anchor));
            }
        }

        public static bool TryResolveOrganicHighwayAnchor(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, Vector2 toward,
            out Vector2 anchor, out Vector2 outward)
        {
            anchor = outward = default;
            if (!layout.UseOrganicStreetLayout || !layout.generateStreetGrid)
                return false;

            var reach = ResolveOrganicReach(layout, resolved);
            var direction = toward - layout.centerXZ;
            if (Mathf.Abs(direction.x) >= Mathf.Abs(direction.y))
            {
                outward = direction.x < 0f ? Vector2.left : Vector2.right;
                anchor = layout.centerXZ + outward * reach.x;
                return true;
            }

            var sign = direction.y < 0f ? -1f : 1f;
            var x = layout.centerXZ.x + ResolveOrganicMainX(sign * OrganicOuterRow, reach, resolved.Seed);
            outward = new Vector2(0f, sign);
            anchor = new Vector2(x, layout.centerXZ.y + sign * reach.y);
            return true;
        }

        private static void EmitOrganicStreets(
            RoadNetworkRuntime network, OrganicStreetLayout layout, RoadNetworkSettings settings)
        {
            var width = ResolveUnifiedCityRoadWidthMeters(settings);
            var id = CurrentOrganicStreetIdBase;
            var kept = new HashSet<int>(layout.GradeKeptForAccessRoads);
            var preassigned = layout.StreetIds.Count == layout.Streets.Count;
            for (var i = 0; i < layout.Streets.Count; i++)
            {
                var street = layout.Streets[i];
                var roadId = preassigned ? layout.StreetIds[i] : id++;
                // A repair can leave a street whose endpoints coincide; a zero-length road has
                // nothing to grade or draw and must never reach the profile solver.
                if ((street.End - street.Start).sqrMagnitude < 1e-4f)
                    continue;
                AddAxisAlignedSegment(network, roadId, RoadClass.Local, width, street.Start, street.End);
                if (kept.Contains(roadId) && network.Roads.Count > 0)
                    network.Roads[^1].isGradeKeptForAccess = true;
            }
            foreach (var road in layout.DetailStreets)
            {
                if (road.id == 0) road.id = id++;
                if (road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                var usable = false;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if ((road.pointsXZ[i] - road.pointsXZ[i - 1]).sqrMagnitude > 1e-4f)
                        usable = true;
                if (usable)
                    network.AddRoad(road);
            }
        }
    }
}
