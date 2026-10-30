using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Combat;

namespace Zombera.Audio.Tests
{
    public sealed class SfxWeaponCueSelectorTests
    {
        // One row per enum member: Enum.GetValues drives the loop, so a new WeaponKind with no row fails.
        private static readonly Dictionary<WeaponKind, SfxCueKind?> FiredCues = new()
        {
            { WeaponKind.Pistol, SfxCueKind.GunPistolFire },
            { WeaponKind.Rifle, SfxCueKind.Gunshot },
            { WeaponKind.Shotgun, SfxCueKind.GunShotgunFire },
            { WeaponKind.Bow, null }
        };

        private static readonly Dictionary<(WeaponKind, WeaponReloadPhase), SfxCueKind?> ReloadCues = new()
        {
            { (WeaponKind.Pistol, WeaponReloadPhase.Started), SfxCueKind.GunReload },
            { (WeaponKind.Pistol, WeaponReloadPhase.Completed), SfxCueKind.GunReloadDone },
            { (WeaponKind.Pistol, WeaponReloadPhase.Cancelled), null },
            { (WeaponKind.Rifle, WeaponReloadPhase.Started), SfxCueKind.GunReload },
            { (WeaponKind.Rifle, WeaponReloadPhase.Completed), SfxCueKind.GunReloadDone },
            { (WeaponKind.Rifle, WeaponReloadPhase.Cancelled), null },
            { (WeaponKind.Shotgun, WeaponReloadPhase.Started), SfxCueKind.GunReloadShotgun },
            { (WeaponKind.Shotgun, WeaponReloadPhase.Completed), SfxCueKind.GunPump },
            { (WeaponKind.Shotgun, WeaponReloadPhase.Cancelled), null },
            { (WeaponKind.Bow, WeaponReloadPhase.Started), null },
            { (WeaponKind.Bow, WeaponReloadPhase.Completed), null },
            { (WeaponKind.Bow, WeaponReloadPhase.Cancelled), null }
        };

        private static readonly Dictionary<WeaponKind, SfxCueKind?> DryFireCues = new()
        {
            { WeaponKind.Pistol, SfxCueKind.GunDryFire },
            { WeaponKind.Rifle, SfxCueKind.GunDryFire },
            { WeaponKind.Shotgun, SfxCueKind.GunDryFire },
            { WeaponKind.Bow, null }
        };

        [Test]
        public void Fired_MapsEveryKind()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                Assert.That(FiredCues.ContainsKey(kind), Is.True, "no fired row for WeaponKind." + kind);
                AssertCue(FiredCues[kind], SfxWeaponCueSelector.SelectFired(kind, false), "fired " + kind);
            }
        }

        [Test]
        public void Fired_SuppressedMapsEveryKindToSuppressed()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                AssertCue(SfxCueKind.GunSuppressedFire, SfxWeaponCueSelector.SelectFired(kind, true),
                    "suppressed " + kind);
            }
        }

        [Test]
        public void Fired_SuppressedRifleIsNotGunshot()
        {
            AssertCue(SfxCueKind.GunSuppressedFire, SfxWeaponCueSelector.SelectFired(WeaponKind.Rifle, true),
                "suppressed rifle");
            Assert.That(SfxWeaponCueSelector.SelectFired(WeaponKind.Rifle, true) == SfxCueKind.Gunshot, Is.False);
        }

        [Test]
        public void Fired_GunshotIsReachableOnlyFromAnUnsuppressedRifle()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                var expected = kind == WeaponKind.Rifle;
                Assert.That(SfxWeaponCueSelector.SelectFired(kind, false) == SfxCueKind.Gunshot, Is.EqualTo(expected),
                    "unsuppressed " + kind);
                Assert.That(SfxWeaponCueSelector.SelectFired(kind, true) == SfxCueKind.Gunshot, Is.False,
                    "suppressed " + kind);
            }
        }

        [Test]
        public void Fired_ShotgunWithEightPelletsIsOneCue()
        {
            var shot = new WeaponFiredEvent { Kind = WeaponKind.Shotgun, Suppressed = false, PelletCount = 8 };
            AssertCue(SfxCueKind.GunShotgunFire, SfxWeaponCueSelector.SelectFired(shot.Kind, shot.Suppressed),
                "8-pellet shotgun");
            var parameters = typeof(SfxWeaponCueSelector)
                .GetMethod(nameof(SfxWeaponCueSelector.SelectFired)).GetParameters();
            Assert.That(parameters.Length, Is.EqualTo(2), "PelletCount must not be an input: 8 pellets = 1 cue");
        }

        [Test]
        public void Reload_MapsEveryKindAndPhase()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                foreach (WeaponReloadPhase phase in Enum.GetValues(typeof(WeaponReloadPhase)))
                {
                    var key = (kind, phase);
                    Assert.That(ReloadCues.ContainsKey(key), Is.True, "no reload row for " + key);
                    AssertCue(ReloadCues[key], SfxWeaponCueSelector.SelectReload(kind, phase), "reload " + key);
                }
            }
        }

        [Test]
        public void Reload_CancelledIsSilentForEveryKind()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                Assert.That(SfxWeaponCueSelector.SelectReload(kind, WeaponReloadPhase.Cancelled).HasValue, Is.False,
                    kind.ToString());
            }
        }

        [Test]
        public void Reload_ShotgunRacksThenPumps()
        {
            Assert.That(SfxWeaponCueSelector.SelectReload(WeaponKind.Shotgun, WeaponReloadPhase.Started),
                Is.EqualTo(SfxCueKind.GunReloadShotgun));
            Assert.That(SfxWeaponCueSelector.SelectReload(WeaponKind.Shotgun, WeaponReloadPhase.Completed),
                Is.EqualTo(SfxCueKind.GunPump));
        }

        [Test]
        public void DryFire_MapsEveryKind()
        {
            foreach (WeaponKind kind in Enum.GetValues(typeof(WeaponKind)))
            {
                Assert.That(DryFireCues.ContainsKey(kind), Is.True, "no dry-fire row for WeaponKind." + kind);
                AssertCue(DryFireCues[kind], SfxWeaponCueSelector.SelectDryFire(kind), "dry fire " + kind);
            }
        }

        // Owner's case: a dry fire can arrive once just before an auto-reload even with reserve ammo. The click
        // then the reload is correct behaviour, so the selector keeps both cues instead of suppressing the click.
        [Test]
        public void DryFireThenReloadStarted_EachStillSelectsACue()
        {
            Assert.That(SfxWeaponCueSelector.SelectDryFire(WeaponKind.Rifle), Is.EqualTo(SfxCueKind.GunDryFire),
                "dry fire must stay audible");
            Assert.That(SfxWeaponCueSelector.SelectReload(WeaponKind.Rifle, WeaponReloadPhase.Started),
                Is.EqualTo(SfxCueKind.GunReload), "reload started must stay audible");
        }

        [Test]
        public void Hit_MapsUnitAndWorldOncePerEvent()
        {
            AssertCue(SfxCueKind.BulletImpactFlesh, SfxWeaponCueSelector.SelectHit(true), "unit victim");
            AssertCue(SfxCueKind.BulletImpactWorld, SfxWeaponCueSelector.SelectHit(false), "world hit");
        }

        private static void AssertCue(SfxCueKind? expected, SfxCueKind? actual, string label)
        {
            if (expected.HasValue)
            {
                Assert.That(actual, Is.EqualTo(expected.Value), label);
                return;
            }

            Assert.That(actual.HasValue, Is.False, label + " must be silent, got " + actual);
        }
    }
}
