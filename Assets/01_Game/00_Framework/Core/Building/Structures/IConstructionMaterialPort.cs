// Port used by the construction state machine to take the reserved materials atomically (PLAN §6.3).
namespace Zombera.Building
{
    /// <summary>
    /// All-or-nothing material sink. The implementation must take every line of <c>cost</c> or take
    /// nothing; a partial spend is a bug in the host and not representable through this port.
    /// </summary>
    public interface IConstructionMaterialPort
    {
        /// <summary>True only when the whole cost was consumed.</summary>
        bool TryConsume(ItemCost[] cost);
    }
}
