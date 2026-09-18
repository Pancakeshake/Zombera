using UnityEngine;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Inland Crest water ownership. Generated rivers and lakes are direct
    /// <c>WaterBodies/River_&lt;id&gt;</c> and <c>WaterBodies/Lake_&lt;id&gt;</c> spline roots: no inland
    /// <c>WaterBody</c> wrapper, clip-mesh geometry or <c>RiverSystem</c>/<c>Centerlines</c> hierarchy is
    /// created. Ocean-edge WaterBodies remain owned by <see cref="CrestOceanWaterBackend"/>.
    /// </summary>
    public sealed partial class CrestOceanWaterBackend
    {
        /// <summary>Shared authored-style parent for direct inland Crest spline roots.</summary>
        public const string InlandWaterBodiesFolderName = "WaterBodies";

        /// <summary>Shared parent folder for generated inland Crest spline roots.</summary>
        public Transform EnsureInlandWaterFolder() => EnsureChildFolder(InlandWaterBodiesFolderName);

        /// <summary>
        ///     Destroys the generated inland water so a rebuild replaces it rather than appending to it.
        /// </summary>
        /// <remarks>
        ///     One call, one path. The retired split lake/river topology is NOT swept here any more: those
        ///     folders have not been produced for a long time, and scanning for them on every build was work
        ///     for content that cannot exist. If a scene still holds them, delete them by hand once.
        /// </remarks>
        public void ClearInlandWater() => ClearChildFolder(InlandWaterBodiesFolderName);
    }
}
