// Token formatter (PLAN 8/10): all five tokens into a reused buffer, missing/unknown tokens fail rather than render a hole.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class TokenFormatterTests
    {
        [Test]
        public void FormatsAllFiveTokens()
        {
            var formatter = new TokenFormatter(64);
            var values = new DialogueTokenValues
            {
                Name = "Dale",
                Npc = "Marisol",
                Place = "Alder Street",
                Item = "a crowbar",
                HasAmount = true,
                Amount = 9
            };

            Assert.IsTrue(formatter.TryFormat("{name} met {npc} on {place} over {item}: {amount}.", values));
            Assert.AreEqual("Dale met Marisol on Alder Street over a crowbar: 9.", formatter.ToFormattedText());
        }

        [Test]
        public void ReusesTheSameBufferAcrossFormats()
        {
            var formatter = new TokenFormatter(8);
            var values = new DialogueTokenValues { Name = "A much longer replacement value than the buffer" };
            Assert.IsTrue(formatter.TryFormat("{name}", values));
            char[] firstBuffer = formatter.Buffer;
            Assert.AreEqual(values.Name, formatter.ToFormattedText());

            Assert.IsTrue(formatter.TryFormat("short", values));
            Assert.AreEqual("short", formatter.ToFormattedText());
            Assert.AreEqual(5, formatter.Length);
            Assert.AreSame(firstBuffer, formatter.Buffer, "buffer should be reused when it is large enough");
        }

        [Test]
        public void MissingTokenValueFailsAndClearsTheOutput()
        {
            var formatter = new TokenFormatter();
            var values = new DialogueTokenValues { Name = "Dale" };
            Assert.IsFalse(formatter.TryFormat("{amount}", values));
            Assert.AreEqual(0, formatter.Length);
            Assert.AreEqual(string.Empty, formatter.ToFormattedText());
        }

        [Test]
        public void UnknownTokenFails()
        {
            var formatter = new TokenFormatter();
            Assert.IsFalse(formatter.TryFormat("A {colour} day.", new DialogueTokenValues()));
            Assert.IsFalse(formatter.TryFormat("A {npc day.", new DialogueTokenValues()));
        }

        [Test]
        public void AmountIsWrittenAsInvariantDigits()
        {
            var formatter = new TokenFormatter(16);
            var values = new DialogueTokenValues { HasAmount = true, Amount = 340 };
            Assert.IsTrue(formatter.TryFormat("{amount}", values));
            Assert.AreEqual("340", formatter.ToFormattedText());
        }

        [Test]
        public void SatisfactionMatchesFormatterRules()
        {
            var values = new DialogueTokenValues { Name = "Dale", Place = "Alder Street" };
            Assert.IsTrue(DialogueTokens.IsSatisfied("No tokens here.", values));
            Assert.IsTrue(DialogueTokens.IsSatisfied("{name} of {place}", values));
            Assert.IsFalse(DialogueTokens.IsSatisfied("{npc}", values));
            Assert.IsFalse(DialogueTokens.IsSatisfied("{unknown}", values));
        }
    }
}
