// TerrainPlacementWorld.cs — the only fake port in the lab: terrain slope and footprint height come
// from the recorded HeightGrid; every non-terrain port passes (there are no units/props/houses here).
using Zombera.Building;
using Zombera.Sandbox.Sim;

namespace Zombera.BuildingLab.Sim
{
    internal sealed class TerrainPlacementWorld : IPlacementWorld
    {
        private readonly HeightGrid _grid;

        public TerrainPlacementWorld(HeightGrid grid)
        {
            _grid = grid;
        }

        public bool GameStatePlaying => true;

        public bool TileReady(Vec3 position) => true;

        public float SlopeDegreesAt(float x, float z) => _grid.SlopeDegreesAt(x, z);

        /// <summary>Max−min height over a 5×5 sample lattice across the (rotated) footprint.</summary>
        public float FootprintHeightError(Footprint2D footprint)
        {
            const int Steps = 5;
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int iz = 0; iz < Steps; iz++)
            {
                float tz = Steps == 1 ? 0f : (iz / (float)(Steps - 1)) * 2f - 1f;
                for (int ix = 0; ix < Steps; ix++)
                {
                    float tx = Steps == 1 ? 0f : (ix / (float)(Steps - 1)) * 2f - 1f;
                    Vec2 local = new Vec2(tx * footprint.HalfExtents.X, tz * footprint.HalfExtents.Y);
                    Vec2 world = footprint.ToWorld(local);
                    float height = _grid.HeightAt(world.X, world.Y);
                    if (height < min) min = height;
                    if (height > max) max = height;
                }
            }
            return max - min;
        }

        public bool OverlapsBlocking(Footprint2D footprint, int excludeAnchorId) => false;

        public bool ReachableByBuilder(Vec3 position) => true;

        public bool BlocksOnlyOccupiedEntrance(Footprint2D footprint) => false;

        public bool OwnedByOther(Vec3 position, out int houseId)
        {
            houseId = 0;
            return false;
        }

        public bool InsideResolvedTile(Vec3 position) => true;
    }

    internal sealed class AlwaysMaterials : IMaterialQuery
    {
        public static readonly AlwaysMaterials Instance = new AlwaysMaterials();

        public bool Has(ItemCost[] cost) => true;
    }
}
