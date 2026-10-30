// Outcome of one pure placement validation: Ok, first failure reason, optional warning.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// <see cref="Ok"/> is true exactly when <see cref="Reason"/> is <see cref="PlacementReason.None"/>.
    /// A warning never clears <see cref="Ok"/>; the UI prints the reason line and, when present, the
    /// warning separately.
    /// </summary>
    public readonly struct PlacementResult
    {
        public readonly bool Ok;
        public readonly PlacementReason Reason;
        public readonly PlacementWarning Warning;

        private PlacementResult(bool ok, PlacementReason reason, PlacementWarning warning)
        {
            Ok = ok;
            Reason = reason;
            Warning = warning;
        }

        public static PlacementResult Success() =>
            new PlacementResult(true, PlacementReason.None, PlacementWarning.None);

        public static PlacementResult Success(PlacementWarning warning) =>
            new PlacementResult(true, PlacementReason.None, warning);

        public static PlacementResult Failure(PlacementReason reason) =>
            Failure(reason, PlacementWarning.None);

        public static PlacementResult Failure(PlacementReason reason, PlacementWarning warning)
        {
            if (reason == PlacementReason.None)
            {
                throw new ArgumentOutOfRangeException(nameof(reason), "A failure needs a concrete reason.");
            }

            return new PlacementResult(false, reason, warning);
        }

        public override string ToString() =>
            Ok
                ? Warning == PlacementWarning.None ? "Ok" : "Ok (" + Warning + ")"
                : Reason + (Warning == PlacementWarning.None ? string.Empty : " (" + Warning + ")");
    }
}
