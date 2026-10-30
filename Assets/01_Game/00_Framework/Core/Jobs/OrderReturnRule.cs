// Pure manual-order return rule: only Move hands the member back to the board by itself, 30 game-seconds
// after arrival. Hold/Defend/Follow/Attack wait for WorkManager.BackToWork (P3 UI button).
namespace Zombera.Jobs
{
    public enum OrderKind
    {
        Move = 0,
        Attack = 1,
        Hold = 2,
        Defend = 3,
        Follow = 4
    }

    public static class OrderReturnRule
    {
        public const float AutoReturnGameSeconds = 30f;

        // 30 game-seconds expressed in game hours, the unit the board's clock seam uses.
        public const float AutoReturnGameHours = AutoReturnGameSeconds / 3600f;

        public static bool AutoReturns(OrderKind kind) => kind == OrderKind.Move;

        // Both arguments are absolute game hours (day * 24 + hour). A backwards clock is never due:
        // a save load or a command-line jump must not age an order into an automatic return.
        public static bool IsDue(OrderKind kind, float arrivedAtGameHour, float nowGameHour)
        {
            if (!AutoReturns(kind))
            {
                return false;
            }

            if (arrivedAtGameHour < 0f)
            {
                return false;
            }

            // Absolute hours can be large, so absorb float rounding at the exact 30-second boundary.
            return nowGameHour - arrivedAtGameHour >= AutoReturnGameHours - 0.00001f;
        }
    }
}
