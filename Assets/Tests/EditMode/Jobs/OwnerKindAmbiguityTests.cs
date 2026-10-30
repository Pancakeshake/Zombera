// Compile regression: Zombera.Inventory and Zombera.Jobs both declare OwnerKind. A file importing
// both namespaces must compile by aliasing one (the rule every Work/ and Jobs file follows).
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Jobs;
using JobOwnerKind = Zombera.Jobs.OwnerKind;
using InvOwnerKind = Zombera.Inventory.OwnerKind;

namespace Zombera.Tests.Jobs
{
    public sealed class OwnerKindAmbiguityTests
    {
        [Test]
        public void BothOwnerKindEnumsStayDistinct()
        {
            Assert.AreEqual((byte)JobOwnerKind.Board, 4);
            Assert.AreEqual((byte)JobOwnerKind.Container, 5);
            Assert.AreEqual((byte)InvOwnerKind.Player, (byte)InvOwnerKind.Player);
            Assert.AreNotEqual(typeof(JobOwnerKind), typeof(InvOwnerKind));
        }

        [Test]
        public void OwnerKeyPacksTheJobsKind()
        {
            var packed = OwnerKey.Pack(JobOwnerKind.Container, 42L);
            Assert.AreEqual(JobOwnerKind.Container, OwnerKey.KindOf(packed));
            Assert.AreEqual(42L, OwnerKey.IdOf(packed));
        }
    }
}
