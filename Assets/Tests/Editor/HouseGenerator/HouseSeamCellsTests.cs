using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.Tests.Editor.HouseGenerator
{
    [TestFixture]
    internal sealed class HouseSeamCellsTests
    {
        private const float CellSize = 3f;

        private static ((int x, int z) a, (int x, int z) b) Pair(
            HouseSeamAxis axis, float seamCoord, float centreCoord)
        {
            HouseSeamCells.Pair(axis, seamCoord, centreCoord, CellSize, out var a, out var b);
            return (a, b);
        }

        [Test]
        public void AlongZ_Seam4_5_ReturnsCells1And2()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, 4.5f, 0f);
            Assert.AreEqual((1, 0), pair.a);
            Assert.AreEqual((2, 0), pair.b);
        }

        [Test]
        public void AlongZ_Seam10_5_ReturnsCells3And4()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, 10.5f, 0f);
            Assert.AreEqual((3, 0), pair.a);
            Assert.AreEqual((4, 0), pair.b);
        }

        [Test]
        public void AlongX_Seam4_5_ReturnsRows1And2()
        {
            var pair = Pair(HouseSeamAxis.AlongX, 4.5f, 0f);
            Assert.AreEqual((0, 1), pair.a);
            Assert.AreEqual((0, 2), pair.b);
        }

        [Test]
        public void AlongX_Seam10_5_ReturnsRows3And4()
        {
            var pair = Pair(HouseSeamAxis.AlongX, 10.5f, 0f);
            Assert.AreEqual((0, 3), pair.a);
            Assert.AreEqual((0, 4), pair.b);
        }

        [Test]
        public void ThicknessPull_4_45_MatchesSeam4_5()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, 4.45f, 3f);
            Assert.AreEqual((1, 1), pair.a);
            Assert.AreEqual((2, 1), pair.b);
        }

        [Test]
        public void ThicknessPull_4_55_MatchesSeam4_5()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, 4.55f, 3f);
            Assert.AreEqual((1, 1), pair.a);
            Assert.AreEqual((2, 1), pair.b);
        }

        [Test]
        public void CentreCoordinates_RoundToRows_0_1_2_3()
        {
            Assert.AreEqual((1, 0), Pair(HouseSeamAxis.AlongZ, 4.5f, 0f).a);
            Assert.AreEqual((1, 1), Pair(HouseSeamAxis.AlongZ, 4.5f, 3f).a);
            Assert.AreEqual((1, 2), Pair(HouseSeamAxis.AlongZ, 4.5f, 6f).a);
            Assert.AreEqual((1, 3), Pair(HouseSeamAxis.AlongZ, 4.5f, 9f).a);
        }

        [Test]
        public void CentreCoordinates_RoundToColumns_0_1_2_3()
        {
            Assert.AreEqual((0, 1), Pair(HouseSeamAxis.AlongX, 4.5f, 0f).a);
            Assert.AreEqual((1, 1), Pair(HouseSeamAxis.AlongX, 4.5f, 3f).a);
            Assert.AreEqual((2, 1), Pair(HouseSeamAxis.AlongX, 4.5f, 6f).a);
            Assert.AreEqual((3, 1), Pair(HouseSeamAxis.AlongX, 4.5f, 9f).a);
        }

        [Test]
        public void NegativeSeam_IsOutsideInterior_AndBoundsReject()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, -1.5f, 0f);
            Assert.AreEqual((-1, 0), pair.a);
            Assert.AreEqual((0, 0), pair.b);
            Assert.AreEqual(false, Inside(6, 4, pair.a) && Inside(6, 4, pair.b));
        }

        [Test]
        public void FarPerimeterSeam_IsOutsideInterior_AndBoundsReject()
        {
            var pair = Pair(HouseSeamAxis.AlongZ, 16.5f, 0f);
            Assert.AreEqual((5, 0), pair.a);
            Assert.AreEqual((6, 0), pair.b);
            Assert.AreEqual(false, Inside(6, 4, pair.a) && Inside(6, 4, pair.b));
        }

        // The generator's TrySeamCellPair bounds check, copied exactly (Planning.cs).
        private static bool Inside(int width, int depth, (int x, int z) cell) =>
            cell.x >= 0 && cell.x < width && cell.z >= 0 && cell.z < depth;
    }
}
