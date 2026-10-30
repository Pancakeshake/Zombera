// Lifecycle state of a structure. Site..Broken match the §8.2 save byte exactly;
// Ghost is the transient placement preview and is never persisted, so it sits at -1
// to keep lifecycle range comparisons (Ghost < Site < Building < Complete < Broken) valid.
namespace Zombera.Building
{
    public enum StructureState
    {
        Ghost = -1,
        Site = 0,
        Building = 1,
        Complete = 2,
        Broken = 3
    }
}
