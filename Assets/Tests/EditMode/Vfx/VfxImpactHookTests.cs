using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Vfx;
using Zombera.Vfx.Editor;
using Zombera.Vfx.Runtime;

namespace Zombera.Tests.Vfx
{
    /// <summary>Every surface x impact hook resolves to a pack or in-house prefab: 0 unassigned hooks.</summary>
    public sealed class VfxImpactHookTests
    {
        // Splash is a water-only event, so dry surfaces leave it empty on purpose.
        private static readonly ImpactClass[] HookClasses =
        {
            ImpactClass.Bullet, ImpactClass.Pellet, ImpactClass.Blade, ImpactClass.Blunt, ImpactClass.Blocked,
            ImpactClass.Parried, ImpactClass.Explosion, ImpactClass.VehicleScrape, ImpactClass.Destruction
        };

        [Test]
        public void GeneratedRows_CoverEveryHook()
        {
            var rows = InHouseImpactRows.Build();
            var failures = new List<string>();
            foreach (var surface in Surfaces())
            {
                foreach (var cls in HookClasses)
                {
                    var matches = 0;
                    foreach (var row in rows)
                    {
                        if (row.Surface == surface && row.Class == cls && !string.IsNullOrEmpty(row.EffectKey)) matches++;
                    }

                    if (matches != 1) failures.Add(surface + "/" + cls + " rows=" + matches);
                }
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void GeneratedRows_ResolveThroughProviders()
        {
            var settings = VfxSettings.Load();
            Assert.IsNotNull(settings);
            var keys = new VfxKeyRegistry();
            var resolver = new VfxProviderResolver(settings.BuildProviders(keys), 1024);
            var failures = new List<string>();
            foreach (var row in InHouseImpactRows.Build())
            {
                if (string.IsNullOrEmpty(row.EffectKey)) continue;
                if (!Resolves(resolver, keys.GetOrRegister(row.EffectKey))) failures.Add(row.EffectKey);
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void SettingsMatrix_HasNoUnassignedHooks()
        {
            var settings = VfxSettings.Load();
            Assert.IsNotNull(settings);
            var keys = new VfxKeyRegistry();
            var resolver = new VfxProviderResolver(settings.BuildProviders(keys), 1024);
            var matrix = settings.BuildImpactMatrix(keys);
            var failures = new List<string>();
            foreach (var surface in Surfaces())
            {
                foreach (var cls in HookClasses)
                {
                    var row = matrix.Get(surface, cls);
                    if (!row.HasEffect || !Resolves(resolver, row.Effect)) failures.Add(surface + "/" + cls);
                }
            }

            Assert.IsEmpty(failures, failures.Count + " unassigned hooks:\n" + string.Join("\n", failures));
        }

        private static bool Resolves(VfxProviderResolver resolver, VfxKey key)
        {
            return resolver.Resolve(key, VfxLodBand.Near) != null
                || resolver.Resolve(key, VfxLodBand.Mid) != null
                || resolver.Resolve(key, VfxLodBand.Far) != null;
        }

        private static IEnumerable<SurfaceKind> Surfaces()
        {
            for (var value = 1; value <= InHouseImpactRows.NonUnknownSurfaceCount; value++)
            {
                yield return (SurfaceKind)value;
            }
        }
    }
}
