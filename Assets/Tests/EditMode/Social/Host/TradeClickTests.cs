// P5a: the Trade effect's decision seam behind a fake opener - open first, close only on success, and the
// mapped refusal line is recorded while the conversation stays open. No MonoBehaviour, Unity-free.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Social;

namespace Zombera.Tests.Social.Host
{
    [TestFixture]
    public sealed class TradeClickTests
    {
        [Test]
        public void SuccessOpensThenShowsThenCloses()
        {
            var order = new List<string>();
            TradeClickResult result = TradeClick.Run(
                () =>
                {
                    order.Add("open");
                    return LineOutcome.Open;
                },
                line => order.Add("show:" + line),
                () => order.Add("close"));

            Assert.IsTrue(result.Opened);
            CollectionAssert.AreEqual(new[] { "open", "show:Open", "close" }, order,
                "the window opens before the conversation closes");
        }

        [Test]
        public void RefusalStaysOpenAndRecordsTheMappedLine()
        {
            var order = new List<string>();
            LineOutcome shown = LineOutcome.Open;
            TradeClickResult result = TradeClick.Run(
                () =>
                {
                    order.Add("open");
                    return LineOutcome.Angry;
                },
                line =>
                {
                    shown = line;
                    order.Add("show:" + line);
                },
                () => order.Add("close"));

            Assert.IsFalse(result.Opened);
            Assert.AreEqual(LineOutcome.Angry, shown, "the mapped refusal line is recorded");
            Assert.AreEqual(LineOutcome.Angry, result.Line);
            CollectionAssert.AreEqual(new[] { "open", "show:Angry" }, order,
                "a refusal must not close the conversation");
        }

        [Test]
        public void NoOpenerIsARefusalNotASilentNoOp()
        {
            var order = new List<string>();
            TradeClickResult result = TradeClick.Run(
                null,
                line => order.Add("show:" + line),
                () => order.Add("close"));

            Assert.IsFalse(result.Opened);
            Assert.AreEqual(TradeClick.NoHostLine, result.Line);
            CollectionAssert.AreEqual(new[] { "show:Refuse" }, order);
        }

        [Test]
        public void TrustTooLowIsAngryButNoNpcIsTheGenericDecline()
        {
            Assert.AreEqual(LineOutcome.Angry, TradeRefusalLines.LineFor(TradeRefusal.TrustTooLow));
            Assert.AreEqual(LineOutcome.Angry, TradeRefusalLines.LineFor(TradeRefusal.NpcRefused));
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.NoNpc));
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.NoStock));
            Assert.AreEqual(LineOutcome.Refuse, TradeRefusalLines.LineFor(TradeRefusal.CashUnavailable));
        }
    }
}
