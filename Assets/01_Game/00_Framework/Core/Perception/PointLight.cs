// A placed light source (lamp, torch, flashlight) sampled by LightModel.
namespace Zombera.Perception
{
    public struct PointLight
    {
        public PVec2 Position;
        public float Radius;
        public float Intensity01;
    }
}
