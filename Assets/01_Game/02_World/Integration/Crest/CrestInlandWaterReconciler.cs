using System.Collections.Generic;
using Crest;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Keeps generated Crest inland water in sync with the plan by UPDATING roots in place, and only
    /// creating or destroying the difference.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY NOT just clear and rebuild. It did that, and clearing was the entire cost of the water stage.
    ///     Measured in the editor log: <c>WaterBodies: destroyed folder with 284 transform(s) in 190615ms</c>
    ///     against <c>spawnRivers=728ms</c>. The same destroy on 331 objects had taken 24,649 ms earlier in the
    ///     same session, and 1-2 transforms take 0 ms - so the cost is not proportional to object count and is
    ///     not per-object work in our code. It is the editor bookkeeping <c>DestroyImmediate</c> forces when it
    ///     mutates the scene, and it degrades as the session goes on.
    ///     </para>
    ///     <para>
    ///     A reconciliation performs NO scene mutation when the plan has not changed, which is the common case:
    ///     the same authored course rebuilt. Each generated root serializes a
    ///     <see cref="CrestWaterRootFingerprint" /> of its contents, so an unchanged root is skipped before any
    ///     write - not merely updated to the same values. That keeps a repeat build from paying the point writes
    ///     and the spline mesh rebuild that made it expensive.
    ///     </para>
    ///     <para>
    ///     Roots are matched by NAME, and names are derived from stable ids, so the match survives a rebuild.
    ///     Name-matching rather than index is what makes this safe when the river count or order changes.
    ///     </para>
    /// </remarks>
    internal static class CrestInlandWaterReconciler
    {
        /// <summary>What one generated root should contain.</summary>
        internal readonly struct RootSpec
        {
            public readonly string Name;
            public readonly IReadOnlyList<InlandWaterFootprintPlan.Point> Points;
            public readonly CrestInlandSplineFactory.SplineStackSettings Settings;

            /// <summary>
            ///     Fingerprint of everything this spec describes. Reconciliation compares it against the value the
            ///     root recorded when it was last written, and skips the root entirely on a match.
            /// </summary>
            public readonly ulong Fingerprint;

            public RootSpec(
                string name,
                IReadOnlyList<InlandWaterFootprintPlan.Point> points,
                in CrestInlandSplineFactory.SplineStackSettings settings)
            {
                Name = name;
                Points = points;
                Settings = settings;
                Fingerprint = CrestWaterFingerprints.Compute(name, points, settings);
            }
        }

        /// <summary>
        ///     Brings <paramref name="parent" /> in line with <paramref name="specs" />. Returns how many wanted
        ///     roots are present, and reports what had to change.
        /// </summary>
        internal static int Reconcile(Transform parent, IReadOnlyList<RootSpec> specs, out int created,
            out int updated, out int unchanged, out int removed)
        {
            created = 0;
            updated = 0;
            unchanged = 0;
            removed = 0;
            if (parent == null)
                return 0;

            var existing = new Dictionary<string, GameObject>(parent.childCount);
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (!existing.ContainsKey(child.name))
                    existing[child.name] = child.gameObject;
            }

            var wanted = new HashSet<string>();
            for (var i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                if (string.IsNullOrEmpty(spec.Name) || spec.Points == null || spec.Points.Count < 2)
                    continue;
                wanted.Add(spec.Name);

                existing.TryGetValue(spec.Name, out var root);
                if (root == null)
                {
                    CrestInlandSplineFactory.Build(parent, spec.Name, spec.Points, spec.Settings);
                    created++;
                    continue;
                }

                // UNCHANGED: the root already records this exact fingerprint, so re-writing its settings and
                // points would only reproduce what is already there - at the cost of every point write plus a
                // full spline mesh rebuild. This is the common case on a repeat build, and it must perform NO
                // scene mutation at all: no writes, no UpdateSpline, no activate/deactivate, no re-registration.
                var fingerprint = root.GetComponent<CrestWaterRootFingerprint>();
                if (fingerprint != null && fingerprint.Matches(spec.Fingerprint))
                {
                    unchanged++;
                    continue;
                }

                CrestInlandSplineFactory.Update(root, parent, spec.Name, spec.Points, spec.Settings);
                updated++;
            }

            // Anything we generated that the plan no longer wants. These are the only destroys left, and on a
            // repeat build there are none at all.
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                if (wanted.Contains(child.name))
                    continue;
                if (!IsGeneratedRootName(child.name))
                    continue;

                if (Application.isPlaying)
                    Object.Destroy(child.gameObject);
                else
                    Object.DestroyImmediate(child.gameObject);
                removed++;
            }

            return created + updated + unchanged;
        }

        /// <summary>
        ///     True when a root name is one this system generates, so an unrelated object parked in the folder is
        ///     never deleted.
        /// </summary>
        private static bool IsGeneratedRootName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return name.StartsWith("River_", System.StringComparison.Ordinal)
                   || name.StartsWith("Lake_", System.StringComparison.Ordinal)
                   || name.StartsWith("CrestRiver_", System.StringComparison.Ordinal)
                   || name.StartsWith("CrestLake_", System.StringComparison.Ordinal)
                   || name.StartsWith("RiverSystem_", System.StringComparison.Ordinal);
        }

        /// <summary>Counts transforms under a set of roots, for the build's diagnostic line.</summary>
        internal static int CountTransforms(Transform parent)
        {
            if (parent == null)
                return 0;
            return parent.GetComponentsInChildren<Transform>(true).Length;
        }
    }
}
