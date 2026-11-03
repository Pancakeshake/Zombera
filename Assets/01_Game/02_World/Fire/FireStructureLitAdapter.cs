// Scope: F1b-1 world fire - the building StructurePointLight adapter behind IFireStructureLitPort.
using UnityEngine;
using Zombera.World.Building;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Pushes a structure fire's lit state to the <see cref="StructurePointLight" /> on the structure
    ///     root. A root without that component is simply ignored; the null port did nothing more.
    /// </summary>
    public sealed class FireStructureLitAdapter : IFireStructureLitPort
    {
        public void SetLit(GameObject structureRoot, bool lit, float intensity01)
        {
            if (structureRoot == null) return;

            var light = structureRoot.GetComponent<StructurePointLight>();
            if (light != null) light.SetLit(lit, intensity01);
        }
    }
}
