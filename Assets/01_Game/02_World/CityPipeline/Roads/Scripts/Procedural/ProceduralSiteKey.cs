using System.Globalization;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Which city (region site) a procedural mesh belongs to, so accumulated layer meshes can be
    ///     finalised PER CITY instead of once for the whole world.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         THE IDENTITY IS THE CITY'S CENTRE, QUANTIZED. <c>CityDistrictClusterPlanner</c> is the only
    ///         writer of <c>CityNamedArea.cityCenterXZ</c>, and it stamps every block it clusters with the
    ///         centre of the site that block came from. That makes the centre the one piece of site
    ///         identity already present on every block at the moment a sidewalk band is emitted - no new
    ///         plumbing through the region asset is needed, and nothing has to be looked up at append time.
    ///     </para>
    ///     <para>
    ///         QUANTIZED SO THE FOLDER NAME IS STABLE. Site centres are authored values, but they are read
    ///         back through <c>Vector2</c> and land within a hair of themselves between builds; a
    ///         centimetre of drift would otherwise create a second folder per city and split the meshes
    ///         again. Rounding to <see cref="QuantizeStepMeters" /> of a metre absorbs that and still
    ///         separates cities, which sit kilometres apart.
    ///     </para>
    /// </remarks>
    public readonly struct ProceduralSiteKey
    {
        /// <summary>Grid the city centre is snapped to before it becomes a folder name.</summary>
        public const float QuantizeStepMeters = 0.1f;

        private const string FolderPrefix = "City_";

        public Vector2 CenterXZ { get; }

        /// <summary>Folder-safe, deterministic label for this city, e.g. <c>City_-1234.5_810.2</c>.</summary>
        public string SiteId { get; }

        public ProceduralSiteKey(Vector2 centerXZ)
        {
            var x = Quantize(centerXZ.x);
            var y = Quantize(centerXZ.y);
            CenterXZ = new Vector2(x, y);
            SiteId = FolderPrefix + Format(x) + "_" + Format(y);
        }

        /// <summary>False for <c>default</c> — the accumulator reads that as the world-wide layer.</summary>
        public bool IsResolved => !string.IsNullOrEmpty(SiteId);

        /// <summary>
        ///     Resolves the city a block belongs to. Reuses the fallback
        ///     <c>CityPerimeterSidewalkBuilder</c> and <c>CityPerimeterSidewalkJunctionGapUtility</c> already
        ///     apply: a build that never ran the district cluster planner leaves <c>cityCenterXZ</c> at the
        ///     zero vector on every block, and treating that as a centre would put every such block in one
        ///     city called <c>City_0.0_0.0</c>. The block's own centre is the honest answer there.
        /// </summary>
        public static ProceduralSiteKey Resolve(Vector2 cityCenterXZ, Vector2 blockCenterXZ)
        {
            var center = cityCenterXZ.sqrMagnitude > 0.01f ? cityCenterXZ : blockCenterXZ;
            return new ProceduralSiteKey(center);
        }

        public override string ToString() => SiteId ?? "<global>";

        private static float Quantize(float value) =>
            Mathf.Round(value / QuantizeStepMeters) * QuantizeStepMeters;

        private static string Format(float value)
        {
            // "F1" would render -0.02 as "-0.0", a second spelling of the same city on either side of
            // zero. Normalising the sign keeps one city to one folder.
            var rounded = value == 0f ? 0f : value;
            return rounded.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
