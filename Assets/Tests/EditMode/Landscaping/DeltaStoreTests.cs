// Sparse Int16-mm chunks: exact add, encode/decode round trip, zero drop, saturation, edge chunk.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class DeltaStoreTests
    {
        [Test]
        public void FourChunkRect_AddsAndReadsExactToMillimetre()
        {
            var store = new TileDeltaStore(1, 2, 123, "fingerprint");
            var delta = new float[64];
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = -1.234f;
            }

            Assert.IsFalse(store.AddDelta(28, 28, 8, 8, delta));
            Assert.AreEqual(4, store.DirtyChunkCount);
            Assert.AreEqual(-1.234f, store.GetDelta(28, 28), 1e-4f);
            Assert.AreEqual(-1.234f, store.GetDelta(35, 35), 1e-4f);
            Assert.AreEqual(-1.234f, store.GetDelta(32, 30), 1e-4f);
        }

        [Test]
        public void EncodeDecode_KeepsEveryDeltaAndTheDirtyChunkCount()
        {
            var store = new TileDeltaStore(3, 4, 99, "fp");
            var delta = new float[64];
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = -1.234f;
            }

            store.AddDelta(28, 28, 8, 8, delta);
            TileDeltaStore decoded = TileDeltaStore.Decode(store.Encode());
            Assert.AreEqual(store.DirtyChunkCount, decoded.DirtyChunkCount);
            for (int z = 28; z < 36; z++)
            {
                for (int x = 28; x < 36; x++)
                {
                    Assert.AreEqual(store.GetDelta(x, z), decoded.GetDelta(x, z), 1e-6f);
                }
            }
        }

        [Test]
        public void AddingTheOppositeDelta_DropsEveryZeroChunk()
        {
            var store = new TileDeltaStore(0, 0, 1, "fp");
            var down = new float[64];
            var up = new float[64];
            for (int i = 0; i < down.Length; i++)
            {
                down[i] = -1.234f;
                up[i] = 1.234f;
            }

            store.AddDelta(28, 28, 8, 8, down);
            Assert.AreEqual(4, store.DirtyChunkCount);
            store.AddDelta(28, 28, 8, 8, up);
            Assert.AreEqual(0, store.DirtyChunkCount);
            Assert.AreEqual(0f, store.GetDelta(30, 30), 0f);
        }

        [Test]
        public void AboveInt16Range_SaturatesAndFlags()
        {
            var store = new TileDeltaStore(0, 0, 1, "fp");
            var delta = new float[] { 40f };
            Assert.IsTrue(store.AddDelta(0, 0, 1, 1, delta));
            Assert.AreEqual(32.767f, store.GetDelta(0, 0), 1e-3f);
        }

        [Test]
        public void EdgeChunk_RoundTrips()
        {
            var store = new TileDeltaStore(0, 0, 1, "fp");
            var delta = new float[] { -0.5f };
            store.AddDelta(512, 512, 1, 1, delta);
            Assert.AreEqual(1, store.DirtyChunkCount);
            Assert.IsTrue(store.TryGetDirtyChunk(0, out int localX, out int localZ, out int width, out int height));
            Assert.AreEqual(512, localX);
            Assert.AreEqual(512, localZ);
            Assert.AreEqual(1, width);
            Assert.AreEqual(1, height);

            TileDeltaStore decoded = TileDeltaStore.Decode(store.Encode());
            Assert.AreEqual(1, decoded.DirtyChunkCount);
            Assert.AreEqual(-0.5f, decoded.GetDelta(512, 512), 1e-6f);
        }

        [Test]
        public void ApplyTo_AddsTheDeltaToTileHeights()
        {
            var store = new TileDeltaStore(0, 0, 1, "fp");
            var heights = new float[513 * 513];
            heights[0] = 10f;
            store.AddDelta(0, 0, 1, 1, new[] { -1f });
            store.ApplyTo(heights);
            Assert.AreEqual(9f, heights[0], 1e-5f);
            Assert.AreEqual(0f, heights[1], 0f);
        }
    }
}
