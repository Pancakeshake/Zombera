using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Chooses which city pads keep relief instead of being flattened.
    /// </summary>
    /// <remarks>
    ///     Cities keep their relief; every other settlement is graded flat. The soft blend only shapes
    ///     the ground the hydrology solve and erosion see, and the final city model restores natural
    ///     ground under the pads and levels each building footprint.
    /// </remarks>
    public static class PartialCityGrading
    {
        private const float PadExtent = 0.65f;
        private const float PadStrength = 0.45f;

        public static bool Contains(IReadOnlyList<CityFlattenPad> pads, Vector2 point)
        {
            if (pads == null) return false;
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad != null && pad.PartialGrading && pad.PlateauBoundsXZ.Contains(point))
                    return true;
            }
            return false;
        }

        public static bool HasPartialPad(IReadOnlyList<CityFlattenPad> pads)
        {
            if (pads == null) return false;
            foreach (var pad in pads)
                if (pad != null && pad.PartialGrading) return true;
            return false;
        }

        /// <summary>
        ///     Pads that may be stamped, i.e. the reconciled list at ApplyCityPads.
        /// </summary>
        /// <remarks>
        ///     Empty before the final reconcile on purpose: the reserve, erosion and water-carve passes then
        ///     behave exactly as the baseline build (whose all-partial pad set made this list empty), so the
        ///     water solve is validated against the same ground. ReconcilePads marks the pads
        ///     <see cref="CityFlattenPad.Reconciled" /> after hydrology is frozen, and from then on pads are
        ///     graded normally.
        /// </remarks>
        public static IReadOnlyList<CityFlattenPad> FlatPads(IReadOnlyList<CityFlattenPad> pads)
        {
            if (pads != null)
            {
                for (var i = 0; i < pads.Count; i++)
                    if (pads[i] != null && pads[i].Reconciled)
                        return pads;
            }

            return System.Array.Empty<CityFlattenPad>();
        }

        public static void ConfigureAndBlend(
            LandformField field,
            IReadOnlyList<WorldCitySite> sites,
            IReadOnlyList<CityFlattenPad> pads,
            RoadNetworkSettings settings,
            HydrologyPlan hydrology,
            bool cutPadHeight = true)
        {
            _ = settings;
            if (field?.WorldHeights == null || sites == null || pads == null)
                return;

            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null || !pad.HasSite || pad.SiteIndex >= sites.Count ||
                    sites[pad.SiteIndex] == null)
                    continue;

                // The soft blend only sets up the terrain the hydrology solve and erosion see; the
                // final city ground naturalizes the pads and levels each building footprint. With the
                // shape switch off the pad keeps natural ground and only the mask below still applies.
                if (cutPadHeight)
                    Blend(field, pad, hydrology);
                var type = sites[pad.SiteIndex].SiteType;
                if (type != CitySiteType.City && type != CitySiteType.Metropolis)
                    continue;

                pad.PartialGrading = true;
            }
        }

        private static void Blend(LandformField field, CityFlattenPad pad, HydrologyPlan hydrology)
        {
            var plateau = pad.PlateauBoundsXZ;
            var size = plateau.size * PadExtent;
            var core = new Rect(plateau.center - size * 0.5f, size);
            var falloff = Mathf.Max(1f, pad.FalloffMeters);
            var target = LandformFieldSampling.SampleBilinear(field, core.center.x, core.center.y);
            var outer = new Rect(core.min - Vector2.one * falloff, core.size + Vector2.one * (falloff * 2f));
            // The same water + bank band the pad plateau writers use: grading a bank narrows the
            // freeboard the water carve was validated against, which is how a town cuts a spill.
            var mask = hydrology != null
                ? PadWriteMask.Build(field, hydrology, outer,
                    Mathf.Max(1, Mathf.CeilToInt(MountainCitySettings.BankBandMeters / field.CellSize)))
                : null;
            CityPadCoreUtility.WorldToCellRect(field, outer, out var minX, out var maxX, out var minZ, out var maxZ);

            // Stage 7 runs before the water solve, so the ground it leaves is the ground the rivers are
            // solved on: keep that pass exactly as it was and remember the ground it started from. The
            // post-hydrology pass then cuts from that remembered ground only, so a town never lifts a
            // lot above its own land and the river keeps the course it was solved with.
            if (hydrology == null && pad.BlendSourceHeights == null && maxX >= minX && maxZ >= minZ)
            {
                var width = maxX - minX + 1;
                var height = maxZ - minZ + 1;
                var source = new float[width * height];
                for (var z = minZ; z <= maxZ; z++)
                for (var x = minX; x <= maxX; x++)
                    source[(z - minZ) * width + (x - minX)] = field.WorldHeights[field.Index(x, z)];
                pad.BlendSourceX0 = minX;
                pad.BlendSourceZ0 = minZ;
                pad.BlendSourceWidth = width;
                pad.BlendSourceHeight = height;
                pad.BlendSourceHeights = source;
            }

            for (var z = minZ; z <= maxZ; z++)
            for (var x = minX; x <= maxX; x++)
            {
                if (mask != null && mask.Blocked(x, z))
                    continue;
                if (CityPadReclaimPolicy.ShouldSkipWaterForTerrainWrite(hydrology, x, z, 0f))
                    continue;
                var distance = CityPadLandformFlattener.RoundedRectDistanceOutside(field.CellCenterXZ(x, z), core, 0f);
                var weight = PadStrength * (1f - Mathf.SmoothStep(0f, 1f, distance / falloff));
                var index = field.Index(x, z);
                var current = field.WorldHeights[index];
                var source = SourceHeight(pad, x, z, current);
                var blended = Mathf.Lerp(source, target, weight);
                // Before the water solve a town may only cut: the ground hydrology routes on is never
                // raised. After it, the blend cuts from the remembered natural ground (stage 19).
                field.WorldHeights[index] = Mathf.Min(hydrology == null ? current : source, blended);
            }
        }

        private static float SourceHeight(CityFlattenPad pad, int x, int z, float fallback)
        {
            if (pad.BlendSourceHeights == null)
                return fallback;
            var lx = x - pad.BlendSourceX0;
            var lz = z - pad.BlendSourceZ0;
            if (lx < 0 || lz < 0 || lx >= pad.BlendSourceWidth || lz >= pad.BlendSourceHeight)
                return fallback;
            return pad.BlendSourceHeights[lz * pad.BlendSourceWidth + lx];
        }
    }
}
