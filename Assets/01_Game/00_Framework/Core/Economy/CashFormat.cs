// Compact cash labels for the narrow trade-window totals and cash rows.
// Formatting is invariant and allocates a few small strings per call; it runs only when
// the trade window refreshes, not every frame.
using System.Globalization;

namespace Zombera.Economy
{
    /// <summary>
    ///     Formats cash amounts as short, culture-invariant labels for narrow trade-window labels
    ///     ("9999", "31k", "1.2M", "1.0B"). The "$" is added by the caller.
    /// </summary>
    public static class CashFormat
    {
        public static string Compact(long amount)
        {
            var negative = amount < 0;
            var v = Magnitude(amount);
            if (v < 10_000UL) return Format(negative, v, -1, '\0');

            var thousands = (v + 500UL) / 1_000UL;
            if (thousands < 1_000UL) return Format(negative, thousands, -1, 'k');

            var millionTenths = (v + 50_000UL) / 100_000UL;
            if (millionTenths < 100UL)
            {
                return Format(negative, millionTenths / 10UL, (int)(millionTenths % 10UL), 'M');
            }

            var millions = (v + 500_000UL) / 1_000_000UL;
            if (millions < 1_000UL) return Format(negative, millions, -1, 'M');

            var billionTenths = (v + 50_000_000UL) / 100_000_000UL;
            if (billionTenths < 100UL)
            {
                return Format(negative, billionTenths / 10UL, (int)(billionTenths % 10UL), 'B');
            }

            var billions = (v + 500_000_000UL) / 1_000_000_000UL;
            return Format(negative, billions, -1, 'B');
        }

        private static ulong Magnitude(long amount)
        {
            return amount < 0 ? (ulong)(-(amount + 1)) + 1UL : (ulong)amount;
        }

        private static string Format(bool negative, ulong whole, int tenth, char suffix)
        {
            var text = whole.ToString(CultureInfo.InvariantCulture);
            if (tenth >= 0) text = text + "." + (char)('0' + tenth);
            if (suffix != '\0') text = text + suffix.ToString();
            return negative ? "-" + text : text;
        }
    }
}
