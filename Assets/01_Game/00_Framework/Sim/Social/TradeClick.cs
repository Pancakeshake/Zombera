// Scope (money-trade P5a): the conversation side of the no-roll Trade click - the open-before-close
// order and the line the panel records. Deliberately free of Zombera.Economy types and of Unity types so
// the offline corpus validator (which links Core/Social only) and the host harness can compile it; the
// world executor supplies the real EconomyService opener and the TradeRefusal mapping.
using System;

namespace Zombera.Social
{
    public enum TradeClickOutcome
    {
        Opened = 0,
        Refused = 1
    }

    public readonly struct TradeClickResult
    {
        public readonly TradeClickOutcome Outcome;
        public readonly LineOutcome Line;

        public TradeClickResult(TradeClickOutcome outcome, LineOutcome line)
        {
            Outcome = outcome;
            Line = line;
        }

        public bool Opened
        {
            get { return Outcome == TradeClickOutcome.Opened; }
        }
    }

    public static class TradeClick
    {
        /// <summary>The cell a click shows when no EconomyService is installed: a visible generic decline.</summary>
        public const LineOutcome NoHostLine = LineOutcome.Refuse;

        /// <summary>
        ///     Runs one trade click. <paramref name="open" /> returns <see cref="LineOutcome.Open" /> when the
        ///     trade session opened, or the refusal cell the click mapped to; a null opener (no EconomyService)
        ///     is a refusal, never a silent no-op. The line is recorded through <paramref name="show" /> and, on
        ///     success only, the conversation closes after the open - so the trade window installs its own
        ///     direct-control suspension before the conversation releases its own entry.
        /// </summary>
        public static TradeClickResult Run(Func<LineOutcome> open, Action<LineOutcome> show, Action close)
        {
            if (open == null)
            {
                return Refused(NoHostLine, show);
            }

            LineOutcome line = open();
            if (line != LineOutcome.Open)
            {
                return Refused(line, show);
            }

            if (show != null)
            {
                show(LineOutcome.Open);
            }

            if (close != null)
            {
                close();
            }

            return new TradeClickResult(TradeClickOutcome.Opened, LineOutcome.Open);
        }

        private static TradeClickResult Refused(LineOutcome line, Action<LineOutcome> show)
        {
            if (show != null)
            {
                show(line);
            }

            return new TradeClickResult(TradeClickOutcome.Refused, line);
        }
    }
}
