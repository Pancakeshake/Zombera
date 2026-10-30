// Present once on a piece root after its vandalism witness was reported, so place-then-complete cannot report twice.
// A component rather than a set of instance ids: it dies with the piece and needs no bookkeeping in the host.

using UnityEngine;

namespace Zombera.World.Building
{
    /// <summary>Marks a piece whose vandalism witness has already been raised.</summary>
    [DisallowMultipleComponent]
    public sealed class StructureVandalismMarker : MonoBehaviour
    {
    }
}
