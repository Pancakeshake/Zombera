// Scope: F0 fire core - the Unity-free runtime state carried by one fire source.
namespace Zombera.Fire
{
    /// <summary>
    /// Mutable state of a single fire. Game hours are absolute double stamps so a fire can be
    /// caught up after its tile or chunk was not ticking.
    /// </summary>
    public struct FireState
    {
        public FirePhase Phase;

        public float Intensity01;

        public double BurnEndGameHour;

        public float RemainingSeconds;

        public float RainExposure01;

        public float PhaseSeconds;

        public FireOutReason OutReason;
    }
}
