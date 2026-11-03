// IStructureLitSource.cs
// Scope: the lit-state seam a structure root exposes to the stealth point light.
namespace Zombera.Building
{
    /// <summary>
    /// Implemented by a component on a structure root (the fire system's FireSource).
    /// StructurePointLight reads it when configured or enabled to decide whether a lit-only light
    /// (campfire, fireplace) should be registered and at what effective intensity.
    /// </summary>
    public interface IStructureLitSource
    {
        /// <summary>True while the source is burning.</summary>
        bool IsLit { get; }

        /// <summary>Burn strength in 0..1; used to scale the rule's intensity.</summary>
        float Intensity01 { get; }
    }
}
