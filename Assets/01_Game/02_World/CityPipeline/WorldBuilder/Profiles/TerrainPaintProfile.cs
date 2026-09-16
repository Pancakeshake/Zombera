using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Sole owner of natural terrain paint policy.
    ///
    ///     Before this profile existed the policy was split four ways: the surface palette and the
    ///     paint algorithm version lived on <see cref="WorldGenerationProfile"/>, the border feather
    ///     and dominant threshold lived on <see cref="LandformProfile"/>, the mountain paint mask
    ///     lived on <see cref="LandformProfile"/>, and the biome coast band was read from
    ///     <see cref="HydrologyProfile.ShoreBlendWidthMeters"/> — a carving number standing in for a
    ///     paint band. Consumers now read every one of those from here.
    /// </summary>
    [CreateAssetMenu(
        fileName = "TerrainPaintProfile",
        menuName = "Zombera/World/Terrain Paint Profile")]
    public sealed class TerrainPaintProfile : ScriptableObject
    {
        /// <summary>Highest border feather the painter will accept, in cells.</summary>
        public const int MaxBiomeBorderFeatherCells = 12;

        /// <summary>
        ///     Lowest dominant threshold the painter will accept. The shipped asset sits at 0.62,
        ///     below <see cref="LandformProfile"/>'s historical 0.7 inspector floor, so the honest
        ///     bound is wider than the old attribute was.
        /// </summary>
        public const float MinBiomeDominantThreshold = 0.5f;

        /// <summary>Highest dominant threshold the painter will accept.</summary>
        public const float MaxBiomeDominantThreshold = 0.98f;

        [Tooltip("Surface palette that owns semantic name → terrain layer index for natural paint.")]
        [SerializeField] private WorldSurfacePalette surfacePalette;

        [Tooltip("Identity of the natural paint algorithm. Bump when band or soft policy changes.")]
        [Min(1)]
        [SerializeField] private int paintAlgorithmVersion = 1;

        [Tooltip("Cells of feather applied to biome region borders before painting.")]
        [Range(0, MaxBiomeBorderFeatherCells)]
        [SerializeField] private int biomeBorderFeatherCells = 3;

        [Tooltip("Share of a cell's biome weight a challenger needs to take the dominant slot.")]
        [Range(MinBiomeDominantThreshold, MaxBiomeDominantThreshold)]
        [SerializeField] private float biomeDominantThreshold = 0.88f;

        [Tooltip("Minimum interior-mountain mask value before mountain rock may be painted.")]
        [Range(0f, 1f)]
        [SerializeField] private float interiorMountainPaintMinMask = 0.55f;

        public WorldSurfacePalette SurfacePalette => surfacePalette;
        public int PaintAlgorithmVersion => paintAlgorithmVersion;

        public int BiomeBorderFeatherCells =>
            Mathf.Clamp(biomeBorderFeatherCells, 0, MaxBiomeBorderFeatherCells);

        public float BiomeDominantThreshold =>
            Mathf.Clamp(biomeDominantThreshold, MinBiomeDominantThreshold, MaxBiomeDominantThreshold);

        public float InteriorMountainPaintMinMask => Mathf.Clamp01(interiorMountainPaintMinMask);

        /// <summary>Authoring gate. Returns false with a human-readable reason.</summary>
        public bool Validate(out string error)
        {
            if (surfacePalette == null)
            {
                error = "TerrainPaintProfile has no surface palette.";
                return false;
            }

            if (paintAlgorithmVersion < 1)
            {
                error = $"Paint algorithm version {paintAlgorithmVersion} must be at least 1.";
                return false;
            }

            if (!InRange(biomeDominantThreshold, MinBiomeDominantThreshold, MaxBiomeDominantThreshold))
            {
                error =
                    $"Biome dominant threshold {biomeDominantThreshold} is outside " +
                    $"{MinBiomeDominantThreshold}–{MaxBiomeDominantThreshold}.";
                return false;
            }

            if (!InRange(interiorMountainPaintMinMask, 0f, 1f))
            {
                error = $"Interior mountain paint min mask {interiorMountainPaintMinMask} is outside 0–1.";
                return false;
            }

            if (!InRange(biomeBorderFeatherCells, 0, MaxBiomeBorderFeatherCells))
            {
                error =
                    $"Biome border feather {biomeBorderFeatherCells} cells is outside " +
                    $"0–{MaxBiomeBorderFeatherCells}.";
                return false;
            }

            if (!surfacePalette.Validate(out var paletteError))
            {
                error = $"Surface palette is invalid: {paletteError}";
                return false;
            }

            error = null;
            return true;
        }

        private static bool InRange(float value, float min, float max) => value >= min && value <= max;

        private void OnValidate()
        {
            if (!Validate(out var error))
                Debug.LogWarning($"[TerrainPaintProfile] {name}: {error}", this);
        }
    }
}
