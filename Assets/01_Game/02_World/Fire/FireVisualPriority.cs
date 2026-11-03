// Scope: F1a world fire port - the visual budget priority a fire asks for when it acquires a handle.
namespace Zombera.World.Fire
{
    /// <summary>
    ///     Fire-owned subset of the VFX budget priorities. Campfires and fireplaces are player-base
    ///     dressing, molotovs and burning units are active combat, and world wrecks/barrels are scenery.
    /// </summary>
    public enum FireVisualPriority
    {
        PlayerBase,
        ActiveCombat,
        WorldDressing,
    }
}
