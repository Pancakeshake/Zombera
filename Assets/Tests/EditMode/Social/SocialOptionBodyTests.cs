// Decision 9: requiresBody is read from the shipped file and hides Follow/Recruit for a crowd body only.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialOptionBodyTests
    {
        [Test]
        public void CatalogLoadsRequiresBodyFromTheShippedFile()
        {
            var catalog = SocialTestFixtures.LoadOptions();
            Assert.IsTrue(catalog.Get(SocialOptionId.Follow).RequiresBody, "follow needs a Unit body");
            Assert.IsTrue(catalog.Get(SocialOptionId.Recruit).RequiresBody, "recruit needs a Unit body");
            Assert.IsFalse(catalog.Get(SocialOptionId.Beg).RequiresBody);
            Assert.IsFalse(catalog.Get(SocialOptionId.Seduce).RequiresBody);
            Assert.IsFalse(catalog.Get(SocialOptionId.Trade).RequiresBody);
        }

        [Test]
        public void MissingRequiresBodyDefaultsToFalse()
        {
            var catalog = SocialOptionCatalog.Parse("[{\"id\":\"beg\"}]");
            Assert.IsFalse(catalog.Get(SocialOptionId.Beg).RequiresBody);
        }

        [Test]
        public void FollowAndRecruitAreHiddenWithoutABodyAndShownWithOne()
        {
            var catalog = SocialTestFixtures.LoadOptions();
            Assert.IsFalse(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Follow), false));
            Assert.IsFalse(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Recruit), false));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Follow), true));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Recruit), true));
        }

        [Test]
        public void EveryOtherOfferedOptionIsUnaffectedByTheBody()
        {
            var catalog = SocialTestFixtures.LoadOptions();
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Beg), false));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Seduce), false));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Trade), false));

            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Beg), true));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Seduce), true));
            Assert.IsTrue(SocialOptionOffering.IsOffered(catalog.Get(SocialOptionId.Trade), true));
        }
    }
}
