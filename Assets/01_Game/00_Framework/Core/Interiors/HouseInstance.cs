// One house in the registry: its transform, optional baked plan, world AABB and the containment test used by
// occupancy and the spatial index. Plan space is the building root's local space; with no plan the fallback
// world-AABB rect and height are used instead.

using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class HouseInstance
    {
        public int Id;
        public long EntityId;

        /// <summary>Null for a proxy or un-baked building: containment falls back to the footprint rect.</summary>
        public HousePlanData Plan;

        public Vector3 Position;
        public Quaternion Rotation;

        /// <summary>World AABB rect used when <see cref="Plan"/> is null.</summary>
        public Rect FallbackFootprintXZ;
        public float FallbackHeight = 6f;

        public Vector3 FrontDoorWorld;
        public Vector3 FrontDoorOutward;
        public string ArchetypeKey;

        /// <summary>Set by the host on proxy&lt;-&gt;real swaps; surfaced through <see cref="HouseHandle"/>.</summary>
        public bool IsInteractive;

        internal int IndexStamp;

        public Bounds WorldBounds { get; private set; }

        public int StoreyCount => HasUsablePlan ? Plan.storeyCount : 1;

        private bool HasUsablePlan =>
            Plan != null && Plan.width > 0 && Plan.depth > 0 && Plan.storeyCount > 0 &&
            Plan.cellSize > 0f && Plan.storeyHeight > 0f;

        private Quaternion SafeRotation
        {
            get
            {
                var r = Rotation;
                var zero = r.x == 0f && r.y == 0f && r.z == 0f && r.w == 0f;
                return zero ? new Quaternion(0f, 0f, 0f, 1f) : r;
            }
        }

        // Managed quaternion math only: Quaternion.Inverse/operator* are engine externs in the offline host.
        private static Quaternion Inverse(Quaternion q)
        {
            var norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (norm <= 1e-12f) return new Quaternion(0f, 0f, 0f, 1f);
            var inv = 1f / norm;
            return new Quaternion(-q.x * inv, -q.y * inv, -q.z * inv, q.w * inv);
        }

        private static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            var tx = 2f * (q.y * v.z - q.z * v.y);
            var ty = 2f * (q.z * v.x - q.x * v.z);
            var tz = 2f * (q.x * v.y - q.y * v.x);
            var cx = q.y * tz - q.z * ty;
            var cy = q.z * tx - q.x * tz;
            var cz = q.x * ty - q.y * tx;
            return new Vector3(
                v.x + q.w * tx + cx,
                v.y + q.w * ty + cy,
                v.z + q.w * tz + cz);
        }

        public Vector3 WorldToLocal(Vector3 world) => Rotate(Inverse(SafeRotation), world - Position);

        public Vector3 LocalToWorld(Vector3 local) => Position + Rotate(SafeRotation, local);

        /// <summary>Recomputes <see cref="WorldBounds"/> from the plan's cell grid corners or the fallback rect.</summary>
        public void RecomputeBounds()
        {
            if (!HasUsablePlan)
            {
                RecomputeFallbackBounds();
                return;
            }

            var o = Plan.originLocal;
            var x0 = o.x;
            var x1 = o.x + Plan.width * Plan.cellSize;
            var z0 = o.z;
            var z1 = o.z + Plan.depth * Plan.cellSize;
            var y0 = o.y;
            var y1 = o.y + Plan.storeyCount * Plan.storeyHeight;

            var bounds = new Bounds(LocalToWorld(new Vector3(x0, y0, z0)), Vector3.zero);
            EncapsulateCorner(ref bounds, x0, y0, z1);
            EncapsulateCorner(ref bounds, x0, y1, z0);
            EncapsulateCorner(ref bounds, x0, y1, z1);
            EncapsulateCorner(ref bounds, x1, y0, z0);
            EncapsulateCorner(ref bounds, x1, y0, z1);
            EncapsulateCorner(ref bounds, x1, y1, z0);
            EncapsulateCorner(ref bounds, x1, y1, z1);
            WorldBounds = bounds;
        }

        private void EncapsulateCorner(ref Bounds bounds, float x, float y, float z) =>
            bounds.Encapsulate(LocalToWorld(new Vector3(x, y, z)));

        private void RecomputeFallbackBounds()
        {
            var rect = FallbackFootprintXZ;
            var height = FallbackHeight > 0f ? FallbackHeight : 0f;
            var centre = new Vector3(rect.xMin + rect.width * 0.5f, Position.y + height * 0.5f, rect.yMin + rect.height * 0.5f);
            WorldBounds = new Bounds(centre, new Vector3(rect.width, height, rect.height));
        }

        /// <summary>
        /// True when <paramref name="world"/> is inside this house grown by <paramref name="margin"/> (negative
        /// shrinks). With a plan the storey is taken from local Y and the XZ point must be within the margin of an
        /// occupied cell of that storey; a negative margin additionally keeps it clear of unoccupied edges.
        /// </summary>
        public bool ContainsWorld(Vector3 world, float margin, out int storey)
        {
            if (HasUsablePlan) return PlanContains(world, margin, out storey);
            return FallbackContains(world, margin, out storey);
        }

        private bool PlanContains(Vector3 world, float margin, out int storey)
        {
            storey = 0;
            var local = WorldToLocal(world);
            var baseY = Plan.originLocal.y;
            var topY = baseY + Plan.storeyCount * Plan.storeyHeight;
            if (local.y < baseY - 0.5f || local.y > topY) return false;

            storey = Plan.StoreyAtLocalY(local.y);
            if (!Plan.InStorey(storey)) return false;

            return margin < 0f
                ? ShrunkContains(storey, local, -margin)
                : NearestCellDistance(storey, local, margin) <= margin;
        }

        private bool ShrunkContains(int storey, Vector3 local, float amount)
        {
            if (!Plan.TryLocalToCell(local, out var x, out var z) || !Plan.IsOccupied(storey, x, z)) return false;

            var cell = Plan.cellSize;
            var x0 = Plan.originLocal.x + x * cell;
            var z0 = Plan.originLocal.z + z * cell;

            if (!Plan.IsOccupied(storey, x - 1, z) && local.x - x0 < amount) return false;
            if (!Plan.IsOccupied(storey, x + 1, z) && x0 + cell - local.x < amount) return false;
            if (!Plan.IsOccupied(storey, x, z - 1) && local.z - z0 < amount) return false;
            if (!Plan.IsOccupied(storey, x, z + 1) && z0 + cell - local.z < amount) return false;
            return true;
        }

        /// <summary>Euclidean XZ distance from the point to the nearest occupied cell of the storey.</summary>
        private float NearestCellDistance(int storey, Vector3 local, float margin)
        {
            var cell = Plan.cellSize;
            var minX = Mathf.FloorToInt((local.x - margin - Plan.originLocal.x) / cell);
            var maxX = Mathf.FloorToInt((local.x + margin - Plan.originLocal.x) / cell);
            var minZ = Mathf.FloorToInt((local.z - margin - Plan.originLocal.z) / cell);
            var maxZ = Mathf.FloorToInt((local.z + margin - Plan.originLocal.z) / cell);

            minX = Mathf.Clamp(minX, 0, Plan.width - 1);
            minZ = Mathf.Clamp(minZ, 0, Plan.depth - 1);
            maxX = Mathf.Clamp(maxX, 0, Plan.width - 1);
            maxZ = Mathf.Clamp(maxZ, 0, Plan.depth - 1);

            var best = float.MaxValue;
            for (var x = minX; x <= maxX; x++)
            for (var z = minZ; z <= maxZ; z++)
            {
                if (!Plan.IsOccupied(storey, x, z)) continue;
                var x0 = Plan.originLocal.x + x * cell;
                var z0 = Plan.originLocal.z + z * cell;
                var dx = Mathf.Max(x0 - local.x, 0f) + Mathf.Max(local.x - (x0 + cell), 0f);
                var dz = Mathf.Max(z0 - local.z, 0f) + Mathf.Max(local.z - (z0 + cell), 0f);
                var distance = Mathf.Sqrt(dx * dx + dz * dz);
                if (distance < best) best = distance;
            }

            return best;
        }

        private bool FallbackContains(Vector3 world, float margin, out int storey)
        {
            storey = 0;
            var rect = FallbackFootprintXZ;
            if (world.x < rect.xMin - margin || world.x > rect.xMax + margin) return false;
            if (world.z < rect.yMin - margin || world.z > rect.yMax + margin) return false;
            return world.y >= Position.y - 0.5f && world.y <= Position.y + FallbackHeight;
        }
    }
}
