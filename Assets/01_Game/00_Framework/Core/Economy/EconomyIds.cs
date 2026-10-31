// Stable ids shared by every money flow. Cash is an ordinary item; sinks are wallet keys.
namespace Zombera.Economy
{
    public static class EconomyIds
    {
        public const string CurrencyCash = "currency_cash";

        /// <summary>
        ///     The one quality real cash may carry. Real stores add items at <c>ItemQuality.Common</c> by
        ///     default, so a cash line at any other quality is a different stack and must not match.
        /// </summary>
        public const byte CurrencyCashQuality = (byte)Zombera.Inventory.ItemQuality.Common;

        public const string SinkPolice = "sink:police";
    }
}
