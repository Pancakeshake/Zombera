using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Hashes everything that decides what a generated Crest water root looks like, so reconciliation can skip
    /// a root that has not changed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The hash covers exactly the inputs <see cref="CrestInlandSplineFactory" /> writes: the root name
    ///     (which carries the run's stable id), every spline-stack setting, and each point's position and width
    ///     in order. Anything that changes one of those must change the hash, or a stale root is kept; anything
    ///     that does not must NOT change it, or a no-op build still pays a full update.
    ///     </para>
    ///     <para>
    ///     Deliberately not hashed: build-scope and diagnostic state, and the point's pinned/role flags. Those
    ///     do not reach the generated Crest root, so treating them as changes would defeat the no-op path.
    ///     </para>
    /// </remarks>
    internal static class CrestWaterFingerprints
    {
        /// <summary>
        ///     Version of the hashing scheme. Bump this whenever the hashed input set changes: a root carrying an
        ///     older version recomputes instead of matching, so the change cannot be silently skipped.
        /// </summary>
        internal const int Version = 2;

        internal static ulong Compute(
            string name,
            IReadOnlyList<InlandWaterFootprintPlan.Point> points,
            in CrestInlandSplineFactory.SplineStackSettings settings)
        {
            var hash = new StableHash64();
            hash.Append(Version);
            hash.Append(name);
            AppendSettings(ref hash, settings);
            AppendPoints(ref hash, points);
            return hash.Finalize();
        }

        private static void AppendSettings(
            ref StableHash64 hash,
            in CrestInlandSplineFactory.SplineStackSettings settings)
        {
            hash.Append(settings.SplineRadius);
            hash.Append(settings.SplineSubdivisions);
            hash.Append(settings.HeightRadius);
            hash.Append(settings.HeightSubdivisions);
            hash.Append(settings.WaveResolution);
            hash.Append(settings.WaveTurbulence);
            hash.Append(settings.PointWaveWeight);
            hash.Append(settings.PointFlowVelocity);
            hash.Append(settings.Closed ? 1 : 0);
            // By asset NAME, not reference: a ScriptableObject reference is not stable across a domain reload,
            // so an instance id would read as a change on every reload.
            hash.Append(settings.Spectrum != null ? settings.Spectrum.name : null);
            hash.Append(settings.SplineRadiusOverrideMeters);
            hash.Append(settings.UniformSplineRadius ? 1 : 0);
        }

        private static void AppendPoints(
            ref StableHash64 hash,
            IReadOnlyList<InlandWaterFootprintPlan.Point> points)
        {
            var count = points?.Count ?? 0;
            hash.Append(count);
            for (var i = 0; i < count; i++)
            {
                var point = points[i];
                if (point == null)
                {
                    hash.Append(-1);
                    continue;
                }

                // The exact inputs AddPoint/ApplyPoint write. TargetWetWidthMeters is the width the radius
                // multiplier is derived from, so it is hashed rather than the derived multiplier.
                hash.Append(point.CenterXZ.x);
                hash.Append(point.CenterXZ.y);
                hash.Append(point.SurfaceWorldY);
                hash.Append(point.TargetWetWidthMeters);

                // BOTH WIDTHS, because the two answer different questions and either one changing must rebuild.
                // The rendered width reaches Crest; the carve opening reaches the TERRAIN, which this hash cannot
                // see - so without it, a carve-width edit kept the water root and left the trench at the old size.
                // The concealed overlap is derived from the pair and needs no term of its own.
                hash.Append(point.CarveOpeningWidthMeters);
                hash.Append(point.ConcealedEdgeOverlapMeters);
            }
        }
    }
}
