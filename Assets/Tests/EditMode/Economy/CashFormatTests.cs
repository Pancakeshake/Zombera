// Exact compact cash text at every unit boundary, plus the narrow-label width budget.
using System;
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class CashFormatTests
    {
        [TestCase(0L, "0")]
        [TestCase(999L, "999")]
        [TestCase(1000L, "1000")]
        [TestCase(9999L, "9999")]
        [TestCase(10000L, "10k")]
        [TestCase(30568L, "31k")]
        [TestCase(40000L, "40k")]
        [TestCase(999499L, "999k")]
        [TestCase(999500L, "1.0M")]
        [TestCase(1000000L, "1.0M")]
        [TestCase(1234567L, "1.2M")]
        [TestCase(9949999L, "9.9M")]
        [TestCase(9950000L, "10M")]
        [TestCase(12345678L, "12M")]
        [TestCase(999499999L, "999M")]
        [TestCase(999500000L, "1.0B")]
        [TestCase(long.MaxValue, "9223372037B")]
        [TestCase(-30568L, "-31k")]
        [TestCase(long.MinValue, "-9223372037B")]
        public void Compact_FormatsCashText(long amount, string expected)
        {
            Assert.AreEqual(expected, CashFormat.Compact(amount));
        }

        [Test]
        public void Compact_TheirsTotalFitsItsLabelUpToFortyTillCaps()
        {
            var cap = 40L * EconomyTuning.Default.TillCap;

            for (var v = 0L; v <= 20_000L; v++)
            {
                AssertTheirTotalFits(v);
            }

            for (var v = 20_000L; v <= cap; v += 997L)
            {
                AssertTheirTotalFits(v);
            }

            AssertTheirTotalFits(cap);
        }

        [Test]
        public void WidthModel_ReproducesTheProbeMeasurements()
        {
            var actual = TheirTotalLabelWidthPx("$1234567");
            Assert.LessOrEqual(Math.Abs(actual - 84.24), 0.05);

            actual = TheirTotalLabelWidthPx("$30568");
            Assert.LessOrEqual(Math.Abs(actual - 62.89), 0.05);
        }

        private static void AssertTheirTotalFits(long amount)
        {
            var text = "$" + CashFormat.Compact(amount);
            Assert.LessOrEqual(TheirTotalLabelWidthPx(text), 54.0, text);
        }

        private static double TheirTotalLabelWidthPx(string text)
        {
            // LiberationSans SDF advances at 86 pt, bold, 17 pt label; calibrated against the probe's measured 84.24 px for "$1234567" and 62.89 px for "$30568".
            var advanceUnits = 0;
            for (var i = 0; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '$':
                    case '0':
                    case '1':
                    case '2':
                    case '3':
                    case '4':
                    case '5':
                    case '6':
                    case '7':
                    case '8':
                    case '9':
                        advanceUnits += 48;
                        break;
                    case '.':
                        advanceUnits += 24;
                        break;
                    case 'k':
                        advanceUnits += 44;
                        break;
                    case 'M':
                        advanceUnits += 71;
                        break;
                    case 'B':
                        advanceUnits += 57;
                        break;
                    case '-':
                        advanceUnits += 29;
                        break;
                    default:
                        Assert.Fail("Unexpected label character '" + text[i] + "' in \"" + text + "\".");
                        break;
                }
            }

            return advanceUnits * 17.0 / 86.0 + (text.Length - 1) * 1.19;
        }
    }
}
