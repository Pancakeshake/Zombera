// Magazine/reload conservation: rounds are moved, never created, and a dry pull never goes negative.
using System;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class MagazineStateTests
    {
        [Test]
        public void Constructor_ClampsCapacityRoundsAndReserve()
        {
            var degenerate = new MagazineState(-5, 3, -2);
            Assert.That(degenerate.Capacity, Is.EqualTo(0));
            Assert.That(degenerate.Rounds, Is.EqualTo(0));
            Assert.That(degenerate.Reserve, Is.EqualTo(0));

            var loaded = new MagazineState(10, 25, 5);
            Assert.That(loaded.Capacity, Is.EqualTo(10));
            Assert.That(loaded.Rounds, Is.EqualTo(10));
            Assert.That(loaded.Reserve, Is.EqualTo(5));

            var negativeRounds = new MagazineState(10, -4, 0);
            Assert.That(negativeRounds.Rounds, Is.EqualTo(0));
        }

        [Test]
        public void IsFullAndMissingRounds_TrackTheMagazine()
        {
            var partial = new MagazineState(5, 2, 0);
            Assert.That(partial.IsFull, Is.False);
            Assert.That(partial.IsEmpty, Is.False);
            Assert.That(partial.MissingRounds, Is.EqualTo(3));

            var full = new MagazineState(5, 5, 0);
            Assert.That(full.IsFull, Is.True);
            Assert.That(full.MissingRounds, Is.EqualTo(0));
        }

        [Test]
        public void TryConsumeRound_FiresUntilEmptyThenRefuses()
        {
            var magazine = new MagazineState(3, 2, 5);

            Assert.That(magazine.TryConsumeRound(), Is.True);
            Assert.That(magazine.TryConsumeRound(), Is.True);
            Assert.That(magazine.Rounds, Is.EqualTo(0));
            Assert.That(magazine.IsEmpty, Is.True);

            Assert.That(magazine.TryConsumeRound(), Is.False);
            Assert.That(magazine.Rounds, Is.EqualTo(0), "a dry pull must never drive the magazine negative");
        }

        [Test]
        public void TryConsumeRound_OnAnEmptyMagazine_DoesNothing()
        {
            var magazine = new MagazineState(3, 0, 5);

            Assert.That(magazine.TryConsumeRound(), Is.False);
            Assert.That(magazine.Rounds, Is.EqualTo(0));
            Assert.That(magazine.Reserve, Is.EqualTo(5), "firing never touches the reserve");
        }

        [Test]
        public void AddReserve_IgnoresZeroAndNegativeRounds()
        {
            var magazine = new MagazineState(5, 5, 4);

            magazine.AddReserve(0);
            magazine.AddReserve(-3);

            Assert.That(magazine.Reserve, Is.EqualTo(4), "a reserve can never be reduced through AddReserve");

            magazine.AddReserve(6);
            Assert.That(magazine.Reserve, Is.EqualTo(10));
        }
    }

    [TestFixture]
    public sealed class ReloadStateTests
    {
        [Test]
        public void Constructor_RejectsAMissingMagazine()
        {
            Assert.Throws<ArgumentNullException>(() => new ReloadState(null));
            Assert.Throws<ArgumentNullException>(() => new ReloadState(null, null, null));
        }

        [Test]
        public void TryStart_RefusesFullEmptyReserveAndRunningReload()
        {
            var full = new MagazineState(5, 5, 10);
            Assert.That(new ReloadState(full).TryStart(0.0, 1f), Is.False, "a full magazine has nothing to load");

            var noReserve = new MagazineState(5, 0, 0);
            Assert.That(new ReloadState(noReserve).TryStart(0.0, 1f), Is.False, "no reserve means no reload");

            var magazine = new MagazineState(5, 0, 3);
            var reload = new ReloadState(magazine);
            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            Assert.That(reload.IsReloading, Is.True);
            Assert.That(reload.TryStart(0.5, 1f), Is.False, "a second start must not restart the timer");
        }

        [Test]
        public void Tick_CompletesExactlyAtDurationAndOnlyOnce()
        {
            var magazine = new MagazineState(10, 0, 3);
            var reload = new ReloadState(magazine);

            Assert.That(reload.TryStart(100.0, 2f), Is.True);
            Assert.That(reload.Tick(101.999), Is.False);
            Assert.That(magazine.Rounds, Is.EqualTo(0));

            Assert.That(reload.Tick(102.0), Is.True);
            Assert.That(reload.IsReloading, Is.False);
            Assert.That(magazine.Rounds, Is.EqualTo(3));
            Assert.That(magazine.Reserve, Is.EqualTo(0));
            Assert.That(reload.Tick(200.0), Is.False, "completion is reported exactly once");
        }

        [Test]
        public void Tick_MovesOnlyTheMissingRoundsTheReserveCanPay()
        {
            var magazine = new MagazineState(10, 7, 2);
            var reload = new ReloadState(magazine);

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(magazine.Rounds, Is.EqualTo(9), "the reserve only had two of the three missing rounds");
            Assert.That(magazine.Reserve, Is.EqualTo(0));
        }

        [Test]
        public void Tick_LeavesTheUnusedReserveAlone()
        {
            var magazine = new MagazineState(10, 7, 10);
            var reload = new ReloadState(magazine);

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(magazine.Rounds, Is.EqualTo(10));
            Assert.That(magazine.Reserve, Is.EqualTo(7), "only the three missing rounds are transferred");
        }

        [Test]
        public void FireReloadAndCancel_ConserveEveryRound()
        {
            var magazine = new MagazineState(5, 5, 7);
            var reload = new ReloadState(magazine);

            for (var shot = 0; shot < 5; shot++)
            {
                Assert.That(magazine.TryConsumeRound(), Is.True);
            }

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            reload.Cancel();
            Assert.That(reload.Tick(10.0), Is.False, "a cancelled reload never completes");
            Assert.That(magazine.Rounds, Is.EqualTo(0));
            Assert.That(magazine.Reserve, Is.EqualTo(7), "cancelling must not spend reserve or add rounds");

            Assert.That(reload.TryStart(10.0, 1f), Is.True);
            Assert.That(reload.Tick(11.0), Is.True);
            Assert.That(magazine.Rounds, Is.EqualTo(5));
            Assert.That(magazine.Reserve, Is.EqualTo(2));

            for (var shot = 0; shot < 3; shot++)
            {
                Assert.That(magazine.TryConsumeRound(), Is.True);
            }

            Assert.That(magazine.Rounds, Is.EqualTo(2));
            Assert.That(reload.TryStart(20.0, 1f), Is.True);
            Assert.That(reload.Tick(21.0), Is.True);

            Assert.That(magazine.Rounds, Is.EqualTo(4), "two reserve rounds top up the three missing");
            Assert.That(magazine.Reserve, Is.EqualTo(0));
            Assert.That(magazine.Rounds + magazine.Reserve, Is.EqualTo(4), "eight shots fired, four rounds left of twelve");
        }

        [Test]
        public void Progress01_IsClampedAndClearsWhenNotReloading()
        {
            var magazine = new MagazineState(10, 0, 5);
            var reload = new ReloadState(magazine);

            Assert.That(reload.Progress01(0.0), Is.EqualTo(0f), "no reload under way");

            Assert.That(reload.TryStart(10.0, 4f), Is.True);
            Assert.That(reload.Progress01(9.0), Is.EqualTo(0f), "a clock before the start reports zero");
            Assert.That(reload.Progress01(10.0), Is.EqualTo(0f));
            Assert.That(reload.Progress01(12.0), Is.EqualTo(0.5f).Within(1e-5));
            Assert.That(reload.Progress01(14.0), Is.EqualTo(1f));
            Assert.That(reload.Progress01(20.0), Is.EqualTo(1f), "progress never exceeds one");

            reload.Cancel();
            Assert.That(reload.Progress01(12.0), Is.EqualTo(0f), "a cancelled reload has no progress");
        }

        [Test]
        public void ZeroDurationReload_CompletesOnTheNextTick()
        {
            var magazine = new MagazineState(2, 0, 1);
            var reload = new ReloadState(magazine);

            Assert.That(reload.TryStart(5.0, 0f), Is.True);
            Assert.That(reload.Progress01(5.0), Is.EqualTo(1f), "an instant reload is complete while it is still running");
            Assert.That(reload.Tick(5.0), Is.True);

            Assert.That(magazine.Rounds, Is.EqualTo(1));
            Assert.That(magazine.Reserve, Is.EqualTo(0));
        }

        [Test]
        public void NegativeDuration_BehavesLikeAnInstantReload()
        {
            var magazine = new MagazineState(2, 0, 1);
            var reload = new ReloadState(magazine);

            Assert.That(reload.TryStart(5.0, -4f), Is.True);
            Assert.That(reload.Tick(5.0), Is.True);
            Assert.That(magazine.Rounds, Is.EqualTo(1));
        }

        [Test]
        public void ExternalSource_OwnsTheRoundsAndIsNotDoubleSpent()
        {
            var magazine = new MagazineState(10, 2, 100);
            var source = new FakeAmmoSource();
            source.Set("9mm", 20);
            var reload = new ReloadState(magazine, source, "9mm");

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(source.TakeCalls, Is.EqualTo(1));
            Assert.That(source.LastAmmoId, Is.EqualTo("9mm"));
            Assert.That(source.LastRequested, Is.EqualTo(8), "only the missing rounds are requested");
            Assert.That(source.CountAvailable("9mm"), Is.EqualTo(12));
            Assert.That(magazine.Rounds, Is.EqualTo(10));
            Assert.That(magazine.Reserve, Is.EqualTo(100), "the ledger debt must not be decremented as well");
        }

        [Test]
        public void ExternalSource_ZeroAvailableRefusesStartEvenWhenTheMagazineReserveIsFull()
        {
            var magazine = new MagazineState(10, 0, 50);
            var source = new FakeAmmoSource();
            var reload = new ReloadState(magazine, source, "9mm");

            Assert.That(reload.TryStart(0.0, 1f), Is.False, "an external source owns the reserve; Magazine.Reserve is only a debt");
            Assert.That(reload.IsReloading, Is.False);
        }

        [Test]
        public void ExternalSource_PartialTakeMovesOnlyWhatWasTaken()
        {
            var magazine = new MagazineState(10, 2, 0);
            var source = new FakeAmmoSource();
            source.Set("shell", 3);
            var reload = new ReloadState(magazine, source, "shell");

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(source.LastRequested, Is.EqualTo(3), "the request is capped to what the source reports holding");
            Assert.That(magazine.Rounds, Is.EqualTo(5), "three rounds were all the source had");
            Assert.That(source.CountAvailable("shell"), Is.EqualTo(0));
        }

        [Test]
        public void Rebind_NullRestoresTheMagazineReservePath()
        {
            var magazine = new MagazineState(10, 0, 4);
            var source = new FakeAmmoSource();
            source.Set("9mm", 5);
            var reload = new ReloadState(magazine, source, "9mm");

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            reload.Rebind(null);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(magazine.Rounds, Is.EqualTo(4), "the magazine's own reserve is the store again");
            Assert.That(magazine.Reserve, Is.EqualTo(0));
            Assert.That(source.TakeCalls, Is.EqualTo(0), "the detached source is never touched");
            Assert.That(source.CountAvailable("9mm"), Is.EqualTo(5));
        }

        [Test]
        public void Rebind_FinishesARunningReloadOnTheNewSource()
        {
            var magazine = new MagazineState(10, 0, 0);
            var first = new FakeAmmoSource();
            first.Set("9mm", 5);
            var second = new FakeAmmoSource();
            second.Set("9mm", 2);
            var reload = new ReloadState(magazine, first, "9mm");

            Assert.That(reload.TryStart(0.0, 1f), Is.True);
            reload.Rebind(second);
            Assert.That(reload.Tick(1.0), Is.True);

            Assert.That(second.TakeCalls, Is.EqualTo(1));
            Assert.That(magazine.Rounds, Is.EqualTo(2));
            Assert.That(first.TakeCalls, Is.EqualTo(0), "rebinding before completion leaves the old source untouched");
        }
    }
}
