// TerrainSnapshotContextModels.cs
// Serialised shape of a paint-x-context table. Split from the scanner so the model stays readable and the scanner
// stays inside the repository's file-size limit, matching how TerrainSnapshotModels.cs sits beside its own logic.

using System;
using System.Collections.Generic;

namespace Zombera.Editor.TerrainSnapshot
{
    /// <summary>
    ///     One layer's joint distribution over (height band, slope band).
    /// </summary>
    /// <remarks>
    ///     The JOINT is the point, not two separate histograms. A layer can be "low" and "flat" independently and still
    ///     never appear on low-and-flat ground, and only the joint distinguishes those cases - which is exactly the
    ///     distinction a placement rule turns on.
    /// </remarks>
    [Serializable]
    public class PaintLayerContext
    {
        public int index;

        /// <summary>Palette semantic name (WetSand, CliffDark), which is the name a rule would be written in.</summary>
        public string semantic;

        /// <summary>The TerrainLayer asset's own name, for matching against the snapshot manifest.</summary>
        public string terrainLayer;

        public long cells;

        /// <summary>Row-major heightBand * SlopeBandCount + slopeBand.</summary>
        public long[] joint = Array.Empty<long>();
    }

    /// <summary>Every layer's context for one snapshot label, accumulated across chunked runs.</summary>
    [Serializable]
    public class PaintContextFile
    {
        public string label;
        public string startedUtc;
        public string updatedUtc;

        /// <summary>Alphamap cells per axis visited. A table built at one stride must never be continued at another.</summary>
        public int stride;

        public int terrainCount;
        public int terrainsScanned;
        public bool complete;

        /// <summary>Tile names already folded in, so a resumed run does not count a tile twice.</summary>
        public List<string> scanned = new();

        public long cells;
        public long emptyCells;
        public long belowSeaCells;

        public List<PaintLayerContext> layers = new();
    }
}
