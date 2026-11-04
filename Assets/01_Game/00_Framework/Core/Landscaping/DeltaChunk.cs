// One 32x32 Int16-mm chunk. Slot 16 is the tile's edge chunk and covers sample 512
// only, so its valid region is 1x1; storage stays a fixed 1024 Int16 for encoding.
namespace Zombera.Landscaping
{
    internal sealed class DeltaChunk
    {
        public const int Stride = LandscapeConstants.ChunkSamples;
        public const int SampleCount = Stride * Stride;

        public readonly short[] Millimetres = new short[SampleCount];

        public readonly int SlotX;
        public readonly int SlotZ;
        public readonly int Width;
        public readonly int Height;

        public DeltaChunk(int slotX, int slotZ)
        {
            SlotX = slotX;
            SlotZ = slotZ;
            Width = slotX == LandscapeConstants.ChunksPerTileEdge - 1 ? 1 : Stride;
            Height = slotZ == LandscapeConstants.ChunksPerTileEdge - 1 ? 1 : Stride;
        }

        public short Get(int localX, int localZ)
        {
            return Millimetres[localZ * Stride + localX];
        }

        public void Set(int localX, int localZ, short value)
        {
            Millimetres[localZ * Stride + localX] = value;
        }

        public bool IsAllZero()
        {
            for (int z = 0; z < Height; z++)
            {
                int row = z * Stride;
                for (int x = 0; x < Width; x++)
                {
                    if (Millimetres[row + x] != 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }
}
