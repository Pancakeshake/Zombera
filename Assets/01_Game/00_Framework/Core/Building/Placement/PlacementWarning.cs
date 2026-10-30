// Non-fatal placement warnings (PLAN §5.3 check #8).
namespace Zombera.Building
{
    public enum PlacementWarning
    {
        None = 0,

        /// <summary>
        /// The placement sits on a house footprint owned by another player. Reported on completion
        /// once; placement itself stays valid.
        /// </summary>
        Vandalism = 1
    }
}
