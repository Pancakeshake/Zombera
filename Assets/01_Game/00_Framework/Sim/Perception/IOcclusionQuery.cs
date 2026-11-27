// Geometry query the live hosts and the offline lab both implement, so perception sees the same cover.
namespace Zombera.Perception
{
    public interface IOcclusionQuery
    {
        /// <summary>1 = clear line of sight, 0 = fully blocked, in between = window / partial cover.</summary>
        float SightTransmission(PVec2 from, PVec2 to);

        /// <summary>Multiplier on an audible radius: 1 = open air, walls and doors reduce it.</summary>
        float SoundTransmission(PVec2 from, PVec2 to);
    }
}
