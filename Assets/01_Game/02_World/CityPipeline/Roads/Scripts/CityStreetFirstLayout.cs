using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Street-first city layout: the buildable ground is measured first, arterials and local
    ///     streets are laid on it, blocks are the planar faces between those streets, and lots are
    ///     cut later from each face. A street therefore never crosses a lot: every lot edge is a
    ///     face edge, and every face edge is a street or a face boundary.
    /// </summary>
    public static partial class CityStreetFirstLayout
    {
        public sealed class Result
        {
            public List<RoadPolyline> Roads { get; } = new();
            public List<CityNamedArea> Blocks { get; } = new();
            /// <summary>Town suburb pieces placed this run, for the review and the report.</summary>
            public List<TownTemplatePlacement> TemplatePlacements { get; } = new();
            /// <summary>Suburb pieces a candidate site could not take, and why.</summary>
            public List<TownTemplateDrop> TemplateDrops { get; } = new();
            /// <summary>Retaining walls of the placed pieces, heights fitted to the real ground.</summary>
            public List<TownLayoutWall> Walls { get; } = new();
            /// <summary>Suburb districts: one shared quarter-turn of the town module each.</summary>
            public List<TownTemplateDistrict> TownDistricts { get; } = new();
            /// <summary>Candidate sites by smoothed slope band: flat, gentle, rolling, hillside.</summary>
            public int[] CandidateBands { get; } = new int[4];
            /// <summary>Bearing of the row axis: the contour on steep ground, the shore near water.</summary>
            public float GridAngle { get; set; }
            /// <summary>Cosine of the angle between row and cross axes; 1 on a square grid.</summary>
            public float ShearCosine { get; set; } = 1f;
        }

        private const float CellMeters = 8f;
        private const float BridgeMaxMeters = 170f;
        private const float DanglingSnapMeters = 300f;
        private const float MinRunMeters = 22f;

        public static Result Build(CityMathRoadLayout layout, RoadNetworkSettings settings, int seed,
            InlandWaterFootprintPlan water, LandformField field, LandformField natural, float seaLevel,
            CitySiteType siteType = CitySiteType.Town, float throughBearing = float.NaN,
            LandformField slopeField = null, float slopeDegrees = 22f,
            IReadOnlyList<SettlementGround> priorGround = null, Func<Vector2, bool> noBuild = null)
        {
            var resolved = layout.Resolve(seed);
            var spacing = ResolveSpacing(layout);
            var surface = new Surface(layout, resolved, water, field, natural, seaLevel,
                (settings != null ? settings.StreetMaxGradePercent : 8f) * 0.01f,
                spacing, slopeField, slopeDegrees, priorGround, noBuild);
            var shoreRuns = BuildPlanShoreRuns(surface, water?.SourcePlan, layout.centerXZ,
                Mathf.Max(resolved.HalfWidthMeters, resolved.HalfDepthMeters));
            // A town with any ocean/lake shore street keeps the shore angle; a terrain-rotated
            // grid would leave that street clipped and off the water it exists for.
            if (shoreRuns.Count > 0)
            {
                surface.KeepShoreAngle();
                surface.ShoreStreet = true;
            }
            else if ((siteType == CitySiteType.Village || siteType == CitySiteType.Town) &&
                     surface.NearOceanOrLake(layout.centerXZ, 400f))
            {
                // The plan has water beside the site but no shore run long enough to street: still
                // lay the main street parallel to that shore.
                surface.KeepShoreAngle();
                surface.ShoreStreet = true;
            }
            var u = new Vector2(Mathf.Cos(surface.Angle), Mathf.Sin(surface.Angle));
            var v = surface.Perpendicular(u);
            var count = Mathf.CeilToInt(
                new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters).magnitude * 1.1f / spacing);
            var result = new Result();
            result.GridAngle = surface.Angle;
            result.ShearCosine = surface.ShearCosine;
            var half = Mathf.Max(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            if (siteType == CitySiteType.Village || siteType == CitySiteType.Town)
            {
                // A hamlet is roadside lots, a village a main street, a town a small grid centre
                // with cul-de-sac suburbs. Cities keep the R58 grid unchanged.
                var hamlet = siteType == CitySiteType.Village && TownScale.IsHamlet(siteType, half);
                BuildStreetShapes(result, surface, layout, resolved, settings, field, u, v, spacing,
                    count, shoreRuns, siteType, hamlet, throughBearing);
            }
            else
            {
                BuildStreetCells(result.Roads, result.Blocks, surface, layout, resolved, settings, field,
                    u, v, spacing, count, shoreRuns, TownScale.CoreBlocks(siteType),
                    -count, count, -count, count, siteType);
            }
            // WB-FIX 17: on ground too steep for the straight grid the rows are warped along the
            // local contour, so a block row is a curve rather than one straight line on a hill.
            // The new street-front strips and cul-de-sacs are already shaped, so only the R58 city
            // grid keeps the contour warp.
            if (surface.HasCurve && siteType >= CitySiteType.City)
                CurveLayout(result, layout.centerXZ, u, v, spacing, surface);
            return result;
        }

        private static float ResolveSpacing(CityMathRoadLayout layout)
        {
            var spacing = layout.randomizeBlockSpacing
                ? (layout.blockSpacingMinMeters + layout.blockSpacingMaxMeters) * 0.5f
                : layout.streetSpacingMeters;
            return Mathf.Clamp(spacing, 45f, 105f);
        }

        // -------------------------------------------------------------------
        // Ground: buildable mask, connected city region, water distance, grid angle
        // -------------------------------------------------------------------

        private sealed partial class Surface
        {
            private readonly LandformField _field;
            private readonly LandformField _gradeField;
            private readonly LandformField _slopeField;
            private readonly bool _naturalSlope;
            private readonly HydrologyPlan _plan;
            private readonly float _seaLevel;
            private readonly float _slopeLimit;
            private readonly float _designGrade;
            private readonly float _spacing;
            private readonly float[] _curve = System.Array.Empty<float>();
            private readonly float _shoreAngle;
            private readonly int _curveOrigin;

            public Surface(CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
                InlandWaterFootprintPlan water, LandformField field, LandformField natural, float seaLevel,
                float designGrade, float spacing, LandformField slopeField = null, float slopeDegrees = 22f,
                IReadOnlyList<SettlementGround> priorGround = null, Func<Vector2, bool> noBuild = null)
            {
                _field = field;
                // The town's grid is laid on the ground the town is built on (pads included), not
                // the pre-city natural field: a pad legitimately flattens a site the town occupies.
                _gradeField = field != null && field.WorldHeights != null
                    ? field
                    : natural != null && natural.WorldHeights != null ? natural : field;
                // The stamp plans blocks on the ground before the town, not on the provisional pad.
                _slopeField = slopeField != null && slopeField.WorldHeights != null ? slopeField : _gradeField;
                _naturalSlope = slopeField != null && slopeField.WorldHeights != null;
                _plan = water?.SourcePlan;
                _seaLevel = seaLevel;
                _designGrade = designGrade;
                _spacing = Mathf.Max(20f, spacing);
                BuildFloodField(natural);
                var degrees = slopeDegrees > 0f ? slopeDegrees : 22f;
                _slopeLimit = Mathf.Tan(degrees * Mathf.Deg2Rad);
                var half = new Vector2(Mathf.Max(300f, resolved.HalfWidthMeters + 180f),
                    Mathf.Max(300f, resolved.HalfDepthMeters + 180f));
                Center = layout.centerXZ;
                Cell = CellMeters;
                Origin = Center - half;
                Width = Mathf.Max(2, Mathf.CeilToInt(half.x * 2f / Cell) + 1);
                Height = Mathf.Max(2, Mathf.CeilToInt(half.y * 2f / Cell) + 1);
                State = new byte[Width * Height];
                Region = new bool[Width * Height];
                Distance = new float[Width * Height];
                BuildClaims(priorGround);
                _noBuild = noBuild;
                FillState();
                FloodCityRegion();
                BuildWaterDistance();
                var shoreAngle = MeasureShoreAngle(resolved.Seed);
                _shoreAngle = shoreAngle;
                if (OrientToTerrain(shoreAngle, half))
                {
                    var reach = Mathf.CeilToInt(half.magnitude * 1.1f / _spacing) + 2;
                    _curveOrigin = reach;
                    _curve = BuildContourCurve(reach);
                }
                else
                {
                    Angle = shoreAngle;
                    ShearCosine = 1f;
                }
            }

            public Vector2 Center { get; }
            public Vector2 Origin { get; }
            public float Cell { get; }
            public int Width { get; }
            public int Height { get; }
            public byte[] State { get; }
            public bool[] Region { get; }
            public float SeaLevel => _seaLevel;
            public float[] Distance { get; }
            public float Angle { get; private set; }

            public int Index(int x, int z) => z * Width + x;
            public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;
            public Vector2 CellCenter(int x, int z) => Origin + new Vector2((x + 0.5f) * Cell, (z + 0.5f) * Cell);

            public bool CellOf(Vector2 point, out int x, out int z)
            {
                x = Mathf.FloorToInt((point.x - Origin.x) / Cell);
                z = Mathf.FloorToInt((point.y - Origin.y) / Cell);
                return InBounds(x, z);
            }

            public bool InRegion(Vector2 point) =>
                CellOf(point, out var x, out var z) && Region[Index(x, z)];

            public float DistanceAt(Vector2 point) =>
                CellOf(point, out var x, out var z) ? Distance[Index(x, z)] : float.MaxValue;

            public byte StateAt(Vector2 point) =>
                CellOf(point, out var x, out var z) ? State[Index(x, z)] : (byte)0;

            /// <summary>Ocean or lake within reach; a river is not the shore the review measures.</summary>
            public bool NearOceanOrLake(Vector2 point, float reach)
            {
                if (_plan?.WaterClass == null)
                    return false;
                var radius = Mathf.CeilToInt(reach / _plan.CellSizeMeters);
                var x = Mathf.FloorToInt((point.x - _plan.OriginXZ.x) / _plan.CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _plan.OriginXZ.y) / _plan.CellSizeMeters);
                for (var dz = -radius; dz <= radius; dz++)
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= _plan.Width || nz >= _plan.Height)
                        continue;
                    var cls = _plan.WaterClass[_plan.Index(nx, nz)];
                    if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                        return true;
                }

                return false;
            }
            public WorldWaterClass ClassAt(int x, int z) => WaterClass(CellCenter(x, z));
            public WorldWaterClass ClassAtPoint(Vector2 point) => WaterClass(point);

            /// <summary>
            ///     Wet test: water class, sea, ground below sea, or a carved bed with depth. The depth
            ///     field is the carved lake outline, which is wider than the WaterClass raster.
            /// </summary>
            public bool IsWetAt(Vector2 point)
            {
                if (StateAt(point) == 2 || ClassAtPoint(point) == WorldWaterClass.Ocean ||
                    HeightAt(point) < _seaLevel + 0.05f)
                    return true;

                // The carved lake outline is wider than the Lake raster, so a fringe cell with
                // depth counts as lake. Ocean and river depth must NOT: their carved beds sit
                // beside real waterfront towns, and treating the whole bed as wet pushes the
                // town off its shore (the regression on City_3's ocean front).
                var index = PlanIndex(point);
                if (index < 0 || _plan.DepthMeters == null || _plan.DepthMeters[index] <= 0.05f)
                    return false;
                return _plan.WaterClass[index] != WorldWaterClass.Ocean && NearLake(point);
            }

            private int PlanIndex(Vector2 point)
            {
                if (_plan?.WaterClass == null)
                    return -1;
                var x = Mathf.FloorToInt((point.x - _plan.OriginXZ.x) / _plan.CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _plan.OriginXZ.y) / _plan.CellSizeMeters);
                if (x < 0 || z < 0 || x >= _plan.Width || z >= _plan.Height)
                    return -1;
                return _plan.Index(x, z);
            }

            public bool NearBoundary(Vector2 point)
            {
                if (!CellOf(point, out var x, out var z))
                    return false;
                for (var dz = -2; dz <= 2; dz++)
                for (var dx = -2; dx <= 2; dx++)
                    if (!InBounds(x + dx, z + dz) || !Region[Index(x + dx, z + dz)])
                        return true;
                return false;
            }

            public float HeightAt(Vector2 point) =>
                _field == null ? 0f : LandformFieldSampling.SampleBilinear(_field, point.x, point.y);

            /// <summary>The stamp raises the plan above a natural lake bed; a piece centred there has
            /// no dry block to keep.</summary>
            public bool IsNaturalWater(Vector2 point) =>
                _naturalSlope && NaturalHeightAt(point) < _seaLevel + 0.05f;

            /// <summary>The ground before any city pad: the real slope a suburb piece must fit.</summary>
            public float NaturalHeightAt(Vector2 point) =>
                _natural != null && _natural.WorldHeights != null
                    ? LandformFieldSampling.SampleBilinear(_natural, point.x, point.y)
                    : HeightAt(point);

            /// <summary>
            ///     The carved water outline (the R59 lake fix): the depth field is wider than the
            ///     WaterClass raster, so a lake fringe cell is wet here when the class is not.
            /// </summary>
            public bool IsCarvedWet(Vector2 point)
            {
                var index = PlanIndex(point);
                return index >= 0 && _plan.DepthMeters != null && _plan.DepthMeters[index] > 0.05f;
            }

            // A town plan keeps its green reserve free of streets and blocks.
            private Func<Vector2, bool> _noBuild;

            private void FillState()
            {
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var point = CellCenter(x, z);
                    var cls = WaterClass(point);
                    var height = HeightAt(point);
                    if (cls == WorldWaterClass.Ocean || height < _seaLevel + 0.6f)
                        State[Index(x, z)] = 0;
                    else if (cls != WorldWaterClass.None)
                        State[Index(x, z)] = 2;
                    else if (_noBuild != null && _noBuild(point))
                        State[Index(x, z)] = 0;
                    else
                        State[Index(x, z)] = Slope(point) <= _slopeLimit ? (byte)1 : (byte)0;
                }
            }

            private WorldWaterClass WaterClass(Vector2 point)
            {
                if (_plan?.WaterClass == null)
                    return WorldWaterClass.None;
                var x = Mathf.FloorToInt((point.x - _plan.OriginXZ.x) / _plan.CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _plan.OriginXZ.y) / _plan.CellSizeMeters);
                if (x < 0 || z < 0 || x >= _plan.Width || z >= _plan.Height)
                    return WorldWaterClass.None;
                return _plan.WaterClass[_plan.Index(x, z)];
            }

            private float Slope(Vector2 point)
            {
                var step = Mathf.Max(4f, _field?.CellSize ?? 8f);
                var dx = (SlopeHeightAt(point + new Vector2(step, 0f)) - SlopeHeightAt(point - new Vector2(step, 0f))) / (2f * step);
                var dz = (SlopeHeightAt(point + new Vector2(0f, step)) - SlopeHeightAt(point - new Vector2(0f, step))) / (2f * step);
                return Mathf.Sqrt(dx * dx + dz * dz);
            }

            private float SlopeHeightAt(Vector2 point) =>
                _slopeField == null ? 0f : LandformFieldSampling.SampleBilinear(_slopeField, point.x, point.y);

            private void FloodCityRegion()
            {
                var visited = new bool[Width * Height];
                var best = new List<int>();
                var fallback = new List<int>();
                var bestLand = 0;
                var fallbackLand = 0;
                var seedX = Mathf.Clamp(Mathf.RoundToInt((Center.x - Origin.x) / Cell), 0, Width - 1);
                var seedZ = Mathf.Clamp(Mathf.RoundToInt((Center.y - Origin.y) / Cell), 0, Height - 1);
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var start = Index(x, z);
                    if (visited[start] || State[start] == 0)
                        continue;
                    var component = Flood(start, visited);
                    var land = LandCount(component);
                    if (land > fallbackLand)
                    {
                        fallbackLand = land;
                        fallback = component;
                    }
                    if (land > bestLand && Within(component, seedX, seedZ, 40))
                    {
                        bestLand = land;
                        best = component;
                    }
                }

                if (best.Count == 0)
                    best = fallback;
                for (var i = 0; i < best.Count; i++)
                    Region[best[i]] = true;
                FillInteriorHoles();
            }

            /// <summary>
            ///     Small steep pockets and ponds inside the built-up blob are ground the streets cut
            ///     through, not gaps that fragment the grid. Anything open to the raster edge (the sea,
            ///     a river mouth) stays outside.
            /// </summary>
            private void FillInteriorHoles()
            {
                var exterior = new bool[Region.Length];
                var queue = new Queue<int>();
                for (var x = 0; x < Width; x++)
                {
                    Seed(x, 0);
                    Seed(x, Height - 1);
                }
                for (var z = 0; z < Height; z++)
                {
                    Seed(0, z);
                    Seed(Width - 1, z);
                }

                while (queue.Count > 0)
                {
                    var index = queue.Dequeue();
                    var x = index % Width;
                    var z = index / Width;
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (Mathf.Abs(dx) + Mathf.Abs(dz) != 1)
                            continue;
                        var nx = x + dx;
                        var nz = z + dz;
                        if (!InBounds(nx, nz))
                            continue;
                        var next = Index(nx, nz);
                        if (Region[next] || exterior[next])
                            continue;
                        exterior[next] = true;
                        queue.Enqueue(next);
                    }
                }

                for (var i = 0; i < Region.Length; i++)
                {
                    if (Region[i] || exterior[i])
                        continue;
                    Region[i] = true;
                    if (State[i] == 0)
                        State[i] = 1;
                }

                void Seed(int x, int z)
                {
                    var index = Index(x, z);
                    if (Region[index] || exterior[index])
                        return;
                    exterior[index] = true;
                    queue.Enqueue(index);
                }
            }

            private int LandCount(List<int> component)
            {
                var land = 0;
                for (var i = 0; i < component.Count; i++)
                    if (State[component[i]] == 1)
                        land++;
                return land;
            }

            private bool Within(List<int> component, int seedX, int seedZ, int radius)
            {
                for (var i = 0; i < component.Count; i++)
                {
                    var x = component[i] % Width;
                    var z = component[i] / Width;
                    if (Mathf.Abs(x - seedX) <= radius && Mathf.Abs(z - seedZ) <= radius)
                        return true;
                }

                return false;
            }

            private void BuildWaterDistance()
            {
                var wet = new bool[Width * Height];
                var major = new bool[Width * Height];
                var comp = new int[Width * Height];
                for (var i = 0; i < comp.Length; i++)
                    comp[i] = -1;
                var queue = new Queue<int>();
                var id = 0;
                for (var i = 0; i < wet.Length; i++)
                    wet[i] = WaterClass(CellCenter(i % Width, i / Width)) != WorldWaterClass.None;
                for (var i = 0; i < wet.Length; i++)
                {
                    if (!wet[i] || comp[i] >= 0)
                        continue;
                    var cells = new List<int>(32);
                    var ocean = false;
                    var lake = false;
                    queue.Enqueue(i);
                    comp[i] = id;
                    while (queue.Count > 0)
                    {
                        var index = queue.Dequeue();
                        cells.Add(index);
                        var cls = WaterClass(CellCenter(index % Width, index / Width));
                        ocean |= cls == WorldWaterClass.Ocean;
                        lake |= cls == WorldWaterClass.Lake;
                        var x = index % Width;
                        var z = index / Width;
                        for (var dz = -1; dz <= 1; dz++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            if (Mathf.Abs(dx) + Mathf.Abs(dz) != 1)
                                continue;
                            var nx = x + dx;
                            var nz = z + dz;
                            if (!InBounds(nx, nz) || !wet[Index(nx, nz)] || comp[Index(nx, nz)] >= 0)
                                continue;
                            comp[Index(nx, nz)] = id;
                            queue.Enqueue(Index(nx, nz));
                        }
                    }

                    if (ocean || lake || cells.Count >= 160)
                    for (var c = 0; c < cells.Count; c++)
                        major[cells[c]] = true;
                    id++;
                }

                for (var i = 0; i < Distance.Length; i++)
                    Distance[i] = major[i] ? 0f : float.MaxValue;
                var diag = Cell * 1.41421f;
                for (var z = 1; z < Height; z++)
                for (var x = 1; x < Width; x++)
                {
                    var index = Index(x, z);
                    var value = Distance[index];
                    value = Mathf.Min(value, Distance[index - 1] + Cell);
                    value = Mathf.Min(value, Distance[index - Width] + Cell);
                    value = Mathf.Min(value, Distance[index - Width - 1] + diag);
                    value = Mathf.Min(value, Distance[index - Width + 1] + diag);
                    Distance[index] = value;
                }

                for (var z = Height - 2; z >= 0; z--)
                for (var x = Width - 2; x >= 0; x--)
                {
                    var index = Index(x, z);
                    var value = Distance[index];
                    value = Mathf.Min(value, Distance[index + 1] + Cell);
                    value = Mathf.Min(value, Distance[index + Width] + Cell);
                    value = Mathf.Min(value, Distance[index + Width + 1] + diag);
                    value = Mathf.Min(value, Distance[index + Width - 1] + diag);
                    Distance[index] = value;
                }
            }

            private bool TouchesRegion(int x, int z)
            {
                for (var dz = -2; dz <= 2; dz++)
                for (var dx = -2; dx <= 2; dx++)
                    if (InBounds(x + dx, z + dz) && Region[Index(x + dx, z + dz)])
                        return true;
                return false;
            }
        }
    }
}
