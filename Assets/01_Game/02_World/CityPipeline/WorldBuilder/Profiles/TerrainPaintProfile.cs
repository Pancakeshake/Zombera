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

        [Tooltip(
            "DIAGNOSTIC ONLY - measured negative, keep at 0. Most members of ONE surface family allowed to " +
            "hold weight at a single texel. Capping at 1 raised hard adjacent-pixel pairs from 0.168% to " +
            "0.602%: the multi-layer mush is the symptom of a smooth weight ramp, not the cause of the hard " +
            "boundary, and thinning the ramp out makes every biome crossover a step.")]
        [Range(0, WorldSurfacePainter.MaxFamilyLayerCap)]
        [SerializeField] private int sameFamilyLayerCap;

        [Tooltip(
            "GLOBAL cap on how many natural layers may hold weight at ONE texel, regardless of family; 0 " +
            "disables it. NOT the same rule as sameFamilyLayerCap above, which was measured negative because " +
            "it drove texels to a single winner and left no ramp. This only removes the negligible tail: at " +
            "the reported camera position eleven layers shared one texel, the bottom five holding 0.142 " +
            "between them while the top two differed by 0.02. Unlike the biome blend floor, which gates which " +
            "records may contribute, this acts on the accumulated weights, so it also catches layers that " +
            "arrived by different paths.")]
        [Range(0, WorldSurfacePainter.MaxLayersPerTexelCap)]
        [SerializeField] private int maxLayersPerTexel;

        public WorldSurfacePalette SurfacePalette => surfacePalette;
        public int PaintAlgorithmVersion => paintAlgorithmVersion;

        [Tooltip(
            "A biome record holding less than this share of a texel contributes NOTHING to it. At the 0.08 " +
            "default a coastal view measured ELEVEN layers present over 50-80% of the frame with no " +
            "dominant surface (heaviest 0.167, the rest 0.03-0.14), so the per-texel winner is arbitrary and " +
            "shows as hard patches. Raising it makes the surface decisive; biome-coverage-handoff.md " +
            "already names 0.08 as what averages biome identity away.")]
        [Range(0.001f, 0.5f)]
        [SerializeField] private float biomeBlendMinWeight = 0.08f;

        /// <summary>0 disables the same-family cap; otherwise at most this many per family per texel.</summary>
        public int SameFamilyLayerCap =>
            Mathf.Clamp(sameFamilyLayerCap, 0, WorldSurfacePainter.MaxFamilyLayerCap);

        /// <summary>0 disables the global per-texel layer cap; otherwise at most this many layers per texel.</summary>
        public int MaxLayersPerTexel =>
            Mathf.Clamp(maxLayersPerTexel, 0, WorldSurfacePainter.MaxLayersPerTexelCap);

        /// <summary>Records below this share of a texel contribute nothing to it.</summary>
        public float BiomeBlendMinWeight => Mathf.Clamp(biomeBlendMinWeight, 0.001f, 0.5f);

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
