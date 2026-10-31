// Rider input frame: gait presses are one-frame edges, steer is clamped on use by the model.
namespace Zombera.Riding
{
    /// <summary>Gait-up/gait-down presses plus steer -1..1 (+ right) and an optional hard halt.</summary>
    public struct HorseInput
    {
        public bool GaitUp;
        public bool GaitDown;
        public float Steer;
        public bool HardHalt;
    }
}
