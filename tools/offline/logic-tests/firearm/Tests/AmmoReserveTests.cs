// Reserve ledger, retry policy, default ammo source and the per-weapon magazine memory.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class AmmoReserveLedgerTests
    {
        [Test]
        public void GrantIfAbsent_GrantsOnlyTheFirstTime()
        {
            var reserves = new Dictionary<string, int>();

            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, "rifle", 30), Is.EqualTo(30));
            Assert.That(reserves["rifle"], Is.EqualTo(30));

            Assert.That(
                AmmoReserveLedger.GrantIfAbsent(reserves, "rifle", 999),
                Is.EqualTo(30),
                "an existing entry must never be topped up");

            AmmoReserveLedger.Clear(reserves, "rifle");

            Assert.That(reserves.ContainsKey("rifle"), Is.True, "Clear keeps the key so a grant cannot repeat");
            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, "rifle", 30), Is.EqualTo(0));
            Assert.That(reserves["rifle"], Is.EqualTo(0));
        }

        [Test]
        public void GrantIfAbsent_ClampsTheGrantAndIgnoresBadInputs()
        {
            var reserves = new Dictionary<string, int>();

            Assert.That(AmmoReserveLedger.GrantIfAbsent(null, "rifle", 30), Is.EqualTo(0));
            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, null, 30), Is.EqualTo(0));
            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, string.Empty, 30), Is.EqualTo(0));
            Assert.That(reserves.Count, Is.EqualTo(0), "an invalid weapon id must not create an entry");

            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, "pistol", -5), Is.EqualTo(0));
            Assert.That(reserves.ContainsKey("pistol"), Is.True);
            Assert.That(reserves["pistol"], Is.EqualTo(0));

            Assert.That(AmmoReserveLedger.GrantIfAbsent(reserves, "smg", 0), Is.EqualTo(0));
            Assert.That(reserves.ContainsKey("smg"), Is.True);
            Assert.That(
                AmmoReserveLedger.GrantIfAbsent(reserves, "smg", 50),
                Is.EqualTo(0),
                "a zero grant still counts as already granted");
        }

        [Test]
        public void ReadAndSet_ClampNegativeDebtToZero()
        {
            var reserves = new Dictionary<string, int> { ["smg"] = 7 };

            Assert.That(AmmoReserveLedger.Read(reserves, "smg"), Is.EqualTo(7));
            Assert.That(AmmoReserveLedger.Read(reserves, "absent"), Is.EqualTo(0));
            Assert.That(AmmoReserveLedger.Read(null, "smg"), Is.EqualTo(0));
            Assert.That(AmmoReserveLedger.Read(reserves, null), Is.EqualTo(0));

            AmmoReserveLedger.Set(reserves, "smg", -3);
            Assert.That(reserves["smg"], Is.EqualTo(0), "Set clamps a negative debt to zero");
            Assert.That(AmmoReserveLedger.Read(reserves, "smg"), Is.EqualTo(0));

            AmmoReserveLedger.Set(reserves, "smg", 4);
            Assert.That(reserves["smg"], Is.EqualTo(4));

            AmmoReserveLedger.Set(reserves, "absent", -1);
            Assert.That(reserves["absent"], Is.EqualTo(0));
            Assert.That(reserves.ContainsKey("absent"), Is.True);
        }

        [Test]
        public void Read_IgnoresANegativeStoredEntry()
        {
            var reserves = new Dictionary<string, int> { ["broken"] = -5 };

            Assert.That(AmmoReserveLedger.Read(reserves, "broken"), Is.EqualTo(0), "a debt can never read negative");
        }

        [Test]
        public void VisibleReserve_ExternalSourceOwnsTheShownCount()
        {
            Assert.That(AmmoReserveLedger.VisibleReserve(true, 99, 3), Is.EqualTo(3));
            Assert.That(AmmoReserveLedger.VisibleReserve(true, 99, 0), Is.EqualTo(0));
            Assert.That(AmmoReserveLedger.VisibleReserve(true, 99, -2), Is.EqualTo(0), "a HUD never shows a negative count");
            Assert.That(AmmoReserveLedger.VisibleReserve(false, 9, 3), Is.EqualTo(9));
            Assert.That(AmmoReserveLedger.VisibleReserve(false, 0, 99), Is.EqualTo(0), "the default source ignores the external count");
        }
    }

    [TestFixture]
    public sealed class AmmoReserveRetryTests
    {
        [Test]
        public void RetryIfOwed_DoesNothingWithoutAnOwedEntry()
        {
            var calls = 0;
            Action settle = () => calls++;

            Assert.That(AmmoReserveRetry.RetryIfOwed(new Dictionary<string, int>(), "rifle", settle), Is.False);
            Assert.That(AmmoReserveRetry.RetryIfOwed(new Dictionary<string, int> { ["rifle"] = 0 }, "rifle", settle), Is.False);
            Assert.That(AmmoReserveRetry.RetryIfOwed(new Dictionary<string, int> { ["rifle"] = -2 }, "rifle", settle), Is.False);
            Assert.That(AmmoReserveRetry.RetryIfOwed(null, "rifle", settle), Is.False);

            Assert.That(calls, Is.EqualTo(0), "a settled or absent ledger entry costs no settle call");
        }

        [Test]
        public void RetryIfOwed_WithoutACallback_MakesNoAttempt()
        {
            var reserves = new Dictionary<string, int> { ["rifle"] = 5 };

            Assert.That(AmmoReserveRetry.RetryIfOwed(reserves, "rifle", null), Is.False);
            Assert.That(reserves["rifle"], Is.EqualTo(5), "the debt is untouched");
        }

        [Test]
        public void RetryIfOwed_CallsSettleOnceWhileOwed()
        {
            var reserves = new Dictionary<string, int> { ["rifle"] = 5 };
            var calls = 0;
            Action settle = () =>
            {
                calls++;
                AmmoReserveLedger.Clear(reserves, "rifle");
            };

            Assert.That(AmmoReserveRetry.RetryIfOwed(reserves, "rifle", settle), Is.True);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(AmmoReserveLedger.Read(reserves, "rifle"), Is.EqualTo(0));

            Assert.That(AmmoReserveRetry.RetryIfOwed(reserves, "rifle", settle), Is.False, "a paid debt is not offered again");
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void RetryIfOwed_StillFullBag_KeepsRetrying()
        {
            var reserves = new Dictionary<string, int> { ["rifle"] = 5 };
            var calls = 0;
            Action refusedSettle = () => calls++;

            Assert.That(AmmoReserveRetry.RetryIfOwed(reserves, "rifle", refusedSettle), Is.True);
            Assert.That(AmmoReserveRetry.RetryIfOwed(reserves, "rifle", refusedSettle), Is.True);

            Assert.That(calls, Is.EqualTo(2), "a refused grant leaves the debt owed for the next reload event");
            Assert.That(reserves["rifle"], Is.EqualTo(5));
        }
    }

    [TestFixture]
    public sealed class ReserveAmmoSourceTests
    {
        [Test]
        public void Constructor_RejectsAMissingDictionary()
        {
            Assert.Throws<ArgumentNullException>(() => new ReserveAmmoSource(null));
        }

        [Test]
        public void CountAvailable_TreatsMissingEmptyAndNegativeAsZero()
        {
            var reserves = new Dictionary<string, int>
            {
                ["empty"] = 0,
                ["negative"] = -4,
                ["loaded"] = 7
            };
            var source = new ReserveAmmoSource(reserves);

            Assert.That(source.CountAvailable("missing"), Is.EqualTo(0));
            Assert.That(source.CountAvailable("empty"), Is.EqualTo(0));
            Assert.That(source.CountAvailable("negative"), Is.EqualTo(0));
            Assert.That(source.CountAvailable("loaded"), Is.EqualTo(7));
            Assert.That(source.CountAvailable("loaded"), Is.EqualTo(7), "a read must not consume");
            Assert.That(reserves["loaded"], Is.EqualTo(7));
        }

        [Test]
        public void Take_NeverConsumesMoreThanItHolds()
        {
            var reserves = new Dictionary<string, int> { ["rifle"] = 5 };
            var source = new ReserveAmmoSource(reserves);

            Assert.That(source.Take("rifle", 3), Is.EqualTo(3));
            Assert.That(reserves["rifle"], Is.EqualTo(2));

            Assert.That(source.Take("rifle", 5), Is.EqualTo(2), "an over-request takes only the remainder");
            Assert.That(reserves["rifle"], Is.EqualTo(0));

            Assert.That(source.Take("rifle", 1), Is.EqualTo(0));
            Assert.That(reserves["rifle"], Is.EqualTo(0), "the reserve never goes negative");
        }

        [Test]
        public void Take_ZeroAndNegativeCountsDoNothing()
        {
            var reserves = new Dictionary<string, int> { ["rifle"] = 5 };
            var source = new ReserveAmmoSource(reserves);

            Assert.That(source.Take("rifle", 0), Is.EqualTo(0));
            Assert.That(source.Take("rifle", -3), Is.EqualTo(0), "a negative take must never add rounds");
            Assert.That(reserves["rifle"], Is.EqualTo(5));
        }

        [Test]
        public void Take_OnMissingOrEmptyKeys_DoesNothing()
        {
            var reserves = new Dictionary<string, int> { ["empty"] = 0, ["negative"] = -2 };
            var source = new ReserveAmmoSource(reserves);

            Assert.That(source.Take("missing", 2), Is.EqualTo(0));
            Assert.That(source.Take("empty", 2), Is.EqualTo(0));
            Assert.That(source.Take("negative", 2), Is.EqualTo(0));
            Assert.That(reserves["negative"], Is.EqualTo(-2), "a negative entry is reported as empty, not repaired");
        }

        [Test]
        public void KeyResolver_MapsTheAmmoIdToItsReserveKey()
        {
            var reserves = new Dictionary<string, int> { ["pistol"] = 4 };
            var source = new ReserveAmmoSource(reserves, ammoId => ammoId == "9mm" ? "pistol" : null);

            Assert.That(source.CountAvailable("9mm"), Is.EqualTo(4));
            Assert.That(source.Take("9mm", 1), Is.EqualTo(1));
            Assert.That(reserves["pistol"], Is.EqualTo(3));
            Assert.That(reserves.ContainsKey("9mm"), Is.False);

            Assert.That(source.CountAvailable("45acp"), Is.EqualTo(0), "an unresolved id has no reserve");
            Assert.That(source.Take("45acp", 1), Is.EqualTo(0));
        }
    }

    [TestFixture]
    public sealed class MagazineMemoryTests
    {
        [Test]
        public void Read_ReturnsOnlyPositiveRememberedRounds()
        {
            var memory = new Dictionary<string, int>
            {
                ["empty"] = 0,
                ["negative"] = -2,
                ["loaded"] = 4
            };

            Assert.That(MagazineMemory.Read(null, "loaded"), Is.EqualTo(0));
            Assert.That(MagazineMemory.Read(memory, null), Is.EqualTo(0));
            Assert.That(MagazineMemory.Read(memory, "missing"), Is.EqualTo(0));
            Assert.That(MagazineMemory.Read(memory, "empty"), Is.EqualTo(0));
            Assert.That(MagazineMemory.Read(memory, "negative"), Is.EqualTo(0));
            Assert.That(MagazineMemory.Read(memory, "loaded"), Is.EqualTo(4));
        }

        [Test]
        public void Remember_ClampsAndIgnoresBadInputs()
        {
            var memory = new Dictionary<string, int>();

            MagazineMemory.Remember(null, "rifle", 3);
            MagazineMemory.Remember(memory, null, 3);
            MagazineMemory.Remember(memory, string.Empty, 3);
            Assert.That(memory.Count, Is.EqualTo(0), "an invalid id must not create an entry");

            MagazineMemory.Remember(memory, "rifle", 4);
            Assert.That(memory["rifle"], Is.EqualTo(4));

            MagazineMemory.Remember(memory, "rifle", -2);
            Assert.That(memory["rifle"], Is.EqualTo(0), "a put-away gun can be empty but never negative");

            MagazineMemory.Remember(memory, "rifle", 0);
            Assert.That(memory["rifle"], Is.EqualTo(0));
        }

        [Test]
        public void RoundsOnEquip_FirstEquipIsFullButPutAwayEmptyStaysEmpty()
        {
            var memory = new Dictionary<string, int>();

            Assert.That(MagazineMemory.RoundsOnEquip(memory, "rifle", 10), Is.EqualTo(10), "the first equip is a full magazine");

            MagazineMemory.Remember(memory, "rifle", 0);
            Assert.That(
                MagazineMemory.RoundsOnEquip(memory, "rifle", 10),
                Is.EqualTo(0),
                "a gun put away empty must not hand out a free magazine");

            MagazineMemory.Remember(memory, "rifle", 3);
            Assert.That(MagazineMemory.RoundsOnEquip(memory, "rifle", 10), Is.EqualTo(3));

            Assert.That(MagazineMemory.RoundsOnEquip(memory, "other", 10), Is.EqualTo(10), "an unseen weapon is still full");
        }

        [Test]
        public void RoundsOnEquip_ClampsToTheAuthoredCapacity()
        {
            var memory = new Dictionary<string, int>
            {
                ["over"] = 25,
                ["under"] = 4,
                ["negative"] = -3
            };

            Assert.That(MagazineMemory.RoundsOnEquip(memory, "over", 10), Is.EqualTo(10));
            Assert.That(MagazineMemory.RoundsOnEquip(memory, "under", 10), Is.EqualTo(4));
            Assert.That(MagazineMemory.RoundsOnEquip(memory, "negative", 10), Is.EqualTo(0));

            Assert.That(MagazineMemory.RoundsOnEquip(memory, "under", 0), Is.EqualTo(0));
            Assert.That(MagazineMemory.RoundsOnEquip(memory, "under", -5), Is.EqualTo(0), "a negative capacity is zero");
        }

        [Test]
        public void RoundsOnEquip_MissingInputs_AreAFullMagazine()
        {
            Assert.That(MagazineMemory.RoundsOnEquip(null, "rifle", 10), Is.EqualTo(10));
            Assert.That(MagazineMemory.RoundsOnEquip(new Dictionary<string, int>(), null, 10), Is.EqualTo(10));
            Assert.That(MagazineMemory.RoundsOnEquip(new Dictionary<string, int>(), "rifle", -4), Is.EqualTo(0));
        }

        [Test]
        public void WeaponSwap_DoesNotCreateOrLoseRounds()
        {
            var memory = new Dictionary<string, int>();

            // Gun A is fired down to two rounds, then put away.
            var gunA = new MagazineState(10, MagazineMemory.RoundsOnEquip(memory, "a", 10), 0);
            for (var shot = 0; shot < 8; shot++)
            {
                Assert.That(gunA.TryConsumeRound(), Is.True);
            }

            MagazineMemory.Remember(memory, "a", gunA.Rounds);

            // Swapping to a never-seen gun B yields one full magazine; returning to A restores two rounds.
            var gunB = new MagazineState(10, MagazineMemory.RoundsOnEquip(memory, "b", 10), 0);
            Assert.That(gunB.Rounds, Is.EqualTo(10));
            Assert.That(MagazineMemory.Read(memory, "a"), Is.EqualTo(2));

            var gunAAgain = new MagazineState(10, MagazineMemory.RoundsOnEquip(memory, "a", 10), 0);
            Assert.That(gunAAgain.Rounds, Is.EqualTo(2), "a swap must not refill gun A");
            Assert.That(gunA.Rounds + gunB.Rounds + gunAAgain.Rounds, Is.EqualTo(14), "two + ten + two rounds exist");
        }
    }
}
