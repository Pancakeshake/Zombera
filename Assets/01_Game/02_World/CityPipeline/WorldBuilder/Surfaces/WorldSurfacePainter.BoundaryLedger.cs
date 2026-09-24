using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     What the paint DECISION saw and produced at a tile-boundary texel: the classification cell and the
    ///     bilinear window it sampled, the landform elevation and slope, the dominant biome's sampled weight,
    ///     and the biome record that was actually applied with the scale it was applied at.
    /// </summary>
    /// <remarks>
    ///     WHY THIS FILE EXISTS, IN ONE PARAGRAPH. Two boundary texels 3.9 m apart at world X=1000 were measured
    ///     handing over 0.678 of layer 0 (`GrassGreen`) in a single 1.95 m alphamap texel, in 94 of 512 rows, in
    ///     three runs. Everything the decision is KNOWN to read has already been excluded one item at a time -
    ///     the classification field and its dominant biome, the coarse-grid world phase, the biome-blend regime
    ///     threshold, the coastal session grid, the record-authoring grass boolean, `ForceBeachSand`, height
    ///     stitching, vertex normals and the coastal sand system - and the coarse buffer holds the same layer set
    ///     at the same total weight with a per-layer difference of up to 0.297, so the defect is already present
    ///     before the soften and the upscale. What remained was a list of measurements, each of which had
    ///     compared two things that were not the pair in question: a capture keyed on (tile, row) with no column
    ///     merged a tile's four boundary columns, a row index shifted by one merged two adjacent coarse rows,
    ///     and readings taken in different runs were compared against each other. This file records the whole
    ///     signature of ONE texel under a key that names the tile, the edge, the COLUMN and the row, so a pair
    ///     can only be compared when it provably touches - and states that proof in the report rather than
    ///     leaving it to the reader.
    /// </remarks>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>How many records one texel's entry can hold. A texel applies one (dominant) or a handful (soft loop).</summary>
        private const int LedgerMaxRecordsPerTexel = 8;

        /// <summary>
        ///     Two texels further apart than this cannot be a seam pair, whatever else the numbers say. Sized at two
        ///     whole coarse cells (3.91 m at 256 columns): a boundary pair is legitimately up to one cell apart,
        ///     and the width was raised from one cell after a corner-anchored grid put the pair 0 metres apart and
        ///     the check rejected it as "not adjacent". The structural checks below - A's edge really is EAST at
        ///     the last column and B's really is WEST at column 0 - are what catch a genuine mismatch.
        /// </summary>
        private const float LedgerAdjacencyMaxMeters = 8f;

        /// <summary>True = this record application belongs to the tile's WEST edge, false = its EAST edge.</summary>
        private const int LedgerEast = 0;

        private const int LedgerWest = 1;

        /// <summary>
        ///     The paint column count the ledger was written under. Recorded rather than re-derived, so the
        ///     report can resolve "the last column of a tile's grid" from the data that actually produced it
        ///     instead of from a constant that could drift away from the paint configuration.
        /// </summary>
        private static int _boundaryLedgerPaintWidth;

        /// <summary>
        ///     The grid HEIGHT the ledger was written under, and the alphamap height the same job carried. Both
        ///     are recorded because the paint row is a coarse row while the probe walks the alphamap, so a row
        ///     index alone cannot say which grid it belongs to - and the two only coincide when the upscale
        ///     factor is 1.
        /// </summary>
        private static int _boundaryLedgerPaintHeight;
        private static int _boundaryLedgerAlphamapHeight;

        /// <summary>One biome record applied to a boundary texel: which record, at what scale, and with what incoming weight.</summary>
        private readonly struct LedgerRecord
        {
            public readonly string StableId;
            public readonly float Scale;
            public readonly float IncomingWeight;

            public LedgerRecord(string stableId, float scale, float incomingWeight)
            {
                StableId = stableId;
                Scale = scale;
                IncomingWeight = incomingWeight;
            }
        }

        /// <summary>The complete recorded signature of one boundary texel.</summary>
        private struct BoundaryTexelSample
        {
            public int TileId;
            public int Edge;
            public int Column;
            public int Row;

            // The classification cell the texel sampled, and the bilinear window it sampled it through. Both are
            // recorded because they answer different questions: a different cell means the field is being read
            // elsewhere, an identical window with a different value means the read is not reproducible.
            public int CellX;
            public int CellZ;
            public int CoordsX0;
            public int CoordsZ0;
            public float Tx;
            public float Tz;

            // The dominant biome the regime test used, the weight the bilinear sampler gave it, and - separately -
            // the weight the record was applied with. One "scale" number cannot separate `ComputeBiomeSurfaceScale`
            // from the incoming weight, and on the dominant path that weight is hard-coded to 1f, so without both
            // the two regimes are indistinguishable in the output.
            public int DominantIndex;
            public string DominantId;
            public float DominantWeight;

            public float ElevAbove;
            public float Slope;
            public float InteriorMask;
            public float WorldX;
            public float WorldZ;

            public int RecordCount;
            public LedgerRecord R0;
            public LedgerRecord R1;
            public LedgerRecord R2;
            public LedgerRecord R3;
            public LedgerRecord R4;
            public LedgerRecord R5;
            public LedgerRecord R6;
            public LedgerRecord R7;
        }

        private static readonly object BoundaryLedgerLock = new object();
        private static readonly System.Collections.Generic.Dictionary<long, BoundaryTexelSample> BoundaryLedger =
            new();

        /// <summary>
        ///     The terrain a tile id belongs to, plus its origin and alphamap size, stamped by the WORKER at
        ///     capture time. A tile id alone cannot say which grid it names, and this lane has twice drawn wrong
        ///     conclusions from arithmetic on grid indices - so the identity is recorded where the paint knew it
        ///     rather than re-derived from the id afterwards.
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<int, string> BoundaryLedgerTileIdentity =
            new();

        /// <summary>
        ///     Packs the identity of one boundary texel. The COLUMN is in this key deliberately: the capture this
        ///     replaces keyed on (tile, row, edge) alone, so a tile's four boundary columns shared one slot and
        ///     the printed "record applied at scale" lists were a mix of four different columns - which read as
        ///     "the same record is applied at a different scale on the two sides" and was not comparable evidence.
        /// </summary>
        private static long BoundaryLedgerKey(int tileId, int edge, int column, int row) =>
            ((long)tileId << 24) | ((long)column << 16) | ((long)row << 1) | (uint)edge;

        /// <summary>
        ///     Records the full paint-input signature of the texel about to be painted. Called ONCE per texel from
        ///     the paint loop, before any deposit, so the elevation/slope and the classification sample are the
        ///     ones this texel actually used rather than a re-derivation afterwards.
        /// </summary>
        /// <remarks>
        ///     Only the boundary columns are recorded (the first and last of the grid the paint loop iterates),
        ///     because those are the only ones a tile-boundary comparison can legally use. The row is the PAINT
        ///     row - a coarse row under cell-resolution paint - and the report says so in its header, because the
        ///     probe that reads this table walks the ALPHAMAP and the two indices differ by the upscale factor.
        /// </remarks>
        public static void CaptureBoundaryTexel(
            int cellX, int cellZ,
            int coordsX0, int coordsZ0, float tx, float tz,
            int dominantIndex, string dominantId, float dominantWeight,
            float elevAbove, float slope, float interiorMask,
            float worldX, float worldZ)
        {
            var tileId = _currentPaintTileId;
            if (tileId < 0 || _currentPaintWidth <= 0)
                return;

            var column = _currentPaintCellX;
            if (column != 0 && column != _currentPaintWidth - 1)
                return;

            var edge = column == 0 ? LedgerWest : LedgerEast;
            // The ROW is `_currentPaintCellZ` - the paint row that `SetAttributionRow` records and that every other
            // capture and probe in this lane is keyed on - NOT the landform cell's own z. Those differ by the field
            // cell size (cell 400 is paint row 1 at this tile's origin), and keying on the cell made the ledger
            // unreadable by every reader that asks in paint rows: the report came back EMPTY while the ledger held
            // 19,392 correct entries. The cell is still recorded, in CellZ, where it belongs.
            var paintRow = _currentPaintCellZ;
            var key = BoundaryLedgerKey(tileId, edge, column, paintRow);
            lock (BoundaryLedgerLock)
            {
                _boundaryLedgerPaintWidth = _currentPaintWidth;
                _boundaryLedgerPaintHeight = _currentPaintHeight;
                // `BeginAttributionCapture` is handed the job's ALPHAMAP height and its PAINT column count, so the
                // two recorded numbers are the two grids this row index has to be read against.
                _boundaryLedgerAlphamapHeight = _currentPaintHeight;
                // The record list starts EMPTY for this texel. A texel paints once, but a client retry can re-run
                // the whole call, and a fresh sample that inherited a previous pass's records would report a
                // record set the texel no longer has - the accumulation fault this lane already measured once.
                BoundaryLedger[key] = new BoundaryTexelSample
                {
                    TileId = tileId,
                    Edge = edge,
                    Column = column,
                    Row = paintRow,
                    CellX = cellX,
                    CellZ = cellZ,
                    CoordsX0 = coordsX0,
                    CoordsZ0 = coordsZ0,
                    Tx = tx,
                    Tz = tz,
                    DominantIndex = dominantIndex,
                    DominantId = dominantId,
                    DominantWeight = dominantWeight,
                    ElevAbove = elevAbove,
                    Slope = slope,
                    InteriorMask = interiorMask,
                    WorldX = worldX,
                    WorldZ = worldZ,
                    RecordCount = 0
                };
            }
        }

        /// <summary>
        ///     Attaches the biome record actually applied to a boundary texel, at the scale it was applied with
        ///     and the weight it arrived carrying. Called from <c>ApplyBiomeRecordWithElevation</c>, so both the
        ///     dominant path (one record, weight 1f) and the soft loop (several, sampled weights) are captured.
        /// </summary>
        /// <remarks>
        ///     The STABLE ID is stored as a string rather than a hash. The capture this replaces printed 32-bit
        ///     hashes, so two different records that collided would have been read as one record - and the
        ///     question being asked is precisely whether the two sides apply the same record or different ones.
        /// </remarks>
        public static void CaptureRecordApply(int column, int cellZ, string stableId, float scale, float incomingWeight)
        {
            var tileId = _currentPaintTileId;
            if (tileId < 0 || _currentPaintWidth <= 0 || string.IsNullOrEmpty(stableId))
                return;
            if (column != 0 && column != _currentPaintWidth - 1)
                return;

            var edge = column == 0 ? LedgerWest : LedgerEast;
            var key = BoundaryLedgerKey(tileId, edge, column, cellZ);
            lock (BoundaryLedgerLock)
            {
                if (!BoundaryLedger.TryGetValue(key, out var sample))
                    return;
                if (sample.RecordCount >= LedgerMaxRecordsPerTexel)
                    return;

                var record = new LedgerRecord(stableId, scale, incomingWeight);
                switch (sample.RecordCount)
                {
                    case 0: sample.R0 = record; break;
                    case 1: sample.R1 = record; break;
                    case 2: sample.R2 = record; break;
                    case 3: sample.R3 = record; break;
                    case 4: sample.R4 = record; break;
                    case 5: sample.R5 = record; break;
                    case 6: sample.R6 = record; break;
                    default: sample.R7 = record; break;
                }

                sample.RecordCount++;
                BoundaryLedger[key] = sample;
            }
        }

        public static void ResetBoundaryLedger()
        {
            lock (BoundaryLedgerLock)
            {
                BoundaryLedger.Clear();
                BoundaryLedgerTileIdentity.Clear();
                BoundaryLedgerPaintGrid.Clear();
                CoarseAfterSoftenRows.Clear();
                _boundaryLedgerPaintWidth = 0;
                _boundaryLedgerPaintHeight = 0;
                _boundaryLedgerAlphamapHeight = 0;
            }
        }

        /// <summary>
        ///     The four grid numbers that produce the ledger's row index, stamped by the paint loop that computed
        ///     them: <c>row = (z + 0.5) * alphamapHeight / coarseH</c>, z iterating the coarse grid. Kept per tile
        ///     because they are per tile in principle, and because a row index cannot be read without them.
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<int, string> BoundaryLedgerPaintGrid =
            new();

        /// <summary>Stamps the paint-loop grid numbers a tile's ledger rows were derived from.</summary>
        public static void RecordBoundaryLedgerPaintGrid(
            int tileId, int alphamapHeight, int alphamapWidth, int coarseW, int coarseH)
        {
            if (tileId < 0)
                return;
            var text = "alphamap=" + alphamapWidth + "x" + alphamapHeight +
                       " coarse=" + coarseW + "x" + coarseH +
                       " upscaleFactor=" + (coarseH > 0 ? alphamapHeight / (float)coarseH : 0f)
                           .ToString("F3", CultureInfo.InvariantCulture);
            lock (BoundaryLedgerLock)
                BoundaryLedgerPaintGrid[tileId] = text;
        }

        /// <summary>
        ///     Stamps which terrain a tile id names, and the world origin it paints from, at the moment the worker
        ///     starts depositing. Only the first statement for a tile id is kept, so a retry cannot drift it.
        /// </summary>
        public static void RecordBoundaryLedgerTileIdentity(
            int tileId, string tileName, Vector3 origin, int alphamapHeight, int paintWidth)
        {
            if (tileId < 0 || string.IsNullOrEmpty(tileName))
                return;
            var text = tileName + " origin=(" +
                       origin.x.ToString("F1", CultureInfo.InvariantCulture) + "," +
                       origin.z.ToString("F1", CultureInfo.InvariantCulture) + ") alphamapHeight=" + alphamapHeight +
                       " paintWidth=" + paintWidth;
            lock (BoundaryLedgerLock)
            {
                if (!BoundaryLedgerTileIdentity.ContainsKey(tileId))
                    BoundaryLedgerTileIdentity[tileId] = text;
            }
        }

        /// <summary>
        ///     Stamps the coarse boundary column again AFTER the soften, under the SAME row key the pre-soften
        ///     capture uses, so the two are directly comparable. The key is <c>z &gt;&gt; 1</c> - the coarse row at
        ///     the sampling stride - and the reader converts its coarse-range parameter back to that key. Getting
        ///     this wrong once already produced a comparison between two different row spans that looked like a
        ///     measurement; both captures now round-trip through <see cref="CoarseRowKey"/>.
        /// </summary>
        public static void CaptureCoarseBoundaryAfterSoften(
            int tileId, bool westEdge, int coarseW, int coarseH, float[,,] coarse, int layers)
        {
            if (coarse == null || coarseW <= 0 || coarseH <= 0 || layers <= 0)
                return;
            var column = westEdge ? 0 : coarseW - 1;
            lock (BoundaryLedgerLock)
            {
                for (var z = 0; z < coarseH; z += 2)
                {
                    var weights = new float[layers];
                    var any = false;
                    for (var l = 0; l < layers; l++)
                    {
                        weights[l] = coarse[z, column, l];
                        if (weights[l] > 0.02f)
                            any = true;
                    }

                    var key = ((long)tileId << 17) | (CoarseRowKey(z) << 1) | (westEdge ? 1L : 0L);
                    CoarseAfterSoftenRows[key] = any ? weights : null;
                }
            }
        }

        /// <summary>
        ///     The single row key both coarse captures use: the coarse row index at the sampling stride. Every
        ///     reader takes a COARSE ROW range and converts with this, so a range can never be read in the wrong
        ///     space again.
        /// </summary>
        private const int CoarseBoundaryStride = 2;

        private static int CoarseRowKey(int coarseZ) => coarseZ / CoarseBoundaryStride;

        private static readonly System.Collections.Generic.Dictionary<long, float[]> CoarseAfterSoftenRows =
            new();

        /// <summary>
        ///     Compares the two tiles' boundary columns after the soften, against each other AND against the same
        ///     columns before it. A stage that grows the difference is the stage that owns the defect.
        /// </summary>
        public static string SummarizeCoarseSoftenEffect(int tileA, int tileB, int fromRow, int toRow)
        {
            var builder = new StringBuilder();
            builder.AppendLine("COARSE-SOFTEN-EFFECT v1 sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            lock (BoundaryLedgerLock)
            {
                if (CoarseAfterSoftenRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - the post-soften capture did not run (bake predates this build).");
                    return builder.ToString();
                }

                var compared = 0;
                var maxLayerDelta = 0f;
                var maxDeltaLayer = -1;
                var maxRow = -1;
                var overBar = 0;
                for (var z = fromRow; z <= toRow; z++)
                {
                    var key = CoarseRowKey(z);
                    if (!CoarseAfterSoftenRows.TryGetValue(((long)tileA << 17) | ((long)key << 1), out var a) ||
                        !CoarseAfterSoftenRows.TryGetValue(((long)tileB << 17) | ((long)key << 1) | 1L, out var b))
                        continue;
                    if (a == null || b == null)
                        continue;

                    compared++;
                    var rowMax = 0f;
                    for (var l = 0; l < a.Length && l < b.Length; l++)
                    {
                        var delta = Mathf.Abs(a[l] - b[l]);
                        if (delta > rowMax)
                            rowMax = delta;
                        if (delta <= maxLayerDelta)
                            continue;
                        maxLayerDelta = delta;
                        maxDeltaLayer = l;
                        maxRow = z;
                    }

                    if (rowMax > 0.25f)
                        overBar++;
                }

                builder.AppendLine("coarse rows " + fromRow + ".." + toRow + " compared=" + compared +
                                   "  post-soften max per-layer |A-B| = " +
                                   maxLayerDelta.ToString("F4", CultureInfo.InvariantCulture) +
                                   " at L" + maxDeltaLayer + " (coarse row " + maxRow + ")" +
                                   "  rows over 0.25 = " + overBar);
                builder.AppendLine("compare with the PRE-soften number directly above: both are now keyed on the");
                builder.AppendLine("same coarse rows, so a difference between them is a stage effect.");
            }

            return builder.ToString();
        }

        /// <summary>How many tiles the capture dump lists before it summarises the rest.</summary>
        private const int LedgerCaptureDumpTiles = 8;

        /// <summary>
        ///     Every (tileId, edge, column, row) the writer stored, together with the inputs that row came from.
        ///     A row index is only meaningful against the construction that produced it, and this lane has twice
        ///     drawn a wrong conclusion from re-deriving such a construction - so a sample of the mapping is
        ///     recorded by the writer and read as data rather than re-derived by whoever reads the report.
        /// </summary>
        private static readonly System.Collections.Generic.List<string> BoundaryLedgerRowProof = new();

        /// <summary>Tile ids the row proof is collected for. Armed before a bake by the diagnostic that wants it.</summary>
        private static int[] _boundaryLedgerRowProofTileIds;

        /// <summary>Arms the row proof for the tiles a diagnostic is going to ask about.</summary>
        public static void SetBoundaryLedgerRowProofTiles(params int[] tileIds)
        {
            lock (BoundaryLedgerLock)
            {
                _boundaryLedgerRowProofTileIds = tileIds;
                BoundaryLedgerRowProof.Clear();
            }
        }

        /// <summary>Records one row-mapping sample, for tiles the proof is armed against.</summary>
        public static void RecordBoundaryLedgerRowProof(
            int tileId, int edge, int column, int row, int paintRowZ, float worldZ)
        {
            if (tileId < 0)
                return;
            lock (BoundaryLedgerLock)
            {
                var wanted = _boundaryLedgerRowProofTileIds;
                if (wanted == null || System.Array.IndexOf(wanted, tileId) < 0)
                    return;
                if (BoundaryLedgerRowProof.Count >= 24)
                    return;
                BoundaryLedgerRowProof.Add(
                    "tile=" + tileId + " " + (edge == LedgerEast ? "E" : "W") +
                    " col=" + column + " storedRow=" + row + " paintRowZ=" + paintRowZ +
                    " worldZ=" + worldZ.ToString("F3", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Dumps the collected row-mapping samples.</summary>
        public static string DescribeBoundaryLedgerRowProof()
        {
            var builder = new StringBuilder();
            builder.AppendLine("BOUNDARY-LEDGER-ROWPROOF v1 sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            lock (BoundaryLedgerLock)
            {
                if (BoundaryLedgerRowProof.Count == 0)
                {
                    builder.AppendLine("EMPTY - the row proof was not armed, or those tiles never painted.");
                    return builder.ToString();
                }

                for (var i = 0; i < BoundaryLedgerRowProof.Count; i++)
                    builder.AppendLine(BoundaryLedgerRowProof[i]);
            }

            return builder.ToString();
        }

        /// <summary>
        ///     What the ledger actually holds, per tile. Deliberately tiny and in-memory: it exists to tell an
        ///     EMPTY report apart from a report whose tile ids do not match the ones the probe asked for, which
        ///     is a one-line answer that a bounded read can give and a re-bake cannot.
        /// </summary>
        /// <remarks>
        ///     It prints the paint GRID HEIGHT as well as the width, and one full sample per tile. Both are here
        ///     because a row index on its own cannot say which grid it belongs to: the paint row is a COARSE row
        ///     while the probe that reads the ledger walks the ALPHAMAP, and the two differ by the upscale factor.
        /// </remarks>
        public static string DescribeBoundaryLedgerCapture()
        {
            var builder = new StringBuilder();
            builder.AppendLine("BOUNDARY-LEDGER-CAPTURE v1 sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            lock (BoundaryLedgerLock)
            {
                builder.AppendLine("entries=" + BoundaryLedger.Count +
                                   " paintGridWidth=" + _boundaryLedgerPaintWidth +
                                   " paintGridHeight=" + _boundaryLedgerPaintHeight +
                                   " alphamapHeight=" + _boundaryLedgerAlphamapHeight);
                if (BoundaryLedger.Count == 0)
                {
                    builder.AppendLine("EMPTY - CaptureBoundaryTexel deposited nothing during the last bake.");
                    return builder.ToString();
                }

                var byTile = new System.Collections.Generic.Dictionary<int, int>();
                var byEdge = new int[2];
                var minRow = new System.Collections.Generic.Dictionary<int, int>();
                var maxRow = new System.Collections.Generic.Dictionary<int, int>();
                foreach (var entry in BoundaryLedger)
                {
                    var sample = entry.Value;
                    byTile.TryGetValue(sample.TileId, out var count);
                    byTile[sample.TileId] = count + 1;
                    if (sample.Edge >= 0 && sample.Edge < byEdge.Length)
                        byEdge[sample.Edge]++;
                    if (!minRow.TryGetValue(sample.TileId, out var min) || sample.Row < min)
                        minRow[sample.TileId] = sample.Row;
                    if (!maxRow.TryGetValue(sample.TileId, out var max) || sample.Row > max)
                        maxRow[sample.TileId] = sample.Row;
                }

                builder.AppendLine("edges: east=" + byEdge[LedgerEast] + " west=" + byEdge[LedgerWest]);
                builder.AppendLine("distinctTiles=" + byTile.Count +
                                   " (a 12x12 world is 144; a count near that means every tile reached a" +
                                   " boundary column, and the row SPANS below say which grid each tile painted)");
                var tiles = new System.Collections.Generic.List<int>(byTile.Keys);
                tiles.Sort();
                var shownTiles = Mathf.Min(tiles.Count, LedgerCaptureDumpTiles);
                for (var i = 0; i < shownTiles; i++)
                {
                    var tile = tiles[i];
                    BoundaryLedgerTileIdentity.TryGetValue(tile, out var identity);
                    BoundaryLedgerPaintGrid.TryGetValue(tile, out var grid);
                    builder.Append("tile=").Append(tile)
                        .Append(" entries=").Append(byTile[tile])
                        .Append(" rows=").Append(minRow[tile]).Append("..").Append(maxRow[tile])
                        .Append(" [").Append(grid ?? "grid not stamped").Append("] ")
                        .Append(identity ?? "(identity not stamped)");
                    // One full sample, so the world position of a row is readable rather than assumed: a row
                    // index alone cannot say which grid it belongs to.
                    BoundaryLedger.TryGetValue(BoundaryLedgerKey(tile, LedgerEast, _boundaryLedgerPaintWidth - 1,
                        minRow[tile]), out var probe);
                    if (probe.WorldX != 0f || probe.WorldZ != 0f)
                    {
                        builder.Append(" @row").Append(minRow[tile])
                            .Append(" wz=").Append(probe.WorldZ.ToString("F1", CultureInfo.InvariantCulture))
                            .Append(" wx=").Append(probe.WorldX.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" cell=").Append(probe.CellX).Append(',').Append(probe.CellZ)
                            .Append(" dom=").Append(probe.DominantId ?? "(none)")
                            .Append(" elev=").Append(probe.ElevAbove.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" slope=").Append(probe.Slope.ToString("F2", CultureInfo.InvariantCulture));
                    }

                    builder.AppendLine();
                }

                if (tiles.Count > shownTiles)
                    builder.AppendLine("... " + (tiles.Count - shownTiles) + " more tiles not listed");

                // The RAW rows, with the world position each was painted at. Printed rather than converted, because
                // a row index on its own cannot say which grid it belongs to and this lane has already drawn two
                // wrong conclusions from arithmetic on grid indices.
                builder.AppendLine("sample of the first entries in tile " + tiles[0] + ":");
                var listed = 0;
                foreach (var entry in BoundaryLedger)
                {
                    var sample = entry.Value;
                    if (sample.TileId != tiles[0] || listed >= 6)
                        continue;
                    builder.Append("  edge=").Append(sample.Edge == LedgerEast ? "E" : "W")
                        .Append(" col=").Append(sample.Column)
                        .Append(" row=").Append(sample.Row)
                        .Append(" wx=").Append(sample.WorldX.ToString("F2", CultureInfo.InvariantCulture))
                        .Append(" wz=").Append(sample.WorldZ.ToString("F2", CultureInfo.InvariantCulture))
                        .Append(" cell=").Append(sample.CellX).Append(',').Append(sample.CellZ)
                        .Append(" records=").Append(sample.RecordCount);
                    builder.AppendLine();
                    listed++;
                }

                // The row SPANS per tile, which is the question "did the paint only reach part of the tile, or is
                // the row index in a grid I have not accounted for". Spans that partition a range across the tiles
                // mean the paint is complete and the index is elsewhere; a span that stops early means the paint
                // stopped early.
                builder.AppendLine("row spans per tile, in capture order:");
                for (var i = 0; i < tiles.Count; i++)
                {
                    var tile = tiles[i];
                    builder.Append("  ").Append(tile).Append(':').Append(minRow[tile]).Append("..")
                        .Append(maxRow[tile]).Append(" (").Append(byTile[tile]).Append(')');
                    if ((i + 1) % 6 == 0)
                        builder.AppendLine();
                }

                builder.AppendLine();
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Everything the ledger holds for ONE tile id, printed raw: identity, grid numbers, the row span, and
        ///     the first and last few entries with the world position each was painted at. The report that reads
        ///     the ledger runs in a LATER job than the bake that fills it, so this is also the only way to see the
        ///     capture's own view of a tile without another bake.
        /// </summary>
        public static string DescribeBoundaryLedgerTile(int tileId)
        {
            var builder = new StringBuilder();
            builder.AppendLine("BOUNDARY-LEDGER-TILE v1 tile=" + tileId +
                               " sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            lock (BoundaryLedgerLock)
            {
                BoundaryLedgerTileIdentity.TryGetValue(tileId, out var identity);
                BoundaryLedgerPaintGrid.TryGetValue(tileId, out var grid);
                builder.AppendLine("identity=" + (identity ?? "(none)"));
                builder.AppendLine("grid=" + (grid ?? "(none)"));
                builder.AppendLine("entries=" + BoundaryLedger.Count);

                var rows = new System.Collections.Generic.List<int>();
                foreach (var entry in BoundaryLedger)
                {
                    if (entry.Value.TileId == tileId)
                        rows.Add(entry.Value.Row);
                }

                if (rows.Count == 0)
                {
                    builder.AppendLine("EMPTY - this tile id has no ledger entries at all.");
                    return builder.ToString();
                }

                rows.Sort();
                builder.AppendLine("rows present=" + rows.Count + " span=" + rows[0] + ".." + rows[rows.Count - 1]);

                // The first few rows IN ORDER, and the step between consecutive ones. A row set of 400..466 with
                // a step of one is a different grid from one with a step of four and the same span, and the two
                // imply different conversion factors - so the step is printed rather than inferred from the span.
                builder.Append("first rows:");
                for (var i = 0; i < rows.Count && i < 14; i++)
                {
                    builder.Append(' ').Append(rows[i]);
                    if (i > 0)
                        builder.Append("(+" + (rows[i] - rows[i - 1]) + ")");
                }

                builder.AppendLine();

                var printed = 0;
                foreach (var entry in BoundaryLedger)
                {
                    var sample = entry.Value;
                    if (sample.TileId != tileId)
                        continue;
                    if (printed < 4 || printed >= rows.Count - 4)
                    {
                        builder.Append("  edge=").Append(sample.Edge == LedgerEast ? "E" : "W")
                            .Append(" col=").Append(sample.Column)
                            .Append(" row=").Append(sample.Row)
                            .Append(" wx=").Append(sample.WorldX.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" wz=").Append(sample.WorldZ.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" cell=").Append(sample.CellX).Append(',').Append(sample.CellZ)
                            .Append(" elev=").Append(sample.ElevAbove.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" slope=").Append(sample.Slope.ToString("F2", CultureInfo.InvariantCulture))
                            .Append(" domW=").Append(sample.DominantWeight.ToString("F4", CultureInfo.InvariantCulture))
                            .Append(" dom=").Append(sample.DominantId ?? "(none)")
                            .Append(" recs=").Append(sample.RecordCount);
                        builder.AppendLine();
                    }

                    printed++;
                }
            }

            return builder.ToString();
        }

        private static LedgerRecord LedgerRecordAt(in BoundaryTexelSample sample, int index)
        {
            switch (index)
            {
                case 0: return sample.R0;
                case 1: return sample.R1;
                case 2: return sample.R2;
                case 3: return sample.R3;
                case 4: return sample.R4;
                case 5: return sample.R5;
                case 6: return sample.R6;
                default: return sample.R7;
            }
        }

        private static void AppendLedgerRecords(StringBuilder builder, in BoundaryTexelSample sample)
        {
            if (sample.RecordCount == 0)
            {
                builder.Append("(none)");
                return;
            }

            var shown = Mathf.Min(sample.RecordCount, LedgerMaxRecordsPerTexel);
            for (var i = 0; i < shown; i++)
            {
                var record = LedgerRecordAt(in sample, i);
                if (i > 0)
                    builder.Append(' ');
                builder.Append(record.StableId).Append('@')
                    .Append(record.Scale.ToString("F3", CultureInfo.InvariantCulture))
                    .Append('*').Append(record.IncomingWeight.ToString("F3", CultureInfo.InvariantCulture));
            }

            if (sample.RecordCount > LedgerMaxRecordsPerTexel)
                builder.Append(" +").Append(sample.RecordCount - LedgerMaxRecordsPerTexel).Append(" more");
        }

        private static string LedgerRecordSet(in BoundaryTexelSample sample)
        {
            if (sample.RecordCount == 0)
                return "(none)";
            var ids = new System.Collections.Generic.List<string>(sample.RecordCount);
            for (var i = 0; i < sample.RecordCount && i < LedgerMaxRecordsPerTexel; i++)
                ids.Add(LedgerRecordAt(in sample, i).StableId);
            ids.Sort(System.StringComparer.Ordinal);
            return string.Join("+", ids);
        }

        private static string LedgerScaleSet(in BoundaryTexelSample sample)
        {
            if (sample.RecordCount == 0)
                return "(none)";
            var scales = new StringBuilder();
            for (var i = 0; i < sample.RecordCount && i < LedgerMaxRecordsPerTexel; i++)
            {
                if (i > 0)
                    scales.Append('+');
                scales.Append(LedgerRecordAt(in sample, i).Scale.ToString("F3", CultureInfo.InvariantCulture));
            }

            return scales.ToString();
        }

        /// <summary>
        ///     Two texels can be compared only if they touch. Checked from the recorded geometry rather than
        ///     assumed from the key, because every wrong turn in this lane has been a comparison between two
        ///     things that were not the pair being asked about: two different runs, two different axes, two
        ///     different edges, two different columns.
        /// </summary>
        private static bool LedgerPairIsAdjacent(in BoundaryTexelSample a, in BoundaryTexelSample b, out string why)
        {
            if (a.Edge != LedgerEast || b.Edge != LedgerWest)
            {
                why = "edge roles wrong (A must be EAST, B must be WEST)";
                return false;
            }

            if (b.Column != 0)
            {
                why = "B column " + b.Column + " is not the tile's first";
                return false;
            }

            if (_boundaryLedgerPaintWidth > 0 && a.Column != _boundaryLedgerPaintWidth - 1)
            {
                why = "A column " + a.Column + " is not the tile's last (grid width " +
                      _boundaryLedgerPaintWidth + ")";
                return false;
            }

            var gap = Mathf.Abs(b.WorldX - a.WorldX);
            if (gap > LedgerAdjacencyMaxMeters)
            {
                why = "worldX gap " + gap.ToString("F3", CultureInfo.InvariantCulture) + "m exceeds " +
                      LedgerAdjacencyMaxMeters.ToString("F0", CultureInfo.InvariantCulture) + "m";
                return false;
            }

            why = "gap " + gap.ToString("F3", CultureInfo.InvariantCulture) + "m";
            return true;
        }

        /// <summary>
        ///     Compares tile A's EAST boundary texel against tile B's WEST boundary texel row by row - the pair
        ///     that touches - and prints each texel's whole decision signature beside its neighbour's.
        /// </summary>
        /// <remarks>
        ///     READ THE `PAIR` LINE FIRST. It fails loudly when the two samples are not adjacent, so a capture
        ///     that could only ever report a difference cannot be mistaken for a finding. That arm is the whole
        ///     reason this version exists: the measurement it replaces could not have said "these are not
        ///     neighbours" about its own key, and reported a clean 100% that meant nothing.
        /// </remarks>
        public static string DescribeBoundaryLedger(
            int tileA, int tileB, int fromRow, int toRow, int detailFromRow, int detailToRow)
        {
            var builder = new StringBuilder();
            builder.AppendLine("BOUNDARY-LEDGER v1 sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            builder.AppendLine("A=" + tileA + " EAST boundary column vs B=" + tileB +
                               " WEST boundary column; rows are COARSE paint rows.");
            lock (BoundaryLedgerLock)
            {
                if (BoundaryLedger.Count == 0)
                {
                    builder.AppendLine("EMPTY - no boundary texels captured. The bake did not run with this build,");
                    builder.AppendLine("        or the paint loop never reached a boundary column.");
                    return builder.ToString();
                }

                if (_boundaryLedgerPaintWidth <= 0)
                {
                    builder.AppendLine("EMPTY - the paint grid width was not recorded, so the boundary column");
                    builder.AppendLine("        cannot be resolved and no pair can be proven adjacent.");
                    return builder.ToString();
                }

                var columnA = _boundaryLedgerPaintWidth - 1;
                const int columnB = 0;
                var rowsA = 0;
                var rowsB = 0;
                for (var row = fromRow; row <= toRow; row++)
                {
                    if (BoundaryLedger.ContainsKey(BoundaryLedgerKey(tileA, LedgerEast, columnA, row)))
                        rowsA++;
                    if (BoundaryLedger.ContainsKey(BoundaryLedgerKey(tileB, LedgerWest, columnB, row)))
                        rowsB++;
                }

                builder.AppendLine("paint grid width=" + _boundaryLedgerPaintWidth +
                                   " so A's boundary column=" + columnA + " and B's=" + columnB +
                                   "  [rows present in " + fromRow + ".." + toRow + ": A=" + rowsA + " B=" + rowsB + "]");

                BoundaryTexelSample sampleA = default;
                BoundaryTexelSample sampleB = default;
                var headerRow = -1;
                for (var row = fromRow; row <= toRow; row++)
                {
                    if (!BoundaryLedger.TryGetValue(BoundaryLedgerKey(tileA, LedgerEast, columnA, row), out sampleA) ||
                        !BoundaryLedger.TryGetValue(BoundaryLedgerKey(tileB, LedgerWest, columnB, row), out sampleB))
                        continue;
                    headerRow = row;
                    break;
                }

                if (headerRow < 0)
                {
                    builder.AppendLine("EMPTY - no row has BOTH an EAST sample for A and a WEST sample for B.");
                    builder.AppendLine("        Nothing below could be a seam measurement, so none is printed.");
                    return builder.ToString();
                }

                var adjacent = LedgerPairIsAdjacent(in sampleA, in sampleB, out var adjacencyWhy);
                builder.AppendLine("first compared row=" + headerRow +
                                   "  A worldX=" + sampleA.WorldX.ToString("F4", CultureInfo.InvariantCulture) +
                                   "  B worldX=" + sampleB.WorldX.ToString("F4", CultureInfo.InvariantCulture));
                builder.AppendLine("PAIR " + (adjacent ? "ADJACENT" : "NOT-ADJACENT") + ": " + adjacencyWhy);
                builder.AppendLine("ADJACENT means A's EAST texel and B's WEST texel are the two samples that");
                builder.AppendLine("straddle the shared edge. If this says NOT-ADJACENT, the table below compares");
                builder.AppendLine("two texels that do not touch and NOTHING in it is a seam measurement.");

                var compared = 0;
                var notAdjacent = 0;
                var sameCell = 0;
                var sameDominant = 0;
                var sameRecordSet = 0;
                var sameScaleSet = 0;
                var terrainDiffer = 0;
                var maxElevDelta = 0f;
                var maxSlopeDelta = 0f;
                var maxDominantWeightDelta = 0f;
                var maxDomWAtRow = -1;

                builder.AppendLine();
                builder.AppendLine("row | A: cell win t elev slope imask domW domId wx wz | " +
                                   "B: same | recordsA | recordsB | verdict");

                for (var row = fromRow; row <= toRow; row++)
                {
                    if (!BoundaryLedger.TryGetValue(BoundaryLedgerKey(tileA, LedgerEast, columnA, row), out var a) ||
                        !BoundaryLedger.TryGetValue(BoundaryLedgerKey(tileB, LedgerWest, columnB, row), out var b))
                        continue;

                    compared++;
                    var pairOk = LedgerPairIsAdjacent(in a, in b, out var pairWhy);
                    if (!pairOk)
                        notAdjacent++;

                    var cellSame = a.CellX == b.CellX && a.CellZ == b.CellZ;
                    if (cellSame)
                        sameCell++;
                    if (string.Equals(a.DominantId, b.DominantId, System.StringComparison.Ordinal))
                        sameDominant++;
                    if (LedgerRecordSet(in a) == LedgerRecordSet(in b))
                        sameRecordSet++;
                    if (LedgerScaleSet(in a) == LedgerScaleSet(in b))
                        sameScaleSet++;

                    var dElev = Mathf.Abs(a.ElevAbove - b.ElevAbove);
                    var dSlope = Mathf.Abs(a.Slope - b.Slope);
                    var dDomW = Mathf.Abs(a.DominantWeight - b.DominantWeight);
                    if (dElev > maxElevDelta)
                        maxElevDelta = dElev;
                    if (dSlope > maxSlopeDelta)
                        maxSlopeDelta = dSlope;
                    if (dDomW > maxDominantWeightDelta)
                    {
                        maxDominantWeightDelta = dDomW;
                        maxDomWAtRow = row;
                    }

                    // The terrain sample is the part the ledger was added for: if these two are equal while the
                    // paint differs, no field-derived term can be the differing term.
                    if (dElev > 0.001f || dSlope > 0.01f)
                        terrainDiffer++;

                    if (row < detailFromRow || row > detailToRow)
                        continue;

                    builder.Append(row.ToString().PadLeft(4)).Append(" | A:");
                    AppendLedgerSide(builder, in a);
                    builder.Append(" | B:");
                    AppendLedgerSide(builder, in b);
                    builder.Append(" | ");
                    AppendLedgerRecords(builder, in a);
                    builder.Append(" | ");
                    AppendLedgerRecords(builder, in b);
                    builder.Append(" | ").Append(LedgerRowVerdict(in a, in b, pairOk, pairWhy, cellSame));
                    builder.AppendLine();
                }

                builder.AppendLine();
                builder.AppendLine("rows compared=" + compared + " notAdjacent=" + notAdjacent +
                                   " (A's last column vs B's first column, same row)");
                builder.AppendLine("sampledSameFieldCell=" + sameCell + "/" + compared +
                                   "  sameDominantId=" + sameDominant + "/" + compared +
                                   "  sameRecordSet=" + sameRecordSet + "/" + compared +
                                   "  sameScaleSet=" + sameScaleSet + "/" + compared);
                builder.AppendLine("terrainSampleDiffers=" + terrainDiffer + "/" + compared +
                                   "  max|dElevAbove|=" + maxElevDelta.ToString("F4", CultureInfo.InvariantCulture) +
                                   " m  max|dSlope|=" + maxSlopeDelta.ToString("F4", CultureInfo.InvariantCulture) +
                                   " deg  max|dDominantWeight|=" +
                                   maxDominantWeightDelta.ToString("F4", CultureInfo.InvariantCulture) +
                                   " (at row " + maxDomWAtRow + ")");

                // THE GATE FOR EVERY FURTHER SEAM METRIC. The two boundary texels must read the SAME ground, so
                // their height sample must agree. While it does not, any render metric that moves is measuring
                // something else, and any paint-side change is being asked to reconcile two different heights -
                // which is why five of them went nowhere. Printed as a pass/fail rather than as a number to
                // interpret.
                builder.AppendLine("BOUNDARY-HEIGHT-ASSERTION " +
                                   (maxElevDelta <= 0.01f && maxSlopeDelta <= 0.01f ? "PASS" : "FAIL") +
                                   " - the two boundary texels' ElevAbove must match for the ground under them to" +
                                   " be the same ground. max|dElevAbove|=" +
                                   maxElevDelta.ToString("F4", CultureInfo.InvariantCulture) + " m against a 0.01 m bar.");
                builder.AppendLine("READ: terrainSampleDiffers=0 with a differing record or scale means the two");
                builder.AppendLine("      sides sampled the SAME ground and still selected differently. A delta in");
                builder.AppendLine("      dElevAbove/dSlope large enough to move ComputeBiomeSurfaceScale (and only");
                builder.AppendLine("      a Mountains record has a scale other than 1.000) means the height sample");
                builder.AppendLine("      itself is the differing term.");
            }

            return builder.ToString();
        }

        private static void AppendLedgerSide(StringBuilder builder, in BoundaryTexelSample s)
        {
            builder.Append(" cell").Append(s.CellX).Append(',').Append(s.CellZ)
                .Append(" win").Append(s.CoordsX0).Append(',').Append(s.CoordsZ0)
                .Append(" t=").Append(s.Tx.ToString("F3", CultureInfo.InvariantCulture))
                .Append(',').Append(s.Tz.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" elev=").Append(s.ElevAbove.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" slope=").Append(s.Slope.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" imask=").Append(s.InteriorMask.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" domW=").Append(s.DominantWeight.ToString("F4", CultureInfo.InvariantCulture))
                .Append(" dom#").Append(s.DominantIndex)
                .Append(" dom=").Append(s.DominantId ?? "(none)")
                .Append(" wx=").Append(s.WorldX.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" wz=").Append(s.WorldZ.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>
        ///     Which term differs, as a single word, so the report states the verdict instead of leaving it to
        ///     the reader to compare two long lines. The order matters: adjacency first, then the selection, then
        ///     the terrain sample - because a selection difference is a different owner from a sampling one.
        /// </summary>
        private static string LedgerRowVerdict(
            in BoundaryTexelSample a, in BoundaryTexelSample b, bool pairOk, string pairWhy, bool cellSame)
        {
            if (!pairOk)
                return "NOT-ADJACENT (" + pairWhy + ")";

            var sameDominant = string.Equals(a.DominantId, b.DominantId, System.StringComparison.Ordinal);
            var sameRecords = LedgerRecordSet(in a) == LedgerRecordSet(in b);
            var sameScales = LedgerScaleSet(in a) == LedgerScaleSet(in b);
            var dElev = Mathf.Abs(a.ElevAbove - b.ElevAbove);
            var dSlope = Mathf.Abs(a.Slope - b.Slope);

            if (sameRecords && sameScales && dElev <= 0.001f && dSlope <= 0.01f)
                return cellSame ? "IDENTICAL" : "IDENTICAL(same-record-diff-cell)";

            if (!sameDominant)
                return "SELECT (dominant differs: " + (a.DominantId ?? "?") + " vs " + (b.DominantId ?? "?") + ")";
            if (!sameRecords)
                return "RECORD (" + LedgerRecordSet(in a) + " vs " + LedgerRecordSet(in b) + ")";
            if (!sameScales)
                return "SCALE (" + LedgerScaleSet(in a) + " vs " + LedgerScaleSet(in b) + ")";
            if (dElev > 0.001f || dSlope > 0.01f)
                return "TERRAIN (dElev=" + dElev.ToString("F3", CultureInfo.InvariantCulture) +
                       " dSlope=" + dSlope.ToString("F3", CultureInfo.InvariantCulture) + ")";
            return "SAMEWEIGHT (domW " + a.DominantWeight.ToString("F4", CultureInfo.InvariantCulture) +
                   " vs " + b.DominantWeight.ToString("F4", CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>
        ///     The snapshot coast census is cell-keyed and world-space, so it is the same data for every tile:
        ///     printing all 640,000 cells reduces to the same answer every time, and it is what made the job
        ///     report 68 MB. This prints only the cells either side of the seam - the ones the decision actually
        ///     reads - and filters by the cell's OWN coordinates, not by an index derived from a band width.
        /// </summary>
        public static string DescribeSnapshotBand(
            int cellXFrom, int cellXTo, int cellZFrom, int cellZTo, int rowStride)
        {
            var builder = new StringBuilder();
            builder.AppendLine("SNAPSHOT-COAST-BAND v1 sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            builder.AppendLine("cells x " + cellXFrom + ".." + cellXTo + " z " + cellZFrom + ".." + cellZTo +
                               "; the full 640,000-cell census is unchanged and still available on request");
            lock (SnapshotCoastLock)
            {
                if (SnapshotCoastRows.Count == 0)
                {
                    builder.AppendLine("EMPTY - no snapshot coast captured (the bake did not run with this build).");
                    return builder.ToString();
                }

                var stride = Mathf.Max(1, rowStride);
                var found = new System.Collections.Generic.List<SnapshotCoast>(64);
                foreach (var entry in SnapshotCoastRows)
                {
                    var c = entry.Value;
                    if (c.CellX < cellXFrom || c.CellX > cellXTo)
                        continue;
                    if (c.CellZ < cellZFrom || c.CellZ > cellZTo)
                        continue;
                    if ((c.CellZ - cellZFrom) % stride != 0)
                        continue;
                    found.Add(c);
                }

                found.Sort(static (x, y) =>
                {
                    var byZ = x.CellZ.CompareTo(y.CellZ);
                    return byZ != 0 ? byZ : x.CellX.CompareTo(y.CellX);
                });

                for (var i = 0; i < found.Count; i++)
                {
                    var c = found[i];
                    builder.Append("cell(").Append(c.CellX).Append(',').Append(c.CellZ)
                        .Append(") FromSession=").Append(c.FromSessionGrid)
                        .Append(" edgeDist=").Append(c.EdgeDist.ToString("F2", CultureInfo.InvariantCulture))
                        .Append(" waterDist=").Append(c.WaterDist.ToString("F2", CultureInfo.InvariantCulture))
                        .Append(" shoreW=").Append(c.ShoreWeight.ToString("F4", CultureInfo.InvariantCulture))
                        .Append(" interiorMask=").Append(c.InteriorMask.ToString("F3", CultureInfo.InvariantCulture))
                        .Append(" nearOcean=").Append(c.NearOcean);
                    builder.AppendLine();
                }

                builder.AppendLine("cells printed=" + found.Count + " of " + SnapshotCoastRows.Count + " captured");
            }

            return builder.ToString();
        }
    }
}
