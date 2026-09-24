using System;
using System.Threading;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
#endif

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The top-level branches of a texel's surface accumulation. Attribution is by PATH, not just by
    ///     layer, because a layer index alone cannot answer "who painted this".
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Measuring the alphamap under a camera found ELEVEN layers present over a
    ///     coastline with no dominant surface, and the dark patches in that view were rock albedos
    ///     (CliffDark, WetRock, CliffPink, CliffBright) sitting on a beach. The per-layer tally could not say
    ///     which code path put them there, so every candidate fix was a guess - and one of those guesses was
    ///     already wrong once.
    ///     <para>
    ///     The matrix is STATIC and the increments are atomic, because the direct-write painters
    ///     (<see cref="CoastalSurfaceBlendUtility"/>, <see cref="CityPadSeawardSurfaceStamp"/>) are static
    ///     utilities and the tile workers run in parallel. It is deliberately available in ALL builds: the
    ///     hooks sit in runtime code, so an editor-only API would not compile. Only the report file is
    ///     editor-only.
    ///     </para>
    /// </remarks>
    public enum PaintWritePath
    {
        Unknown = 0,

        /// <summary>The authored biome surface stack, including its border feather.</summary>
        BiomeStack = 1,

        /// <summary>Ocean/shore coastal sand resolution inside the painter's own accumulator.</summary>
        CoastalSand = 2,

        /// <summary>The two inland-water fixes: beach-sand block and river sand.</summary>
        InlandWater = 3,

        /// <summary>Elevation bands, rock tiers and the mid-rock accent.</summary>
        ElevationOverlay = 4,

        /// <summary>The map-edge coastal overlay.</summary>
        EdgeCoastal = 5,

        /// <summary>
        ///     <see cref="CoastalSurfaceBlendUtility"/> - a SECOND painter that writes straight into the
        ///     alphamap and is invisible to every profile knob and to the biome blend floor.
        /// </summary>
        CoastalBlend = 6,

        /// <summary>The coastal city-pad quay rock strip.</summary>
        QuayStamp = 7
    }

    public sealed partial class WorldSurfacePainter
    {
        /// <summary>Path slots; one row of the attribution matrix each.</summary>
        private const int WritePathCount = 8;

        /// <summary>
        ///     The path currently depositing. <c>[ThreadStatic]</c> because the tile workers paint in
        ///     parallel and each needs its own; a plain field would have one worker attributing another
        ///     worker's writes.
        /// </summary>
        [ThreadStatic] private static PaintWritePath _currentWritePath;

        /// <summary>Texels each (path, layer) pair received. Atomic increments, read on the main thread.</summary>
        private static long[] _writeAttribution;

        private static void EnterWritePath(PaintWritePath path) => _currentWritePath = path;

        /// <summary>Counts a deposit made through the painter's own <c>AddLayer</c> route.</summary>
        private void TallyPathWrite(int layer) => TallyExternalWrite(layer, _currentWritePath);

        /// <summary>
        ///     Counts a deposit from ANY writer, including the direct-write painters that bypass
        ///     <c>AddLayer</c>. Public and static so <see cref="CoastalSurfaceBlendUtility"/> and
        ///     <see cref="CityPadSeawardSurfaceStamp"/> can be counted instead of silently missing.
        /// </summary>
        public static void TallyExternalWrite(int layer, PaintWritePath path)
        {
            var matrix = _writeAttribution;
            if (matrix == null || layer < 0)
                return;
            var slot = (int)path;
            if (slot < 0 || slot >= WritePathCount)
                slot = 0;
            var perPath = matrix.Length / WritePathCount;
            if (layer >= perPath)
                return;
            Interlocked.Increment(ref matrix[slot * perPath + layer]);

            // Spatially-scoped capture. The world-wide matrix above answers "how often", and that is NOT enough
            // to fix a seam: it cannot say which path owns ONE texel, so every candidate fix was a guess at the
            // wrong code path. Three consecutive guesses (coarse-grid halo, biome border feather, beach switch)
            // each cost a full bake and none of them was the writer. This records per (tile, border distance
            // FROM THE EAST EDGE, path, layer) so the owner of the boundary texels can be READ OFF instead.
            var tileId = _currentPaintTileId;
            if (tileId < 0)
                return;

            var cell = _currentPaintCellZ;
            var edgeDepth = cell >= 0 && _currentPaintHeight > 0 ? _currentPaintHeight - 1 - cell : -1;
            if (edgeDepth >= 0 && edgeDepth > AttributionEdgeBand)
                return;

            var key = ((long)tileId << 40) ^ ((long)(edgeDepth + 1) << 24) ^ ((long)slot << 16) ^ (uint)layer;
            lock (AttributionLock)
            {
                AttributionCaptured.TryGetValue(key, out var existing);
                AttributionCaptured[key] = existing + 1;
            }
        }

        /// <summary>How many alphamap rows in from the east edge are captured. 0 is the boundary texel itself.</summary>
        public const int AttributionEdgeBand = 12;

        private static readonly object AttributionLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, long> AttributionCaptured = new();
        [ThreadStatic] private static int _currentPaintTileId;
        [ThreadStatic] private static int _currentPaintCellZ;
        [ThreadStatic] private static int _currentPaintCellX;
        [ThreadStatic] private static int _currentPaintHeight;
        [ThreadStatic] private static int _currentPaintWidth;

        /// <summary>Arms the capture for one tile's paint. Call on the worker, before any texel is deposited.</summary>
        /// <remarks>
        ///     <paramref name="tileName"/> and <paramref name="origin"/> are carried here rather than read from the
        ///     terrain, because this runs ON A PAINT WORKER and Unity object access is main-thread only - the same
        ///     constraint that put <paramref name="tileId"/> on the job in the first place. They are stamped so a
        ///     capture can say which terrain and which world position a row belongs to without re-deriving either
        ///     from a grid index.
        /// </remarks>
        public static void BeginAttributionCapture(
            int tileId, int height, int width, string tileName, Vector3 origin)
        {
            _currentPaintTileId = tileId;
            _currentPaintHeight = height;
            _currentPaintWidth = width;
            _currentPaintCellX = -1;
            RecordBoundaryLedgerTileIdentity(tileId, tileName, origin, height, width);
        }

        /// <summary>Records the column about to be painted, so a deposit can be placed relative to the east edge.</summary>
        public static void SetAttributionColumn(int cellX) => _currentPaintCellX = cellX;

        // ---- decision capture: WHY a path fired, not just that it did ----
        //
        // The path half of this file answers "who wrote it". It cannot answer "why", and that gap cost a wrong
        // hypothesis: CoastalBlend was found writing one side of the seam and not the other, and the obvious
        // reason (TryApplyOceanCoastal, gated on WaterClass == Ocean) turned out to be FALSE - both sides read
        // WaterClass=None from the SAME landform cell at the same distance. So the decision inputs themselves
        // are recorded here, keyed the same way, and the differing one is simply read off.

        private static readonly object DecisionLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, double> DecisionCaptured = new();

        /// <summary>
        ///     Records one decision input at the current (tile, edge depth). Public and static so it can be
        ///     called from the paint path without threading state through it.
        /// </summary>
        public static void CaptureBeachDecision(
            float coastalT, bool forceBeachSand, bool onEdgeBand, bool nearOcean, bool groundHasGrass,
            string dominantId, float edgeDist, float waterDist)
        {
            var tileId = _currentPaintTileId;
            if (tileId < 0)
                return;
            var edgeDepth = _currentPaintCellZ >= 0 && _currentPaintHeight > 0
                ? _currentPaintHeight - 1 - _currentPaintCellZ
                : -1;
            if (edgeDepth < 0 || edgeDepth > AttributionEdgeBand)
                return;

            var slot = ((long)tileId << 40) ^ ((long)(edgeDepth + 1) << 24);
            lock (DecisionLock)
            {
                if (!DecisionCaptured.ContainsKey(slot))
                    DecisionCaptured[slot] = 0d;
                DecisionCaptured[slot] = coastalT;
                DecisionCaptured[slot | 1L] = forceBeachSand ? 1d : 0d;
                DecisionCaptured[slot | 2L] = onEdgeBand ? 1d : 0d;
                DecisionCaptured[slot | 3L] = nearOcean ? 1d : 0d;
                DecisionCaptured[slot | 4L] = groundHasGrass ? 1d : 0d;
                DecisionCaptured[slot | 5L] = edgeDist;
                DecisionCaptured[slot | 6L] = waterDist;
                DecisionCaptured[slot | 7L] = HashString(dominantId);
            }
        }

        private static double HashString(string value)
        {
            if (string.IsNullOrEmpty(value))
                return 0d;
            var hash = 17;
            for (var i = 0; i < value.Length; i++)
                hash = hash * 31 + value[i];
            return hash;
        }

        /// <summary>Names the handful of tiles whose decisions were captured, with their inputs.</summary>
        public static string DescribeDecisionCapture()
        {
            var builder = new System.Text.StringBuilder();
            lock (DecisionLock)
            {
                builder.AppendLine("tile edge coastalT forceBeach onEdgeBand nearOcean groundHasGrass edgeDist waterDist dominantHash");
                if (DecisionCaptured.Count == 0)
                {
                    builder.AppendLine("EMPTY - no decision captured (the probe ran on a build that did not paint).");
                    return builder.ToString();
                }

                var slots = new System.Collections.Generic.List<long>();
                foreach (var key in DecisionCaptured.Keys)
                {
                    var baseSlot = key & ~7L;
                    if (!slots.Contains(baseSlot))
                        slots.Add(baseSlot);
                }

                slots.Sort();
                for (var i = 0; i < slots.Count; i++)
                {
                    var b = slots[i];
                    var edgeDepth = (int)((b >> 24) & 0xFFFF) - 1;
                    if (edgeDepth > 2)
                        continue;
                    builder.Append("tile=").Append(b >> 40).Append(" edge=").Append(edgeDepth).Append(' ');
                    builder.Append(Get(b).ToString("F3")).Append(' ');
                    builder.Append(Get(b | 1L) > 0.5 ? "Y" : "n").Append(' ');
                    builder.Append(Get(b | 2L) > 0.5 ? "Y" : "n").Append(' ');
                    builder.Append(Get(b | 3L) > 0.5 ? "Y" : "n").Append(' ');
                    builder.Append(Get(b | 4L) > 0.5 ? "Y" : "n").Append(' ');
                    builder.Append(Get(b | 5L).ToString("F1")).Append(' ');
                    builder.Append(Get(b | 6L).ToString("F1")).Append(' ');
                    builder.Append(Get(b | 7L).ToString("F0"));
                    builder.AppendLine();
                }
            }

            return builder.ToString();
        }

        private static double Get(long key)
        {
            double value;
            return DecisionCaptured.TryGetValue(key, out value) ? value : 0d;
        }

        public static void ResetDecisionCapture()
        {
            lock (DecisionLock)
                DecisionCaptured.Clear();
        }

        // ---- seam capture: the ARGUMENTS that actually reached ApplyCoastalBlend ----
        //
        // WHY THIS EXISTS. The decision capture above records inputs at BuildBeachDecision, and it was read as
        // if it described a tile's east edge. It does not: it is scoped to the MIN-Z row (edgeDepth is
        // height-1-cell), and two of its files were compared ACROSS RUNS - the decision file was written by a
        // probe run 24 s after the bake that wrote the attribution file. The result was a "contradiction"
        // (CoastalBlend writing a row whose CoastalT was 0) that was purely an artifact of mixing two runs.
        // This capture removes the inference: it is keyed on the COLUMN distance from the east edge, which is
        // the axis the seam actually runs along, and it stores the real arguments of the real call.

        /// <summary>How many alphamap COLUMNS inward from the east edge are captured. 0 is the edge column.</summary>
        public const int SeamCaptureBand = 4;

        private const int SeamCellSlots = SeamCaptureBand * 2;

        /// <summary>Which of the two <c>ApplyCoastalBlend</c> call sites fired. Read off, never inferred.</summary>
        private const long SeamCallFlag = 1L << 62;

        private readonly struct SeamCall
        {
            public readonly float T;
            public readonly float EdgeDist;
            public readonly float WaterDist;
            public readonly float ElevAbove;
            public readonly float WorldX;
            public readonly float WorldZ;
            public readonly int LandformColumn;
            public readonly int Z;
            public readonly int WaterClass;
            public readonly int ForceBeach;
            public readonly int NearOcean;
            public readonly int PreferWet;
            /// <summary>How many times this exact (tile, column, row) was passed to the blend. >1 is a bug.</summary>
            public readonly int Repeat;

            public SeamCall(
                float t, float edgeDist, float waterDist, float elevAbove, float worldX, float worldZ,
                int landformColumn, int z,
                int waterClass, int forceBeach, int nearOcean, int preferWet, int repeat)
            {
                T = t;
                EdgeDist = edgeDist;
                WaterDist = waterDist;
                ElevAbove = elevAbove;
                WorldX = worldX;
                WorldZ = worldZ;
                LandformColumn = landformColumn;
                Z = z;
                WaterClass = waterClass;
                ForceBeach = forceBeach;
                NearOcean = nearOcean;
                PreferWet = preferWet;
                Repeat = repeat;
            }
        }

        private static readonly object SeamLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, SeamCall> SeamCaptured = new();

        /// <summary>
        ///     The arguments of an in-flight coastal blend call, passed by <c>in</c> so recording them costs no
        ///     allocation and cannot be silently defaulted at the call sites.
        /// </summary>
        public readonly struct AccCoastalCapture
        {
            public readonly int LandformColumn;
            public readonly float CoastalT;
            public readonly float EdgeDist;
            public readonly float WaterDist;
            public readonly float ElevAbove;
            public readonly float WorldX;
            public readonly float WorldZ;
            public readonly WorldWaterClass WaterClass;
            public readonly bool PreferWetSand;

            public AccCoastalCapture(
                int landformColumn, float coastalT, float edgeDist, float waterDist, float elevAbove,
                float worldX, float worldZ, WorldWaterClass waterClass, bool preferWetSand)
            {
                LandformColumn = landformColumn;
                CoastalT = coastalT;
                EdgeDist = edgeDist;
                WaterDist = waterDist;
                ElevAbove = elevAbove;
                WorldX = worldX;
                WorldZ = worldZ;
                WaterClass = waterClass;
                PreferWetSand = preferWetSand;
            }
        }

        /// <summary>
        ///     Records one actual call into the coastal blend, for the (tile, column, row) it will write. Called
        ///     from both call sites immediately before the write.
        /// </summary>
        public static void CaptureSeamCall(
            in AccCoastalCapture a, bool oceanCallSite, bool forceBeachSand, bool nearOcean)
        {            var tileId = _currentPaintTileId;
            if (tileId < 0 || _currentPaintHeight <= 0)
                return;

            // Column distance from the EAST edge, and only the band of interest, so the dictionary stays tiny
            // (144 tiles x 8 rows x 2 = ~2300 entries) instead of world-sized.
            var cellX = _currentPaintCellX;
            if (cellX < 0 || _currentPaintWidth <= 0)
                return;
            var edgeDepthX = _currentPaintWidth - 1 - cellX;
            if (edgeDepthX < 0 || edgeDepthX >= SeamCaptureBand)
                return;

            var cellZ = _currentPaintCellZ;
            if (cellZ < 0 || (cellZ & 1) != 0)
                return; // every other row is enough to see the shape

            var rowCode = cellZ >> 1; // 0..255, fits in the spare 8 bits
            var slot = (tileId << 18) | (edgeDepthX << 16) | (rowCode << 8) | (oceanCallSite ? 1 : 0);
            lock (SeamLock)
            {
                SeamCaptured.TryGetValue(slot, out var existing);
                SeamCaptured[slot] = new SeamCall(
                    a.CoastalT, a.EdgeDist, a.WaterDist, a.ElevAbove, a.WorldX, a.WorldZ,
                    a.LandformColumn, cellZ,
                    (int)a.WaterClass, forceBeachSand ? 1 : 0, nearOcean ? 1 : 0,
                    a.PreferWetSand ? 1 : 0, existing.Repeat + 1);
            }
        }

        /// <summary>
        ///     Fresh, self-describing dump of the seam capture. The header carries a sample so a stale file
        ///     cannot be mistaken for a current one - the failure mode that produced the wrong hypothesis.
        /// </summary>
        public static string DescribeSeamCapture()
        {
            var builder = new System.Text.StringBuilder();
            lock (SeamLock)
            {
                builder.AppendLine("SEAM-CAPTURE v1 sampledUtc=" + DateTime.UtcNow.ToString("O"));
                builder.AppendLine("band=" + SeamCaptureBand + " columns from EAST edge; every 2nd row; entries=" +
                                   SeamCaptured.Count);
                builder.AppendLine(
                    "tile edgeX z worldX worldZ lfCol site coastalT edgeDist waterDist elevAbove waterClass forceBeach nearOcean preferWet repeat");
                if (SeamCaptured.Count == 0)
                {
                    builder.AppendLine("EMPTY - ApplyCoastalBlend was never called inside the seam band.");
                    return builder.ToString();
                }

                var keys = new System.Collections.Generic.List<long>(SeamCaptured.Keys);
                keys.Sort();
                for (var i = 0; i < keys.Count; i++)
                {
                    var key = keys[i];
                    var call = SeamCaptured[key];
                    builder.Append("tile=").Append((key >> 18) & 0x3FFF)
                        .Append(" edgeX=").Append((int)((key >> 16) & 0x3))
                        .Append(" z=").Append(call.Z)
                        .Append(" worldX=").Append(call.WorldX.ToString("F2"))
                        .Append(" worldZ=").Append(call.WorldZ.ToString("F2"))
                        .Append(" lfCol=").Append(call.LandformColumn)
                        .Append(' ').Append((key & 1L) != 0 ? "ocean" : "overlay")
                        .Append(' ').Append(call.T.ToString("F4"))
                        .Append(' ').Append(call.EdgeDist.ToString("F1"))
                        .Append(' ').Append(call.WaterDist.ToString("F1"))
                        .Append(' ').Append(call.ElevAbove.ToString("F2"))
                        .Append(' ').Append(call.WaterClass)
                        .Append(' ').Append(call.ForceBeach)
                        .Append(' ').Append(call.NearOcean)
                        .Append(' ').Append(call.PreferWet)
                        .Append(' ').Append(call.Repeat)
                        .AppendLine();
                }
            }

            return builder.ToString();
        }

        public static void ResetSeamCapture()
        {
            lock (SeamLock)
                SeamCaptured.Clear();
            lock (DecisionRowLock)
                DecisionRows.Clear();
        }

        /// <summary>
        ///     Records, per landform cell, the coast fields the SNAPSHOT actually holds and which branch produced
        ///     them. Cell-keyed (not texel-keyed) because the snapshot cache is per cell, so a cell shared by two
        ///     tiles is built once and must give both tiles the same answer - if it does not, the cache is not
        ///     shared and every coastal decision is tile-dependent.
        /// </summary>
        private static void CaptureSnapshotCoast(
            int cx, int cz, int cell, bool sessionGridsReady, in PaintCellSnapshot snapshot)
        {
            if (cell < 0)
                return;

            lock (SnapshotCoastLock)
            {
                SnapshotCoastRows[cell] = new SnapshotCoast(
                    cx, cz, sessionGridsReady ? 1 : 0,
                    snapshot.EdgeDistMeters, snapshot.WaterDist, snapshot.ShoreWeight,
                    snapshot.InteriorMask, snapshot.NearOceanCoast ? 1 : 0);
            }
        }

        private readonly struct SnapshotCoast
        {
            public readonly int CellX;
            public readonly int CellZ;
            public readonly int FromSessionGrid;
            public readonly float EdgeDist;
            public readonly float WaterDist;
            public readonly float ShoreWeight;
            public readonly float InteriorMask;
            public readonly int NearOcean;

            public SnapshotCoast(
                int cellX, int cellZ, int fromSessionGrid, float edgeDist, float waterDist,
                float shoreWeight, float interiorMask, int nearOcean)
            {
                CellX = cellX;
                CellZ = cellZ;
                FromSessionGrid = fromSessionGrid;
                EdgeDist = edgeDist;
                WaterDist = waterDist;
                ShoreWeight = shoreWeight;
                InteriorMask = interiorMask;
                NearOcean = nearOcean;
            }
        }

        private static readonly object SnapshotCoastLock = new object();
        private static readonly System.Collections.Generic.Dictionary<int, SnapshotCoast> SnapshotCoastRows = new();

        /// <summary>
        ///     Dumps every captured snapshot coast record, banded to the east/west samples nearest the seam so
        ///     the output stays small. Keyed by landform cell, which is the unit the snapshot cache works in, so
        ///     a cell shared by two tiles appears exactly once - and if only ONE tile's build ever populated it,
        ///     that is itself the finding.
        /// </summary>
        public static string DescribeSnapshotCoast()
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("SNAPSHOT-COAST v1 sampledUtc=" + DateTime.UtcNow.ToString("O"));
            builder.AppendLine("FromSession=1 means the SESSION GRID supplied these fields; 0 means the live fallback");
            lock (SnapshotCoastLock)
            {
                if (SnapshotCoastRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - no snapshot coast captured (the bake did not run with this build).");
                    return builder.ToString();
                }

                var keys = new System.Collections.Generic.List<int>(SnapshotCoastRows.Keys);
                keys.Sort();
                builder.AppendLine("cells captured=" + keys.Count);
                for (var i = 0; i < keys.Count; i++)
                {
                    var row = SnapshotCoastRows[keys[i]];
                    builder.Append("cell(").Append(row.CellX).Append(',').Append(row.CellZ).Append(')')
                        .Append(" FromSession=").Append(row.FromSessionGrid)
                        .Append(" edgeDist=").Append(row.EdgeDist.ToString("F2"))
                        .Append(" waterDist=").Append(row.WaterDist.ToString("F2"))
                        .Append(" shoreW=").Append(row.ShoreWeight.ToString("F4"))
                        .Append(" interiorMask=").Append(row.InteriorMask.ToString("F3"))
                        .Append(" nearOcean=").Append(row.NearOcean)
                        .AppendLine();
                }
            }

            return builder.ToString();
        }

        public static void ResetSnapshotCoast()
        {
            lock (SnapshotCoastLock)
                SnapshotCoastRows.Clear();
        }

        // ---- per-row decision ledger, for EVERY row of the seam band ----
        //
        // The banded capture above is limited to AttributionEdgeBand rows, which is a band at the MIN-Z edge of
        // each tile. Measured on this world, the actual boundary defect at Terrain_0_6 -> Terrain_1_6 sits in
        // three runs (rows 74..84, 109..152, 448..486) and the LAST of those is the one under the camera. A
        // capture that only ever looked at rows 0..12 could not have seen any of them, which is precisely how
        // three earlier candidate fixes were validated against the wrong ground.
        //
        // This keeps one compact record per (tile, row) for the east-edge band and is what makes the
        // ForceBeachSand question answerable: TryPaintInlandBase SKIPS ApplyBlendedBiomeSurfaces whenever
        // ForceBeachSand is true, so if that flag flips across the boundary the grass layer is missing on one
        // side by construction - a binary gate producing a binary cut.

        private readonly struct DecisionRow
        {
            public readonly float CoastalT;
            public readonly float EdgeDist;
            public readonly float WaterDist;
            public readonly int LandformColumn;
            public readonly int ForceBeach;
            public readonly int OnEdgeBand;
            public readonly int NearOcean;
            public readonly int GroundHasGrass;
            public readonly float WorldX;
            public readonly float WorldZ;
            public readonly int DominantHash;

            public DecisionRow(
                float coastalT, float edgeDist, float waterDist, int landformColumn,
                int forceBeach, int onEdgeBand, int nearOcean, int groundHasGrass,
                float worldX, float worldZ, int dominantHash)
            {
                CoastalT = coastalT;
                EdgeDist = edgeDist;
                WaterDist = waterDist;
                LandformColumn = landformColumn;
                ForceBeach = forceBeach;
                OnEdgeBand = onEdgeBand;
                NearOcean = nearOcean;
                GroundHasGrass = groundHasGrass;
                WorldX = worldX;
                WorldZ = worldZ;
                DominantHash = dominantHash;
            }
        }

        private static readonly object DecisionRowLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, DecisionRow> DecisionRows = new();

        /// <summary>
        ///     Records the beach decision for the texel currently being painted, at its own row, for the east
        ///     band only. Called from <c>BuildBeachDecision</c>, which runs for every texel.
        /// </summary>
        /// <summary>
        ///     Records the COARSE paint grid's boundary column for a tile, at a sampling of rows, at the point
        ///     the coarse buffer is complete and BEFORE soften/upscale.
        /// </summary>
        /// <remarks>
        ///     WHY THE COARSE BUFFER AND NOT THE ALPHAMAP. `UpscaleBilinearPreserveWeights` calls
        ///     `SampleSrcAxis`, which at the last destination texel yields `srcF = srcSize - 0.5`,
        ///     `i0 = i1 = srcSize - 1`, `t = 0` - it reads ONLY that tile's own last source texel and never a
        ///     neighbour's. The soften is a local blur over the same buffer. So neither stage can CREATE a
        ///     composition difference between two tiles; any difference in the final alphamap is already
        ///     present in the coarse buffer. That makes the coarse boundary column the decisive place to look,
        ///     and one dump here replaces a whole round of guessing about the soften and the upscale.
        /// </remarks>
        public static void CaptureCoarseBoundary(
            int tileId, bool westEdge, int coarseW, int coarseH, float[,,] coarse, int layers)
        {
            if (coarse == null || coarseW <= 0 || coarseH <= 0 || layers <= 0)
                return;
            var column = westEdge ? 0 : coarseW - 1;
            if (column >= coarseW)
                return;

            lock (CoarseBoundaryLock)
            {
                for (var z = 0; z < coarseH; z += CoarseBoundaryRowStride)
                {
                    var key = ((long)tileId << 17) | ((long)CoarseRowKey(z) << 1) | (westEdge ? 1L : 0L);
                    var weights = new float[layers];
                    var any = false;
                    for (var l = 0; l < layers; l++)
                    {
                        weights[l] = coarse[z, column, l];
                        if (weights[l] > 0.02f)
                            any = true;
                    }

                    CoarseBoundaryRows[key] = new CoarseBoundaryRow(z, any ? weights : null);
                }
            }
        }

        /// <summary>
        ///     Every coarse row, not every other one. The stride used to be 2 while the row KEY was also halved,
        ///     so two different coarse rows landed on one key and the last writer won - the dump printed the same
        ///     row twice and the comparison had no way to know which coarse row it was reading.
        /// </summary>
        private const int CoarseBoundaryRowStride = 1;

        private readonly struct CoarseBoundaryRow
        {
            public readonly int Row;
            public readonly float[] Weights;

            public CoarseBoundaryRow(int row, float[] weights)
            {
                Row = row;
                Weights = weights;
            }
        }

        private static readonly object CoarseBoundaryLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, CoarseBoundaryRow> CoarseBoundaryRows =
            new();

        public static void ResetCoarseBoundary()
        {
            lock (CoarseBoundaryLock)
                CoarseBoundaryRows.Clear();
        }

        /// <summary>
        ///     Prints A's last coarse column against B's first coarse column for the same rows - the pair that
        ///     actually touches across the seam, at the resolution the paint decisions are made.
        /// </summary>
        public static string DescribeCoarseBoundary(int tileA, int tileB, int fromRow, int toRow)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("COARSE-BOUNDARY v1 sampledUtc=" + DateTime.UtcNow.ToString("O"));
            builder.AppendLine("tileA=" + tileA + " last column vs tileB=" + tileB +
                               " first column; COARSE rows " + fromRow + ".." + toRow +
                               " (each entry shows the alpha row it was painted at)");
            lock (CoarseBoundaryLock)
            {
                if (CoarseBoundaryRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - no coarse boundary captured.");
                    return builder.ToString();
                }

                var compared = 0;
                var identical = 0;
                var differing = 0;
                for (var z = fromRow; z <= toRow; z++)
                {
                    var key = CoarseRowKey(z);
                    if (!CoarseBoundaryRows.TryGetValue(((long)tileA << 17) | ((long)key << 1), out var a) ||
                        !CoarseBoundaryRows.TryGetValue(((long)tileB << 17) | ((long)key << 1) | 1L, out var b))
                        continue;

                    compared++;
                    var line = "coarseRow=" + key + " alphaRow=" + a.Row + " A:";
                    line += Describe(a.Weights);
                    line += "  B:";
                    line += Describe(b.Weights);
                    var same = SameComposition(a.Weights, b.Weights);
                    if (same)
                        identical++;
                    else
                        differing++;
                    builder.AppendLine(line + (same ? "   [same layers]" : "   [DIFFERENT layers]"));
                }

                builder.AppendLine("coarse rows compared=" + compared + " identical=" + identical +
                                   " differing=" + differing);
                if (differing > 0)
                    builder.AppendLine("READ: the difference is ALREADY in the coarse buffer, before soften and " +
                                       "upscale. The paint decision at the boundary is the owner.");
                else if (compared > 0)
                    builder.AppendLine("READ: the coarse buffers AGREE at the boundary. The difference is " +
                                       "introduced by the soften or the upscale, not by the paint.");
            }

            return builder.ToString();
        }

        private static string Describe(float[] weights)
        {
            if (weights == null)
                return "(all <=0.02)";
            var text = new System.Text.StringBuilder();
            for (var l = 0; l < weights.Length; l++)
            {
                if (weights[l] <= 0.02f)
                    continue;
                text.Append(" L").Append(l).Append('=').Append(weights[l].ToString("F3"));
            }

            return text.Length == 0 ? "(all <=0.02)" : text.ToString();
        }

        /// <summary>
        ///     Compares whether the two columns carry the same SET of layers. Retained for the presence question
        ///     only - see <see cref="SummarizeCoarseBoundary"/> for why presence alone is NOT sufficient: the
        ///     upscale RENORMALIZES, so two columns holding the same layers with different weight SUMS produce
        ///     different final weights. The first version of this comparison checked presence only, found 98/98
        ///     "identical", and would have closed the wrong door.
        /// </summary>
        private static bool SameComposition(float[] a, float[] b)
        {
            var countA = CountPresent(a);
            var countB = CountPresent(b);
            if (countA != countB)
                return false;
            if (a == null || b == null)
                return a == b;
            for (var l = 0; l < a.Length && l < b.Length; l++)
            {
                var pa = a[l] > 0.02f;
                var pb = b[l] > 0.02f;
                if (pa != pb)
                    return false;
            }

            return true;
        }

        private static float SumWeights(float[] weights)
        {
            if (weights == null)
                return 0f;
            var sum = 0f;
            for (var l = 0; l < weights.Length; l++)
                sum += weights[l];
            return sum;
        }

        /// <summary>
        ///     The magnitude comparison the presence check could not make. Reports each boundary row's weight SUM
        ///     on both sides and the largest per-layer difference, then the counts. A sum that differs across the
        ///     join is a renormalisation discontinuity: the upscale divides by the sum, so equal layer sets with
        ///     unequal sums land on different final weights - which is exactly a hard cut with no field involved.
        /// </summary>
        public static string SummarizeCoarseBoundary(int tileA, int tileB, int fromRow, int toRow)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("COARSE-BOUNDARY-SUMS v1 sampledUtc=" + DateTime.UtcNow.ToString("O"));
            builder.AppendLine("A=" + tileA + " last column vs B=" + tileB + " first column");
            lock (CoarseBoundaryLock)
            {
                if (CoarseBoundaryRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - no coarse boundary captured.");
                    return builder.ToString();
                }

                var compared = 0;
                var maxSumDelta = 0f;
                var maxLayerDelta = 0f;
                var maxLayerDeltaIndex = -1;
                var rowsOverSumBar = 0;
                var worstRow = -1;
                for (var row = fromRow; row <= toRow; row++)
                {
                    if (!CoarseBoundaryRows.TryGetValue(((long)tileA << 17) | ((long)row << 1), out var a) ||
                        !CoarseBoundaryRows.TryGetValue(((long)tileB << 17) | ((long)row << 1) | 1L, out var b))
                        continue;

                    compared++;
                    var sumA = SumWeights(a.Weights);
                    var sumB = SumWeights(b.Weights);
                    var sumDelta = Mathf.Abs(sumA - sumB);
                    if (sumDelta > maxSumDelta)
                    {
                        maxSumDelta = sumDelta;
                        worstRow = a.Row;
                    }

                    if (sumDelta > 0.10f)
                        rowsOverSumBar++;

                    if (a.Weights == null || b.Weights == null)
                        continue;
                    for (var l = 0; l < a.Weights.Length && l < b.Weights.Length; l++)
                    {
                        var delta = Mathf.Abs(a.Weights[l] - b.Weights[l]);
                        if (delta <= maxLayerDelta)
                            continue;
                        maxLayerDelta = delta;
                        maxLayerDeltaIndex = l;
                    }
                }

                builder.AppendLine("coarse rows compared=" + compared);
                builder.AppendLine("max |sumA - sumB| = " + maxSumDelta.ToString("F4") +
                                   " (at coarse row " + worstRow + ")");
                builder.AppendLine("rows with |sumA - sumB| > 0.10 = " + rowsOverSumBar);
                builder.AppendLine("max per-layer |A - B| = " + maxLayerDelta.ToString("F4") +
                                   " at L" + maxLayerDeltaIndex);
                builder.AppendLine("READ: a large sum difference with the SAME layer set means the two sides hold");
                builder.AppendLine("      the same surfaces at different total weight. The upscale RENORMALIZES,");
                builder.AppendLine("      so that lands as a hard weight step in the final alphamap even though");
                builder.AppendLine("      the paint chose the same layers - a normalisation seam, not a paint seam.");
            }

            return builder.ToString();
        }

        private static int CountPresent(float[] weights)
        {
            if (weights == null)
                return 0;
            var count = 0;
            for (var l = 0; l < weights.Length; l++)
            {
                if (weights[l] > 0.02f)
                    count++;
            }

            return count;
        }

        // The record-application capture that used to live here MOVED, and was corrected, into
        // WorldSurfacePainter.BoundaryLedger.cs. It keyed on (tile, row, edge) with no COLUMN, so a tile's four
        // boundary columns shared one slot and its printed lists mixed four different columns - which read as
        // "the same record is applied at a different scale on the two sides" and was not comparable evidence.
        // It also stored 32-bit string hashes, which cannot tell two records apart if they collide when the
        // question being asked is whether the two sides applied the same record.

        /// <summary>
        ///     Records the beach decision for the texel currently being painted, for the east band only.
        /// </summary>
        /// <remarks>
        ///     BOUNDARY TEXEL ONLY, on each side, and this is a correction. The first version recorded every
        ///     column in the band and simply overwrote, so whichever column finished last won - which under the
        ///     parallel row loop is arbitrary. It then read as `A worldX=998.05 vs B worldX=1013.67` with
        ///     `ed 998 vs 1013`, and the 15 m difference in edge distance looked like a bug when it was simply
        ///     the 15.6 m between those two columns. Comparing two texels that are 15 m apart and calling the
        ///     difference a seam is the same mistake this lane has now made three times.
        ///     <para>
        ///     A tile's boundary texel is the LAST coarse column on its east side and the FIRST on its west
        ///     side, so those are the only two recorded, and the pair they form is 3.9 m apart.
        ///     </para>
        /// </remarks>
        public static void CaptureDecisionRow(
            float coastalT, bool forceBeachSand, bool onEdgeBand, bool nearOcean, bool groundHasGrass,
            string dominantId, float edgeDist, float waterDist, int landformColumn,
            float worldX, float worldZ, int cellZ)
        {
            var tileId = _currentPaintTileId;
            if (tileId < 0)
                return;

            var cellX = _currentPaintCellX;
            if (cellX < 0 || _currentPaintWidth <= 0)
                return;

            var isEastBoundary = cellX == _currentPaintWidth - 1;
            var isWestBoundary = cellX == 0;
            if (!isEastBoundary && !isWestBoundary)
                return;

            var key = ((long)tileId << 17) | ((long)cellZ << 1) | (isWestBoundary ? 1L : 0L);
            lock (DecisionRowLock)
            {
                DecisionRows[key] = new DecisionRow(
                    coastalT, edgeDist, waterDist, landformColumn,
                    forceBeachSand ? 1 : 0, onEdgeBand ? 1 : 0, nearOcean ? 1 : 0, groundHasGrass ? 1 : 0,
                    worldX, worldZ,
                    (int)HashString(dominantId));
            }
        }

        // ---- field-phase capture: WHICH classification cell the texel sampled, and what it held ----
        //
        // The seam at X=1000 lands exactly on a landform/biome field cell edge (16 m cells, origin at the world
        // bounds' min: (1000 - (-200)) / 16 = 75.000). So the last texel of one tile samples field cell 74 and
        // the first texel of the other samples cell 75. That is only a BUG if those two cells actually hold
        // different classifications - a cell edge occurs everywhere in the world and is normally invisible.
        // This records the cell index and its dominant biome at the boundary so the question is answered by
        // measurement instead of assumed. It must be captured HERE, inside the bake: Artifacts.Biomes is null
        // by the time any probe runs, so a probe cannot read the field itself.

        private readonly struct FieldPhase
        {
            public readonly int CellX;
            public readonly int CellZ;
            public readonly int DominantHash;
            public readonly float Slope;

            public FieldPhase(int cellX, int cellZ, int dominantHash, float slope)
            {
                CellX = cellX;
                CellZ = cellZ;
                DominantHash = dominantHash;
                Slope = slope;
            }
        }

        private static readonly object FieldPhaseLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, FieldPhase> FieldPhases = new();

        /// <summary>Records the classification cell a boundary texel sampled, for BOTH edge bands.</summary>
        /// <remarks>
        ///     BOTH bands, not just the east one. The first version captured only the east band and then
        ///     compared two tiles' east edges - which for west-east neighbours are 1000 m apart and not adjacent
        ///     at all, so every row "differed" and the output was meaningless. The pair that actually touches is
        ///     A's EAST texel against B's WEST texel, so both edges have to be recorded to compare them.
        /// </remarks>
        public static void CaptureFieldPhase(int cellX, int cellZ, BiomeField biomes, int cell)
        {
            var tileId = _currentPaintTileId;
            if (tileId < 0 || biomes == null || cell < 0 || cell >= biomes.DominantBiomeIndex.Length)
                return;

            var paintX = _currentPaintCellX;
            if (paintX < 0 || _currentPaintWidth <= 0)
                return;

            var edgeDepthEast = _currentPaintWidth - 1 - paintX;
            var isEast = edgeDepthEast >= 0 && edgeDepthEast < SeamCaptureBand;
            var isWest = paintX < SeamCaptureBand;
            if (!isEast && !isWest)
                return;

            var row = _currentPaintCellZ;
            if (row < 0)
                return;

            var dominantIndex = biomes.DominantBiomeIndex[cell];
            string stableId = null;
            if (dominantIndex >= 0 && dominantIndex < biomes.BiomeStableIds.Length)
                stableId = biomes.BiomeStableIds[dominantIndex];
            // DominantBiomeIndex is initialised to -1 and only the classifier fills it. Fall back to the weights
            // so an unset index cannot masquerade as "the two cells agree" - a false negative that would read as
            // exonerating the classification field.
            if (stableId == null)
                biomes.TryGetDominantStableId(cell, out stableId);

            var key = ((long)tileId << 17) | ((long)row << 1) | (isWest ? 1L : 0L);
            lock (FieldPhaseLock)
            {
                FieldPhases[key] = new FieldPhase(
                    cellX, cellZ, (int)HashString(stableId),
                    cell < biomes.Slope.Length ? biomes.Slope[cell] : 0f);
            }
        }

        /// <summary>
        ///     Compares the field cell that tile A's EAST boundary texel sampled against the one tile B's WEST
        ///     boundary texel sampled - the pair that actually touches across the seam - and reports how often
        ///     the two cells disagree about the dominant biome. That count is the whole question: if the cells
        ///     agree, the classification is exonerated and the painter owns the seam.
        /// </summary>
        public static string DescribeFieldPhase(int tileA, int tileB, int fromRow, int toRow)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("FIELD-PHASE v2 sampledUtc=" + DateTime.UtcNow.ToString("O"));
            builder.AppendLine("tileA=" + tileA + " EAST edge vs tileB=" + tileB +
                               " WEST edge (the pair that touches); rows " + fromRow + ".." + toRow);
            lock (FieldPhaseLock)
            {
                if (FieldPhases.Count == 0)
                {
                    builder.AppendLine("EMPTY - no field phase captured (the bake did not run with this build).");
                    return builder.ToString();
                }

                var compared = 0;
                var sameCell = 0;
                var dominantDiffers = 0;
                var cellGapTotal = 0;
                for (var row = fromRow; row <= toRow; row++)
                {
                    if (!FieldPhases.TryGetValue(((long)tileA << 17) | ((long)row << 1), out var a) ||
                        !FieldPhases.TryGetValue(((long)tileB << 17) | ((long)row << 1) | 1L, out var b))
                        continue;

                    compared++;
                    if (a.CellX == b.CellX && a.CellZ == b.CellZ)
                        sameCell++;
                    else
                        cellGapTotal += Mathf.Abs(a.CellX - b.CellX);
                    if (a.DominantHash != b.DominantHash)
                        dominantDiffers++;
                }

                if (compared == 0)
                {
                    builder.AppendLine("no rows had BOTH an east record for A and a west record for B.");
                    return builder.ToString();
                }

                builder.AppendLine("rows compared=" + compared +
                                   " sampledSameFieldCell=" + sameCell +
                                   " dominantBiomeDIFFERS=" + dominantDiffers +
                                   " meanCellGap=" + (cellGapTotal / (float)Mathf.Max(1, compared - sameCell))
                                       .ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                builder.AppendLine("read: the boundary texels are ~1.95 m apart and the field cell is 16 m, so");
                builder.AppendLine("      they usually land in ADJACENT cells. dominantBiomeDIFFERS high means");
                builder.AppendLine("      the two adjacent cells really do disagree => the classification field");
                builder.AppendLine("      owns the seam. Near zero => the painter owns it.");
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Dumps the per-row ledger for the named tiles. <paramref name="onlyDisagreeingRows"/> restricts it
        ///     to rows where the two tiles' recorded decisions differ, which is the question being asked.
        /// </summary>
        public static string DescribeDecisionRows(int tileA, int tileB, int fromRow, int toRow)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("DECISION-ROWS v1 sampledUtc=" + DateTime.UtcNow.ToString("O"));
            builder.AppendLine("tileA=" + tileA + " tileB=" + tileB + " rows " + fromRow + ".." + toRow);
            builder.AppendLine("row | A: forceBeach onEdge nearOcean grass coastalT edgeDist waterDist lfCol domHash" +
                               " | B: same");
            lock (DecisionRowLock)
            {
                if (DecisionRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - no decision row captured.");
                    return builder.ToString();
                }

                var disagreements = 0;
                for (var row = fromRow; row <= toRow; row++)
                {
                    // A's EAST edge against B's WEST edge - the pair that actually touches. Keying by (tile,row)
                    // alone silently mixed the two edges and compared texels 1000m apart, which is the same
                    // class of error the field-phase capture already had to be fixed for.
                    if (!DecisionRows.TryGetValue(((long)tileA << 17) | ((long)row << 1), out var a) ||
                        !DecisionRows.TryGetValue(((long)tileB << 17) | ((long)row << 1) | 1L, out var b))
                        continue;

                    var differs = a.ForceBeach != b.ForceBeach || a.OnEdgeBand != b.OnEdgeBand ||
                                  a.NearOcean != b.NearOcean || a.GroundHasGrass != b.GroundHasGrass ||
                                  a.LandformColumn != b.LandformColumn || a.DominantHash != b.DominantHash;
                    if (differs)
                        disagreements++;

                    builder.Append(row.ToString().PadLeft(4)).Append(" | ")
                        .Append("worldX=").Append(a.WorldX.ToString("F2")).Append(' ')
                        .Append("grass=").Append(a.GroundHasGrass)
                        .Append(" lfCol=").Append(a.LandformColumn)
                        .Append(" wd=").Append(a.WaterDist.ToString("F0"))
                        .Append(" ed=").Append(a.EdgeDist.ToString("F0"))
                        .Append(" dom=").Append(a.DominantHash)
                        .Append(" | ")
                        .Append("worldX=").Append(b.WorldX.ToString("F2")).Append(' ')
                        .Append("grass=").Append(b.GroundHasGrass)
                        .Append(" lfCol=").Append(b.LandformColumn)
                        .Append(" wd=").Append(b.WaterDist.ToString("F0"))
                        .Append(" ed=").Append(b.EdgeDist.ToString("F0"))
                        .Append(" dom=").Append(b.DominantHash);
                    if (differs)
                        builder.Append("   <-- DIFFERS");
                    builder.AppendLine();
                }

                builder.AppendLine("rows whose decisions DIFFER = " + disagreements);
            }

            return builder.ToString();
        }

        /// <summary>Records the row about to be painted, so a deposit can be placed relative to the east edge.</summary>
        public static void SetAttributionRow(int cellZ) => _currentPaintCellZ = cellZ;

        public static void EndAttributionCapture() => _currentPaintTileId = -1;

        public static void ResetAttributionCapture()
        {
            lock (AttributionLock)
                AttributionCaptured.Clear();
        }

        /// <summary>
        ///     Reads back what the capture holds, as (tileId, edgeDepth, path, layer, count) rows.
        ///     Read-only and cheap: it copies a dictionary of a few hundred entries, so it is safe to call from
        ///     an MCP request. The WORK of attribution happens during the bake, not here.
        /// </summary>
        public static string DescribeAttributionCapture()
        {
            var builder = new System.Text.StringBuilder();
            lock (AttributionLock)
            {
                builder.AppendLine("captured (tile,edgeDepthFromEast,path,layer,count) rows=" + AttributionCaptured.Count);
                if (AttributionCaptured.Count == 0)
                {
                    builder.AppendLine("EMPTY - the capture never armed. A seam question cannot be answered from this.");
                    return builder.ToString();
                }

                var keys = new System.Collections.Generic.List<long>(AttributionCaptured.Keys);
                keys.Sort();
                for (var i = 0; i < keys.Count; i++)
                {
                    var key = keys[i];
                    var layer = (int)(key & 0xFFFF);
                    var path = (int)((key >> 16) & 0xFF);
                    var edgeDepth = (int)((key >> 24) & 0xFFFF) - 1;
                    var tileId = (int)(key >> 40);
                    builder.Append("tile=").Append(tileId)
                        .Append(" edge=").Append(edgeDepth)
                        .Append(' ').Append((PaintWritePath)path)
                        .Append(" L").Append(layer)
                        .Append('=').Append(AttributionCaptured[key])
                        .AppendLine();
                }
            }

            return builder.ToString();
        }

        private void ResetWriteAttribution(int layerCount)
        {
            var needed = WritePathCount * Mathf.Max(1, layerCount);
            var fresh = new long[needed];
            // Swap rather than clear: a worker from a previous session could still be mid-increment.
            Interlocked.Exchange(ref _writeAttribution, fresh);
        }

        /// <summary>
        ///     Writes the per-path attribution to <c>artifacts/paint-attribution.txt</c> so it can be read
        ///     with local file tools rather than scraped out of Editor.log.
        /// </summary>
        private void WriteAttributionReport(string context)
        {
#if UNITY_EDITOR
            var matrix = _writeAttribution;
            if (matrix == null)
                return;
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var dir = Path.Combine(root != null ? root.FullName : Application.dataPath, "artifacts");
                Directory.CreateDirectory(dir);
                var perPath = matrix.Length / WritePathCount;
                var builder = new System.Text.StringBuilder();
                builder.AppendLine("context=" + context);
                builder.AppendLine("Each row is a top-level accumulation path; each entry counts TEXEL DEPOSITS.");
                builder.AppendLine("Rows now cover the direct-write painters too (CoastalBlend, QuayStamp).");
                builder.AppendLine();
                for (var p = 0; p < WritePathCount; p++)
                {
                    builder.AppendLine("PATH " + (PaintWritePath)p);
                    var any = false;
                    for (var layer = 0; layer < perPath; layer++)
                    {
                        var count = matrix[p * perPath + layer];
                        if (count == 0)
                            continue;
                        any = true;
                        builder.AppendLine("    " + layer + ":" + ResolveLayerSemanticName(layer) + " = " + count);
                    }

                    if (!any)
                        builder.AppendLine("    (nothing)");
                }

                File.WriteAllText(Path.Combine(dir, "paint-attribution.txt"), builder.ToString());
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[WorldSurfacePainter] attribution report failed: " + exception.Message);
            }
#endif
        }
    }
}
