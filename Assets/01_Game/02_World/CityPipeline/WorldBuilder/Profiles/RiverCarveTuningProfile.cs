using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Authored knobs for shaping a river's carved channel, exposed separately from
    /// <see cref="HydrologyProfile"/> so the carve can be tuned on its own without touching anything that
    /// decides where rivers GO.
    /// <para>
    /// This exists because the carve and the ribbon are separate systems that have to agree: the ribbon renders
    /// a fixed authored width (RadiusMultiplier 1, radius from <c>WorldWaterProfile</c>), while the terrain
    /// under it is dug from these values. When they disagree the water either spreads over undug ground, ends
    /// up buried, or - the failure this was written for - the channel collapses into disconnected puddles
    /// instead of one continuous bed.
    /// </para>
    /// <para>
    /// Every value here OVERRIDES the corresponding <see cref="HydrologyProfile"/> field while this asset is
    /// bound, so the numbers below are the live carve. Assign it on the HydrologyProfile asset.
    /// </para>
    /// </summary>
    [CreateAssetMenu(
        fileName = "RiverCarveTuning",
        menuName = "Zombera/World/River Carve Tuning")]
    public sealed class RiverCarveTuningProfile : ScriptableObject
    {
        [Header("Channel shape")]
        [Tooltip(
            "Share of the waterline half-width that gets the FULL-DEPTH bed (0-1). The rest of the way out is " +
            "the shore ramp rising to the waterline. This is the knob that decides whether the river reads as a " +
            "channel or as puddles: too low and the deep bed is narrower than the ribbon, too high and there is " +
            "no ramp left for the banks to sit on. 0.5 is the historical behaviour.")]
        [SerializeField, Range(0.05f, 1f)] private float bedWidthFraction = 0.5f;

        [Tooltip(
            "Minimum bed radius in CELLS, so a narrow channel still reaches cell centres and is actually " +
            "excavated. Raising this digs a wider trench than the water on narrow rivers; lowering it leaves " +
            "sub-cell channels undug. 1 = one cell. " +
            "THIS IS A RASTER FLOOR, NOT THE DESIGNED BED. The authored bed width is BedWidthFraction of the " +
            "waterline opening, which for a 39 m opening is under 11 m - narrower than one 15 m planning cell, so " +
            "the coarse field cannot hold it and the bilinear kernel blends the bed with undug neighbours. One " +
            "cell is therefore the floor, and it is CLAMPED to the opening so the floor can never push the bed " +
            "past the waterline: a floor wider than the opening inverts the cross-section and cuts one flat trench " +
            "with vertical walls. The precision of the delivered terrain comes from " +
            "InlandWaterHeightmapOverlay, which evaluates the same cross-section at ~1.95 m heightmap resolution " +
            "where the floor is sub-metre and the authored bed and shore ramp are reproduced exactly.")]
        [SerializeField, Range(0f, 4f)] private float bedFloorCells = 1f;

        [Tooltip(
            "How far below the water surface the bed is held, in metres. Too shallow and the water plane is " +
            "buried by its own bed; too deep and the river is a canyon.")]
        [SerializeField, Range(0.25f, 12f)] private float bedClearanceMeters = 2f;

        [Header("Banks")]
        [Tooltip(
            "Share of the rendered half-width just inside the ribbon edge over which the ground is raised above " +
            "the water to bury the ribbon's edge. Capped at half the width. 0 leaves the edge exposed.")]
        [SerializeField, Range(0f, 1f)] private float edgeBurialFraction = 0.25f;

        [Tooltip(
            "Bank shoulder: the MINIMUM distance past the rendered edge the carve's cross-section extends, in " +
            "metres. It is a floor, not the answer - a control whose surrounding ground falls away fast needs a " +
            "wider shoulder to blend into it, and ResolveSlopeAwareShoulder widens it up to MaxBankShoulderMeters.")]
        [SerializeField, Range(0f, 120f)] private float bankShoulderMeters = 32f;

        [Tooltip(
            "Ceiling on the slope-aware shoulder, in metres. ZERO DISABLES the slope-aware pass, so the shoulder is " +
            "exactly Bank Shoulder above and every cross-section is a fixed width. Above zero the shoulder widens " +
            "until the cross-section's own steepest blend point fits Max Bank Slope Degrees; a control whose terrain " +
            "needs more than this stops here and is REPORTED as width-cap limited rather than silently levelling " +
            "half the hillside.")]
        [SerializeField, Range(0f, 200f)] private float maxBankShoulderMeters;

        [Tooltip(
            "Steepest dry-bank slope the cross-section's shoulder may present, in degrees. The Hermite blend's " +
            "peak gradient is 1.5x the drop it has to cover divided by the shoulder width, so this is what " +
            "decides how wide the shoulder has to be. Lower is a softer, longer blend; too low and the shoulder " +
            "runs to the cap on any real hillside.")]
        [SerializeField, Range(1f, 45f)] private float maxBankSlopeDegrees = 12f;

        [Tooltip("Height of the bank above the water surface, in metres. This is what stops the river spilling.")]
        [SerializeField, Range(0f, 10f)] private float bankFreeboardMeters = 1f;

        [Tooltip(
            "How far past the rendered edge the post-loop bank seal lifts ground, in metres. It only ever lifts " +
            "ground at or outside the waterline.")]
        [SerializeField, Range(0f, 120f)] private float bankSealReachMeters = 20f;

        [Tooltip(
            "Cells of margin past the interior bed radius that the post-loop bed pass also lowers, so a high " +
            "neighbour cannot bleed into a bed sample through the bilinear kernel.")]
        [SerializeField, Range(0f, 4f)] private float bedSealMarginCells = 1f;

        [Header("Dig")]
        [Tooltip(
            "How hard the dig is applied per pass (0-1). The repair loop runs several passes, so a low value " +
            "converges slowly and a value of 1 excavates fully on the first pass.")]
        [SerializeField, Range(0.05f, 1f)] private float carveStrength = 0.65f;

        [Header("Lake overrides (separate from rivers)")]
        [Tooltip(
            "Share of the waterline half-width that gets the full-depth bed for LAKES (0-1). 0 means OFF: the " +
            "lake keeps its classic bed, derived from ShoreBlendWidthMeters. Lakes and rivers are separate " +
            "because the same fraction cannot serve both - a lake's shoreline is an order of magnitude wider, " +
            "and applying the river fraction to a 230 m lake shoreline cut its bed from 198 m to 115 m and " +
            "failed the lake bed gate by 7.10 m against a 4.00 m requirement.")]
        [SerializeField, Range(0f, 1f)] private float lakeBedWidthFraction;

        public float BedWidthFraction => Mathf.Clamp(bedWidthFraction, 0.05f, 1f);
        public float BedFloorCells => Mathf.Clamp(bedFloorCells, 0f, 4f);
        public float BedClearanceMeters => Mathf.Clamp(bedClearanceMeters, 0.25f, 12f);
        public float EdgeBurialFraction => Mathf.Clamp01(edgeBurialFraction);
        public float BankShoulderMeters => Mathf.Clamp(bankShoulderMeters, 0f, 120f);

        /// <summary>
        ///     The slope-aware ceiling, or the floor when widening is switched off. Never below the floor, so the
        ///     pass can only ever widen.
        /// </summary>
        public float MaxBankShoulderMeters => maxBankShoulderMeters <= 0f
            ? BankShoulderMeters
            : Mathf.Clamp(maxBankShoulderMeters, BankShoulderMeters, 200f);

        /// <summary>True when the slope-aware shoulder pass is switched on at all.</summary>
        public bool HasSlopeAwareShoulder => maxBankShoulderMeters > 0f;

        public float MaxBankSlopeDegrees => Mathf.Clamp(maxBankSlopeDegrees, 1f, 45f);
        public float BankFreeboardMeters => Mathf.Clamp(bankFreeboardMeters, 0f, 10f);
        public float BankSealReachMeters => Mathf.Clamp(bankSealReachMeters, 0f, 120f);
        public float BedSealMarginCells => Mathf.Clamp(bedSealMarginCells, 0f, 4f);
        public float CarveStrength => Mathf.Clamp(carveStrength, 0.05f, 1f);

        /// <summary>Lake bed fraction, or 0 when the lake override is off and the classic bed applies.</summary>
        public float LakeBedWidthFraction => Mathf.Clamp(lakeBedWidthFraction, 0f, 1f);
    }
}
