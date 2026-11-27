namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Code defaults for organic biome borders, ecotones and the alpine rock/snow bands.
    ///
    /// These are deliberately not profile fields: they shape how the allocator draws a border, not
    /// what a world contains, and a saved profile asset must not carry them.
    /// </summary>
    public static class BiomeOrganicSettings
    {
        /// <summary>How far the per-biome frontier noise may shift a border, in suitability units.</summary>
        public const float BorderNoiseAmplitude = 0.18f;

        /// <summary>Longest noise wavelength in metres; shorter octaves crinkle the same border.</summary>
        public const float BorderNoiseWavelengthMeters = 1100f;

        /// <summary>Octaves of the frontier noise. More than three only adds per-cell grit.</summary>
        public const int BorderNoiseOctaves = 3;

        /// <summary>Half-width of a painted ecotone, in metres. Full band is twice this.</summary>
        public const float EcotoneHalfWidthMeters = 240f;

        /// <summary>Largest ecotone half-width in cells; also the stored border-distance cap.</summary>
        public const int EcotoneMaxHalfWidthCells = 18;

        /// <summary>Height above the sea where alpine rock starts to take over.</summary>
        public const float AlpineRockHeightMeters = 280f;

        /// <summary>Height at which permanent snow starts.</summary>
        public const float SnowHeightMeters = 520f;

        /// <summary>Height at which the snow band reaches full strength.</summary>
        public const float SnowFullHeightMeters = 720f;

        /// <summary>Soft snow edge: the weight fades to zero this far below the snow line.</summary>
        public const float SnowFadeMeters = 70f;

        /// <summary>Elevation noise that breaks the snow edge, in metres either side of the line.</summary>
        public const float SnowLineNoiseMeters = 30f;

        /// <summary>Wavelength of the snow-edge noise, in metres.</summary>
        public const float SnowNoiseWavelengthMeters = 260f;

        /// <summary>Snow keeps this share on a slope facing away from +Z; +Z-facing keeps all of it.</summary>
        public const float SnowAspectMinFactor = 0.75f;

        /// <summary>
        /// Degrees of effective slope relief a +Z-facing slope gets, and the same penalty a -Z-facing
        /// one takes. Shaded north faces hold snow farther up the bare-rock ladder.
        /// </summary>
        public const float SnowAspectSlopeShiftDegrees = 24f;

        /// <summary>Slope where bare rock starts to take the snow away, in degrees.</summary>
        public const float SnowBareSlopeDegrees = 34f;

        /// <summary>Slope where no snow remains, in degrees.</summary>
        public const float SnowBareFullSlopeDegrees = 46f;

        /// <summary>Slope where alpine rock starts, in degrees.</summary>
        public const float AlpineRockSlopeDegrees = 24f;

        /// <summary>Slope where the alpine rock band reaches full strength, in degrees.</summary>
        public const float AlpineRockFullSlopeDegrees = 40f;

        /// <summary>
        /// Chance that a cell facing the seam moves to the biome across it. This is what keeps a
        /// border from running straight along one allocator grid line for more than a few cells;
        /// it displaces the seam by at most one cell and leaves the region's area target intact.
        /// </summary>
        public const float BorderCrinkleChance = 0.5f;

        /// <summary>
        /// Keep visible-sized patches of a biome instead of collapsing every biome to its largest
        /// patch. Collapsing discards the smaller patches into neighbours, and which patches exist
        /// changes with the border shape, so it moved up to a third of a biome's area and made the
        /// authored quota meaningless. Patches below the profile's visible-patch floor still merge.
        /// </summary>
        public const bool PreserveQuotaAreas = true;
    }
}
