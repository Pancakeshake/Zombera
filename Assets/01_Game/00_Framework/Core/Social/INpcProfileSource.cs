// Adapter seam for a profile that does not come from the survivor seed (population, crowd, authored data).
// Unity-free and in Core so a source can be tested without a scene; the registry lives in Zombera.World.
namespace Zombera.Social
{
    public interface INpcProfileSource
    {
        bool TryGetProfile(in NpcKey key, out NpcProfile profile);
    }
}
