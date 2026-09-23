using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Coarse visual family of a natural surface layer. Layers of one family are variants of the same
    ///     kind of ground - seven grasses, seven sands, six rocks - so mixing several of them is what makes
    ///     a surface read as mottled rather than as one material.
    /// </summary>
    public enum SurfaceLayerFamily
    {
        Unknown = 0,
        Grass = 1,
        Sand = 2,
        Rock = 3,
        Soil = 4,
        SnowIce = 5,
        Infrastructure = 6
    }

    /// <summary>
    ///     Semantic name to <see cref="SurfaceLayerFamily"/>. One owner for the classification so the
    ///     painter and the probes cannot disagree about what counts as grass.
    ///     <para>
    ///     Classified from the PALETTE semantic name, never from a terrain layer's texture name: layer
    ///     indices and semantics are frozen by <c>world-geography-pivot.md</c>, whereas a texture swap
    ///     would silently reclassify a layer.
    ///     </para>
    /// </summary>
    public static class SurfaceLayerFamilies
    {
        /// <summary>Family slots; every enum member fits inside this.</summary>
        public const int Count = 7;

        public static SurfaceLayerFamily Of(string semantic)
        {
            if (string.IsNullOrEmpty(semantic))
                return SurfaceLayerFamily.Unknown;
            if (Contains(semantic, "Grass") || Contains(semantic, "Forest") ||
                Contains(semantic, "Jungle") || Contains(semantic, "Meadow"))
                return SurfaceLayerFamily.Grass;
            if (Contains(semantic, "Sand"))
                return SurfaceLayerFamily.Sand;
            if (Contains(semantic, "Cliff") || Contains(semantic, "Rock") ||
                Contains(semantic, "Lava"))
                return SurfaceLayerFamily.Rock;
            if (Contains(semantic, "Dirt") || Contains(semantic, "Mud"))
                return SurfaceLayerFamily.Soil;
            if (Contains(semantic, "Snow") || Contains(semantic, "Ice") ||
                Contains(semantic, "Frozen"))
                return SurfaceLayerFamily.SnowIce;
            if (Contains(semantic, "Asphalt") || Contains(semantic, "Concrete") ||
                Contains(semantic, "Tiles"))
                return SurfaceLayerFamily.Infrastructure;
            return SurfaceLayerFamily.Unknown;
        }

        private static bool Contains(string value, string token) =>
            value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
