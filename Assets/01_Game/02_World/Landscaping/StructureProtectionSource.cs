// Base Building protection (PLAN §8.1): stamps 1.0 on every height sample whose sample cell overlaps a
// live structure footprint, excluding the structure whose own pad is being flattened.
//
// IStructureFootprints.Overlaps is binary and structure-wide, so the mask is built sample by sample:
// each sample is a SamplePitch x SamplePitch rect and the query decides whether any OTHER structure
// reaches it. That keeps the mask tied to the footprint instead of protecting the whole brush rect.
//
// The live tree has no runtime owner of StructureRegistryModel yet. LandscapingStructureFootprints is
// the registration seam Base Building calls when its registry exists. A player order is refused while
// none is registered (LandscapeRefusal.ProtectionUnavailable); a handler driven directly without a source
// (the L3 probe) still runs unprotected. The source reads the CURRENT registry on every query, so a
// registry that arrives late, or replaces an earlier one, is seen without a session restart.
using System;
using Zombera.Building;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class StructureProtectionSource : IStructureProtectionSource
    {
        private readonly IStructureFootprints _footprints;
        private readonly Func<IStructureFootprints> _footprintsProvider;
        private readonly StructureId _exclude;

        public StructureProtectionSource(IStructureFootprints footprints, StructureId exclude = default)
        {
            _footprints = footprints;
            _exclude = exclude;
        }

        private StructureProtectionSource(Func<IStructureFootprints> footprintsProvider, StructureId exclude)
        {
            _footprintsProvider = footprintsProvider;
            _exclude = exclude;
        }

        /// <summary>
        ///     One source that resolves <see cref="LandscapingStructureFootprints.Current" /> each time it is
        ///     read, so a registry registered (or replaced) after the session started is still consulted.
        /// </summary>
        public static StructureProtectionSource ForCurrentRegistry() =>
            new(() => LandscapingStructureFootprints.Current, default);

        public bool IsAvailable => ResolveFootprints() != null;

        public void Stamp(ProtectionMask mask, HeightPatch rect)
        {
            IStructureFootprints footprints = ResolveFootprints();
            if (footprints == null || mask == null || rect == null ||
                mask.Width != rect.Width || mask.Height != rect.Height)
            {
                return;
            }

            float half = LandscapeConstants.SamplePitch * 0.5f;
            var patchBounds = new Footprint2D(
                new Vec2(CentreMetres(rect.OriginX, rect.Width), CentreMetres(rect.OriginZ, rect.Height)),
                (rect.Width - 1) * LandscapeConstants.SamplePitch * 0.5f + half,
                (rect.Height - 1) * LandscapeConstants.SamplePitch * 0.5f + half,
                0f);
            if (!footprints.Overlaps(patchBounds, _exclude))
            {
                return;
            }

            for (int z = 0; z < rect.Height; z++)
            {
                float worldZ = WorldSampleGrid.MetresFromSample(rect.OriginZ + z);
                for (int x = 0; x < rect.Width; x++)
                {
                    float worldX = WorldSampleGrid.MetresFromSample(rect.OriginX + x);
                    var sample = new Footprint2D(new Vec2(worldX, worldZ), half, half, 0f);
                    if (footprints.Overlaps(sample, _exclude))
                    {
                        mask.SetBlend(x, z, 1f);
                    }
                }
            }
        }

        private IStructureFootprints ResolveFootprints() =>
            _footprintsProvider != null ? _footprintsProvider() : _footprints;

        private static float CentreMetres(int originSample, int count) =>
            WorldSampleGrid.MetresFromSample(originSample) +
            (count > 0 ? (count - 1) * LandscapeConstants.SamplePitch * 0.5f : 0f);
    }

    /// <summary>
    ///     The integration seam for the live <see cref="StructureRegistryModel" />. Base Building (or its
    ///     host) calls <see cref="Register" /> once the model exists; repeating it, or replacing it, is
    ///     allowed. Landscaping reads <see cref="Current" /> live at every order validation and every
    ///     handler stamp, never once at session start, so a registry arriving late works without a restart.
    ///     <see cref="Unregister" /> clears only the instance that is current, so a late teardown from a
    ///     dead session cannot drop the next session's registry.
    /// </summary>
    public static class LandscapingStructureFootprints
    {
        public static IStructureFootprints Current { get; private set; }

        public static void Register(IStructureFootprints footprints) => Current = footprints;

        public static void Unregister(IStructureFootprints footprints)
        {
            if (footprints != null && ReferenceEquals(Current, footprints))
            {
                Current = null;
            }
        }

        public static void Clear() => Current = null;
    }
}
