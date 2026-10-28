// Lightweight value handle to a registered house: safe to cache for one tick, delegates the mutable facts to the
// instance, and can pick a random interior point without exposing the registry or allocating.

using UnityEngine;

namespace Zombera.Interiors
{
    public readonly struct HouseHandle
    {
        /// <summary>Door index sentinel that resolves to the plan's front door, or 0 when the house has no plan.</summary>
        public const int FrontDoor = -1;

        private readonly HouseInstance _instance;

        public HouseHandle(HouseInstance instance) => _instance = instance;

        public bool IsValid => _instance != null;

        /// <summary>The registered instance (callers that need the baked plan, e.g. the spawn picker); null when default.</summary>
        public HouseInstance Instance => _instance;

        public int Id => _instance != null ? _instance.Id : 0;

        public long EntityId => _instance != null ? _instance.EntityId : 0L;

        public Vector3 FrontDoorWorld => _instance != null ? _instance.FrontDoorWorld : Vector3.zero;

        public Vector3 FrontDoorOutward => _instance != null ? _instance.FrontDoorOutward : Vector3.zero;

        public Bounds WorldBounds => _instance != null ? _instance.WorldBounds : default;

        public int StoreyCount => _instance != null ? _instance.StoreyCount : 0;

        public bool IsInteractive => _instance != null && _instance.IsInteractive;

        /// <summary>
        /// A random point in a random occupied cell of <paramref name="storey"/>, jittered by up to 0.35 cell from
        /// the cell centre and returned in world space. The requested storey is clamped to 0 when it does not exist.
        /// </summary>
        public Vector3 RandomInteriorPoint(int storey, ref uint rng)
        {
            if (_instance == null) return Vector3.zero;

            var plan = _instance.Plan;
            if (plan == null || plan.width <= 0 || plan.depth <= 0 || plan.storeyCount <= 0 || plan.cellSize <= 0f)
                return FallbackPoint(ref rng);

            if (!plan.InStorey(storey)) storey = 0;
            var total = CountOccupied(plan, storey);
            if (total == 0) return _instance.Position;

            FindCell(plan, storey, (int)(NextUInt(ref rng) % (uint)total), out var x, out var z);
            var jitterX = SignedFloat(ref rng) * 0.35f * plan.cellSize;
            var jitterZ = SignedFloat(ref rng) * 0.35f * plan.cellSize;
            var centre = plan.CellCentreLocal(storey, x, z);
            return _instance.LocalToWorld(new Vector3(centre.x + jitterX, centre.y, centre.z + jitterZ));
        }

        private Vector3 FallbackPoint(ref uint rng)
        {
            var rect = _instance.FallbackFootprintXZ;
            var x = rect.xMin + UnsignedFloat(ref rng) * rect.width;
            var z = rect.yMin + UnsignedFloat(ref rng) * rect.height;
            return new Vector3(x, _instance.Position.y, z);
        }

        private static int CountOccupied(HousePlanData plan, int storey)
        {
            var count = 0;
            for (var z = 0; z < plan.depth; z++)
            for (var x = 0; x < plan.width; x++)
            {
                if (plan.IsOccupied(storey, x, z)) count++;
            }

            return count;
        }

        private static void FindCell(HousePlanData plan, int storey, int pick, out int x, out int z)
        {
            var seen = 0;
            for (var cz = 0; cz < plan.depth; cz++)
            for (var cx = 0; cx < plan.width; cx++)
            {
                if (!plan.IsOccupied(storey, cx, cz)) continue;
                if (seen++ != pick) continue;
                x = cx;
                z = cz;
                return;
            }

            x = 0;
            z = 0;
        }

        private static uint NextUInt(ref uint rng)
        {
            var x = rng != 0u ? rng : 0x9E3779B9u;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            rng = x;
            return x;
        }

        private static float UnsignedFloat(ref uint rng) => (NextUInt(ref rng) & 0xFFFFFFu) / 16777216f;

        private static float SignedFloat(ref uint rng) => UnsignedFloat(ref rng) * 2f - 1f;
    }
}
