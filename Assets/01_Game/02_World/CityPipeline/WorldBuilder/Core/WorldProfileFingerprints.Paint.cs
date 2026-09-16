using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Fingerprint terms for terrain paint. Split out of <c>WorldProfileFingerprints.cs</c> so the
    ///     paint ownership stays in one readable place and the main file stays under the size budget.
    ///
    ///     These terms cover what previously lived on <see cref="WorldGenerationProfile"/> (the paint
    ///     algorithm version) and on <see cref="LandformProfile"/> (border feather, dominant threshold,
    ///     mountain paint mask). The surface palette's layer mapping is hashed for the first time: it is
    ///     the authority for every semantic → layer index lookup the painter performs, so a remapped
    ///     palette changes paint output and must invalidate cached worlds.
    /// </summary>
    public static partial class WorldProfileFingerprints
    {
        /// <summary>Terrain paint identity: algorithm version and the band/threshold policy.</summary>
        public static void AppendTerrainPaint(ref StableHash64 hasher, TerrainPaintProfile paint)
        {
            if (paint == null) return;
            hasher.Append(paint.PaintAlgorithmVersion);
            hasher.Append(paint.BiomeBorderFeatherCells);
            hasher.Append(paint.BiomeDominantThreshold);
            hasher.Append(paint.InteriorMountainPaintMinMask);
        }

        /// <summary>
        ///     Semantic name → layer index mapping, plus the layer assets those indices bind to.
        ///     A palette that resolves the same semantics to different layers paints differently.
        /// </summary>
        public static void AppendSurfacePalette(ref StableHash64 hasher, WorldSurfacePalette palette)
        {
            if (palette == null) return;

            var mappings = palette.Mappings;
            if (mappings == null) return;

            hasher.Append(mappings.Count);
            for (var i = 0; i < mappings.Count; i++)
            {
                var mapping = mappings[i];
                if (mapping == null) continue;
                hasher.Append(mapping.SemanticName);
                hasher.Append(mapping.LayerIndex);
                hasher.Append(mapping.IsInfrastructure ? 1 : 0);
            }

            AppendTerrainLayers(ref hasher, palette);
        }

        /// <summary>
        ///     Layer asset names, in index order. Null-safe: a palette may bind MicroSplat assets and
        ///     leave the array empty, and a hole in the middle must still shift every later index.
        /// </summary>
        private static void AppendTerrainLayers(ref StableHash64 hasher, WorldSurfacePalette palette)
        {
            var layers = palette.TerrainLayers;
            hasher.Append(layers?.Length ?? 0);
            if (layers == null) return;

            for (var i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                hasher.Append(layer == null ? string.Empty : layer.name);
            }
        }
    }
}
