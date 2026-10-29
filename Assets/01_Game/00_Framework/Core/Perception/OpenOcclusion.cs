// IOcclusionQuery for open ground: nothing ever blocks sight or sound.
namespace Zombera.Perception
{
    public sealed class OpenOcclusion : IOcclusionQuery
    {
        public static readonly OpenOcclusion Instance = new OpenOcclusion();

        public float SightTransmission(PVec2 from, PVec2 to) => 1f;

        public float SoundTransmission(PVec2 from, PVec2 to) => 1f;
    }
}
