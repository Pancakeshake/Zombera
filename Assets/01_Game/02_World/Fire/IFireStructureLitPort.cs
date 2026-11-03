// Scope: F1a world fire port - the base-building lit-state seam, reached through FirePorts until it lands.
using UnityEngine;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Pushes a structure fire's lit state to the building root that owns it. Building's
    ///     StructurePointLight is the eventual adapter; until then the null implementation does nothing.
    /// </summary>
    public interface IFireStructureLitPort
    {
        void SetLit(GameObject structureRoot, bool lit, float intensity01);
    }
}
