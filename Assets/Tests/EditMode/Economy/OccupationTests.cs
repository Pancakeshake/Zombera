// PLAN section 4 occupation -> profile table, store-owner roll, and the unknown -> civilian fallback.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class OccupationTests
    {
        public static IEnumerable<TestCaseData> Rows()
        {
            yield return Row("shopkeeper", true, StockTemplate.Grocer);
            yield return Row("pharmacist", true, StockTemplate.Medical);
            yield return Row("hardware store owner", true, StockTemplate.Hardware);
            yield return Row("butcher", false, StockTemplate.PocketFood);
            yield return Row("clerk", false, StockTemplate.PocketFood);
            yield return Row("nurse", false, StockTemplate.PocketMedical);
            yield return Row("paramedic", false, StockTemplate.PocketMedical);
            yield return Row("mechanic", false, StockTemplate.PocketMaterial);
            yield return Row("welder", false, StockTemplate.PocketMaterial);
            yield return Row("machinist", false, StockTemplate.PocketMaterial);
            yield return Row("electrician", false, StockTemplate.PocketMaterial);
            yield return Row("gun store owner", false, StockTemplate.Pockets);
            yield return Row("sporting goods owner", false, StockTemplate.Pockets);
            yield return Row("barber", false, StockTemplate.Pockets);
            yield return Row("warehouse hand", false, StockTemplate.Pockets);
            yield return Row("teacher", false, StockTemplate.Pockets);
            yield return Row("officer", false, StockTemplate.Pockets);
            yield return Row("librarian", false, StockTemplate.Pockets);
            yield return Row("social worker", false, StockTemplate.Pockets);
            yield return Row("office manager", false, StockTemplate.Pockets);
            yield return Row("lawyer", false, StockTemplate.Pockets);
            yield return Row("accountant", false, StockTemplate.Pockets);
            yield return Row("surveyor", false, StockTemplate.Pockets);
            yield return Row("insurance adjuster", false, StockTemplate.Pockets);
            yield return Row("labourer", false, StockTemplate.Pockets);
            yield return Row("driver", false, StockTemplate.Pockets);
            yield return Row("cleaner", false, StockTemplate.Pockets);
            yield return Row("retired", false, StockTemplate.Pockets);
            yield return Row("unemployed", false, StockTemplate.Pockets);
            yield return Row("community college student", false, StockTemplate.Pockets);
            yield return Row("astronaut", false, StockTemplate.Pockets);
        }

        [TestCaseSource(nameof(Rows))]
        public void Profile_MatchesThePlanMapping(string occupation, bool isTrader, StockTemplate template)
        {
            int seed = isTrader ? OwnerSeed(occupation) : 0;
            var profile = OccupationTradeProfile.For(occupation, seed);
            Assert.That(profile.IsTrader, Is.EqualTo(isTrader));
            Assert.That(profile.Template, Is.EqualTo(template));
            Assert.That(profile.BaseSpread, Is.EqualTo(isTrader ? 0.30 : 0.45).Within(1e-12));
        }

        [Test]
        public void Profile_IsCaseInsensitiveAndTrims()
        {
            var profile = OccupationTradeProfile.For("  NURSE  ", 0);
            Assert.That(profile.IsTrader, Is.False);
            Assert.That(profile.Template, Is.EqualTo(StockTemplate.PocketMedical));
        }

        [Test]
        public void OwnerRoll_IsDeterministic()
        {
            for (int seed = 0; seed < 500; seed++)
            {
                var first = OccupationTradeProfile.For("shopkeeper", seed);
                var second = OccupationTradeProfile.For("shopkeeper", seed);
                Assert.That(second.IsTrader, Is.EqualTo(first.IsTrader), "seed " + seed);
                Assert.That(second.Template, Is.EqualTo(first.Template), "seed " + seed);
                Assert.That(second.BaseSpread, Is.EqualTo(first.BaseSpread).Within(1e-12), "seed " + seed);
            }
        }

        [Test]
        public void OwnerRoll_IsFifteenPercentWithinThreePoints()
        {
            const int seeds = 10000;
            int owners = 0;
            for (int seed = 0; seed < seeds; seed++)
            {
                if (OccupationTradeProfile.For("shopkeeper", seed).IsTrader)
                {
                    owners++;
                }
            }

            double share = owners / (double)seeds;
            Assert.That(share, Is.EqualTo(0.15).Within(0.03), "owner share " + share);
        }

        [Test]
        public void NonOwnerStore_IsCivilianWithSpecialtyPockets()
        {
            int seed = CivilianSeed("shopkeeper");
            var shopkeeper = OccupationTradeProfile.For("shopkeeper", seed);
            Assert.That(shopkeeper.IsTrader, Is.False);
            Assert.That(shopkeeper.Template, Is.EqualTo(StockTemplate.PocketFood));
            Assert.That(OccupationTradeProfile.For("pharmacist", seed).Template, Is.EqualTo(StockTemplate.PocketMedical));
            Assert.That(OccupationTradeProfile.For("hardware store owner", seed).Template, Is.EqualTo(StockTemplate.PocketMaterial));
            Assert.That(OccupationTradeProfile.For("hardware store owner", seed).IsTrader, Is.False);
        }

        [TestCase("gun store owner")]
        [TestCase("sporting goods owner")]
        public void AuthoredWeaponOccupation_AlwaysTrades(string occupation)
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var authored = OccupationTradeProfile.ForWallet(occupation, "a:7", seed);
                Assert.That(authored.IsTrader, Is.True, "seed " + seed);
                Assert.That(authored.Template, Is.EqualTo(StockTemplate.Weapons), "seed " + seed);
                Assert.That(OccupationTradeProfile.For(occupation, seed).IsTrader, Is.False, "seed " + seed);
            }
        }

        [Test]
        public void WalletKeyDecidesWhetherAWeaponOccupationIsAuthored()
        {
            Assert.That(OccupationTradeProfile.ForWallet("gun store owner", "a:7", 0).IsTrader, Is.True);
            Assert.That(
                OccupationTradeProfile.ForWallet("sporting goods owner", "a:7", 0).Template,
                Is.EqualTo(StockTemplate.Weapons));
            Assert.That(OccupationTradeProfile.ForWallet("gun store owner", "p:7", 0).IsTrader, Is.False);
            Assert.That(OccupationTradeProfile.ForWallet("gun store owner", null, 0).IsTrader, Is.False);
        }

        [Test]
        public void SpecialtyPocket_BiasesExactlyOneOfUpToThreeItems()
        {
            for (uint seed = 0; seed < 2000; seed++)
            {
                List<NpcWalletLine> plain = PocketGenerator.Generate(seed, EconomyTuning.Default);
                if (plain.Count == 0 || ContainsFood(plain))
                {
                    continue;
                }

                List<NpcWalletLine> biased = PocketGenerator.Generate(
                    seed, EconomyTuning.Default, StockTemplate.PocketFood);
                Assert.That(ContainsFood(biased), Is.True);
                Assert.That(biased.Count, Is.EqualTo(plain.Count));
                return;
            }

            Assert.Fail("no seed produced a pocket without food");
        }

        private static bool ContainsFood(List<NpcWalletLine> lines)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].DefId == "food_canned"
                    || lines[i].DefId == "food_water"
                    || lines[i].DefId == "food_energy_bar")
                {
                    return true;
                }
            }

            return false;
        }

        [Test]
        public void NullOccupation_IsCivilian()
        {
            var profile = OccupationTradeProfile.For(null, 0);
            Assert.That(profile.IsTrader, Is.False);
            Assert.That(profile.Template, Is.EqualTo(StockTemplate.Pockets));
        }

        private static int OwnerSeed(string occupation)
        {
            for (int seed = 0; seed < 10000; seed++)
            {
                if (OccupationTradeProfile.For(occupation, seed).IsTrader)
                {
                    return seed;
                }
            }

            Assert.Fail("no owner seed for " + occupation);
            return 0;
        }

        private static int CivilianSeed(string occupation)
        {
            for (int seed = 0; seed < 10000; seed++)
            {
                if (!OccupationTradeProfile.For(occupation, seed).IsTrader)
                {
                    return seed;
                }
            }

            Assert.Fail("no civilian seed for " + occupation);
            return 0;
        }

        private static TestCaseData Row(string occupation, bool isTrader, StockTemplate template)
        {
            return new TestCaseData(occupation, isTrader, template).SetName("Occupation_" + occupation.Replace(' ', '_'));
        }
    }
}
