// Dry-fire / out-of-ammo / resume policy: what is allowed to look like gun ammo.
using NUnit.Framework;
using Zombera.Combat;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class GunAmmoSnapshotTests
    {
        [Test]
        public void CanResume_NeverCountsTheMeleeMagazine()
        {
            var meleeOnly = new GunAmmoSnapshot(1, 0, 0, 0, false);
            Assert.That(meleeOnly.CanResume, Is.False, "CurrentAmmo while melee is in hand is not gun ammo");

            var manyMeleeRounds = new GunAmmoSnapshot(100, 0, 0, 0, true);
            Assert.That(manyMeleeRounds.CanResume, Is.False);
        }

        [Test]
        public void CanResume_CountsRememberedOrBagRounds()
        {
            Assert.That(new GunAmmoSnapshot(1, 1, 0, 0, false).CanResume, Is.True, "the stowed gun's own magazine");
            Assert.That(new GunAmmoSnapshot(1, 0, 1, 0, false).CanResume, Is.True, "a live bag round");
            Assert.That(new GunAmmoSnapshot(1, 0, 0, 0, true).CanResume, Is.False, "no rounds anywhere");
        }

        [Test]
        public void CanResume_OnlyCountsADebtTheBagCanAccept()
        {
            Assert.That(new GunAmmoSnapshot(1, 0, 0, 3, true).CanResume, Is.True, "a payable debt becomes ammo on reload");
            Assert.That(new GunAmmoSnapshot(1, 0, 0, 3, false).CanResume, Is.False, "a refused debt is not ammo");
            Assert.That(new GunAmmoSnapshot(1, 0, 0, 0, true).CanResume, Is.False);
        }

        [Test]
        public void CanResume_NegativeFactsAreNotAmmo()
        {
            var snapshot = new GunAmmoSnapshot(0, -4, -2, -3, true);
            Assert.That(snapshot.CanResume, Is.False);
        }
    }

    [TestFixture]
    public sealed class EmptyMagazineResponseTests
    {
        [Test]
        public void ShouldAttemptReload_RequiresEveryGuard()
        {
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(true, false, false, 1), Is.True);
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(false, false, false, 1), Is.False, "no auto-reload");
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(true, true, false, 1), Is.False, "a full magazine");
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(true, false, true, 1), Is.False, "already reloading");
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(true, false, false, 0), Is.False, "no reserve");
            Assert.That(EmptyMagazineResponse.ShouldAttemptReload(true, false, false, -1), Is.False);
        }

        [Test]
        public void ShouldPublishDryFire_OnlyWhenNothingIsReloading()
        {
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(false, false), Is.True);
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(true, false), Is.False, "a reload started: not dry");
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(false, true), Is.False, "a reload is running: not dry");
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(true, true), Is.False);
        }

        [Test]
        public void EmptyPull_WithReserve_AutoReloadsSilently()
        {
            var attempt = EmptyMagazineResponse.ShouldAttemptReload(true, false, false, 5);

            Assert.That(attempt, Is.True);
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(attempt, false), Is.False, "no click before an automatic reload");
        }

        [Test]
        public void EmptyPull_WithoutReserve_Clicks()
        {
            var attempt = EmptyMagazineResponse.ShouldAttemptReload(true, false, false, 0);

            Assert.That(attempt, Is.False);
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(attempt, false), Is.True);
        }

        [Test]
        public void EmptyPull_DuringAReload_IsSilentAndDoesNotAttemptAnother()
        {
            var attempt = EmptyMagazineResponse.ShouldAttemptReload(true, false, true, 5);

            Assert.That(attempt, Is.False);
            Assert.That(EmptyMagazineResponse.ShouldPublishDryFire(attempt, true), Is.False);
        }
    }

    [TestFixture]
    public sealed class OutOfAmmoResponseTests
    {
        [Test]
        public void IsOutOfAmmo_RequiresAnEmptyIdleDryGun()
        {
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 0, false, false, 0), Is.True);
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 0, false, false, -2), Is.True);
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(false, 0, false, false, 0), Is.False, "no firearm");
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 1, false, false, 0), Is.False, "still loaded");
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 0, true, false, 0), Is.False, "reload running");
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 0, false, true, 0), Is.False, "reload just started");
            Assert.That(OutOfAmmoResponse.IsOutOfAmmo(true, 0, false, false, 1), Is.False, "reserve available");
        }

        [Test]
        public void Decide_CoversEveryBranch()
        {
            Assert.That(OutOfAmmoResponse.Decide(false, 0, false, false, 0, true), Is.EqualTo(OutOfAmmoState.Fight), "no gun");
            Assert.That(OutOfAmmoResponse.Decide(true, 1, false, false, 0, false), Is.EqualTo(OutOfAmmoState.Fight), "loaded");
            Assert.That(OutOfAmmoResponse.Decide(true, 0, true, false, 0, false), Is.EqualTo(OutOfAmmoState.Reload), "running");
            Assert.That(OutOfAmmoResponse.Decide(true, 0, false, true, 0, false), Is.EqualTo(OutOfAmmoState.Reload), "started");
            Assert.That(OutOfAmmoResponse.Decide(true, 0, false, false, 2, false), Is.EqualTo(OutOfAmmoState.Reload), "bag rounds");
            Assert.That(OutOfAmmoResponse.Decide(true, 0, false, false, 0, true), Is.EqualTo(OutOfAmmoState.SwapToMelee));
            Assert.That(OutOfAmmoResponse.Decide(true, 0, false, false, 0, false), Is.EqualTo(OutOfAmmoState.Retreat));
            Assert.That(OutOfAmmoResponse.Decide(true, 0, false, false, -1, true), Is.EqualTo(OutOfAmmoState.SwapToMelee));
        }

        [Test]
        public void IsBranch_OnlySwapAndRetreat()
        {
            Assert.That(OutOfAmmoResponse.IsBranch(OutOfAmmoState.Fight), Is.False);
            Assert.That(OutOfAmmoResponse.IsBranch(OutOfAmmoState.Reload), Is.False);
            Assert.That(OutOfAmmoResponse.IsBranch(OutOfAmmoState.SwapToMelee), Is.True);
            Assert.That(OutOfAmmoResponse.IsBranch(OutOfAmmoState.Retreat), Is.True);
        }

        [Test]
        public void ResolveSwap_FailureBecomesRetreat()
        {
            Assert.That(OutOfAmmoResponse.ResolveSwap(true), Is.EqualTo(OutOfAmmoState.SwapToMelee));
            Assert.That(OutOfAmmoResponse.ResolveSwap(false), Is.EqualTo(OutOfAmmoState.Retreat));
        }

        [Test]
        public void ShouldResumeGun_OnlyFromABranchAndOnlyWithAmmo()
        {
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.Fight, true), Is.False, "a fight never resumes");
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.Reload, true), Is.False, "a reload never resumes");
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.SwapToMelee, true), Is.True);
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.Retreat, true), Is.True);
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.Retreat, false), Is.False, "an unchanged fact never flickers");
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(OutOfAmmoState.SwapToMelee, false), Is.False);
        }

        [Test]
        public void OutOfAmmoSequence_SwapsThenResumesOnlyWhenTheGunReallyHasAmmo()
        {
            var first = OutOfAmmoResponse.Decide(true, 0, false, false, 0, true);
            Assert.That(first, Is.EqualTo(OutOfAmmoState.SwapToMelee));
            Assert.That(OutOfAmmoResponse.IsBranch(first), Is.True);

            var afterRefusedSwap = OutOfAmmoResponse.ResolveSwap(false);
            Assert.That(afterRefusedSwap, Is.EqualTo(OutOfAmmoState.Retreat));

            Assert.That(OutOfAmmoResponse.ShouldResumeGun(afterRefusedSwap, false), Is.False);
            Assert.That(OutOfAmmoResponse.ShouldResumeGun(afterRefusedSwap, true), Is.True, "a real gun round ends the retreat");

            var withReserve = OutOfAmmoResponse.Decide(true, 0, false, false, 1, false);
            Assert.That(OutOfAmmoResponse.IsBranch(withReserve), Is.False, "a payable reserve is a reload, not a branch");
        }
    }
}
