// Core-side read seam so Gameplay code (taps) can reach the live farm world without referencing World.
namespace Zombera.Farming
{
    public static class FarmWorldAccess
    {
        public static FarmWorld World { get; private set; }

        public static void Bind(FarmWorld world)
        {
            World = world;
        }

        public static void Unbind(FarmWorld world)
        {
            if (ReferenceEquals(World, world))
            {
                World = null;
            }
        }
    }
}
