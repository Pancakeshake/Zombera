// One house in the registry: its transform, optional baked plan, world AABB and the containment test used by
// occupancy and the spatial index. Plan space is the building root's local space; with no plan the fallback
// world-AABB rect and height are used instead.

using System.Collections.Generic;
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

        /// <summary>Hex lot id from placement (lot-based identity); empty when the area had no lot binding.</summary>
        public string LotId;

        /// <summary>Slot ordinal inside the lot (0 for a single-lot building); part of the lot-based key.</summary>
        public int Slot;

        /// <summary>Hex district id used by the K2 grid rule when <see cref="LotId"/> is empty.</summary>
        public string AreaId;
        /// <summary>Ordinal inside the area for the K2 grid rule; -1 when not written.</summary>
        public int AreaOrdinal = -1;

        public HouseIdentityData ToIdentityData() =>
            new HouseIdentityData(LotId, Slot, AreaId, AreaOrdinal, Position.x, Position.y, Position.z, ArchetypeKey);

        public static implicit operator HouseIdentityData(HouseInstance house) =>
            house == null ? default : house.ToIdentityData();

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

        /// <summary>
        /// World centre and outward XZ direction of a plan door. Mirrors the plan-edge midpoint rule the baker
        /// uses, so the persistent blocker and a chunk's leaf agree on where the opening is.
        /// </summary>
        public bool TryGetDoorWorld(int doorIndex, out Vector3 center, out Vector3 outward)
        {
            center = Position;
            outward = Vector3.forward;
            if (!HasUsablePlan || doorIndex < 0 || doorIndex >= Plan.doors.Length) return false;

            var door = Plan.doors[doorIndex];
            if (door == null) return false;

            ResolveDoorLocal(door, out var local, out outward);
            center = LocalToWorld(local);
            outward = Rotate(SafeRotation, outward);
            return true;
        }

        /// <summary>
        ///     Approach point of a door on the side of the opening nearer <paramref name="from" />, 1.1 m off the
        ///     door centre. Shares <see cref="DoorApproachMath" /> with <see cref="DoorInteractionIntent" />, so the
        ///     registry API and the input resolver can never disagree about which side is near.
        /// </summary>
        public bool TryGetDoorApproach(int doorIndex, Vector3 from, out Vector3 approach)
        {
            approach = Position;
            if (!TryGetDoorWorld(doorIndex, out var center, out var outward)) return false;

            approach = DoorApproachMath.ResolveApproach(center, outward, from);
            return true;
        }

        /// <summary>
        /// Number of baked window openings on every storey, ground floor first. Windows come from the plan's cell
        /// edges (<see cref="HouseEdgeKind.Window"/>), not from live children, so proxy and real agree.
        /// </summary>
        public int WindowCount
        {
            get
            {
                EnsureWindows();
                return _windowCache != null ? _windowCache.Length : 0;
            }
        }

        /// <summary>
        /// World centre and outward XZ direction of a window, indexed by the stable order
        /// (storey, wall side, line, position along the wall). Recomputes only when <see cref="Plan"/> changes.
        /// </summary>
        public bool TryGetWindowWorld(int index, out Vector3 centre, out Vector3 outward)
        {
            centre = Position;
            outward = Vector3.forward;
            if (!EnsureWindows() || index < 0 || index >= _windowCache.Length) return false;

            var window = _windowCache[index];
            centre = window.Centre;
            outward = window.Outward;
            return true;
        }

        /// <summary>
        /// Number of EXTERIOR SOLID wall segments on every storey, ground floor first: one per cell edge that has
        /// house cells on one side and outside on the other. Window, door and interior walls are excluded, so
        /// proxy and real instances sharing a plan report the same fortification targets.
        /// </summary>
        public int WallSegmentCount
        {
            get
            {
                EnsureWallSegments();
                return _wallCache != null ? _wallCache.Length : 0;
            }
        }

        /// <summary>
        /// World centre, outward XZ direction and width of one exterior solid wall segment, in the same stable
        /// order as windows (storey, side -X/+X/-Z/+Z, wall line, span).
        /// </summary>
        public bool TryGetWallSegmentWorld(int index, out Vector3 centre, out Vector3 outward, out float width)
        {
            centre = Position;
            outward = Vector3.forward;
            width = 0f;
            if (!EnsureWallSegments() || index < 0 || index >= _wallCache.Length) return false;

            var wall = _wallCache[index];
            centre = wall.Centre;
            outward = wall.Outward;
            width = wall.Width;
            return true;
        }

        private struct EdgeRecord
        {
            public Vector3 Centre;
            public Vector3 Outward;
            public float Width;
        }

        private EdgeRecord[] _windowCache;
        private HousePlanData _windowCachePlan;
        private EdgeRecord[] _wallCache;
        private HousePlanData _wallCachePlan;

        private bool EnsureWindows()
        {
            if (ReferenceEquals(_windowCachePlan, Plan) && _windowCache != null) return _windowCache.Length > 0;

            _windowCachePlan = Plan;
            _windowCache = null;
            if (!HasUsablePlan) return false;

            _windowCache = BuildEdges(HouseEdgeKind.Window, exteriorOnly: false);
            return _windowCache.Length > 0;
        }

        private bool EnsureWallSegments()
        {
            if (ReferenceEquals(_wallCachePlan, Plan) && _wallCache != null) return _wallCache.Length > 0;

            _wallCachePlan = Plan;
            _wallCache = null;
            if (!HasUsablePlan) return false;

            _wallCache = BuildEdges(HouseEdgeKind.Solid, exteriorOnly: true);
            return _wallCache.Length > 0;
        }

        /// <summary>
        /// Builds one edge list in (storey, side -X/+X/-Z/+Z, wall line, span) order. Solid edges are additionally
        /// required to be exterior, which drops interior walls whose two neighbouring cells are both occupied.
        /// </summary>
        private EdgeRecord[] BuildEdges(HouseEdgeKind kind, bool exteriorOnly)
        {
            var edges = new List<EdgeRecord>(Plan.storeyCount * 4);
            for (var storey = 0; storey < Plan.storeyCount; storey++)
            for (var side = 0; side < 4; side++)
                AppendSideEdges(storey, side, kind, exteriorOnly, edges);
            return edges.ToArray();
        }

        /// <summary>
        /// Appends one wall side's edges in line order. Sides are -X, +X, -Z, +Z, so the list is already sorted by
        /// (storey, side, wall line, position along that wall) without a runtime sort.
        /// </summary>
        private void AppendSideEdges(int storey, int side, HouseEdgeKind kind, bool exteriorOnly,
            List<EdgeRecord> edges)
        {
            var vertical = side < 2;
            var lineLimit = vertical ? Plan.width : Plan.depth;
            var spanCount = vertical ? Plan.depth : Plan.width;

            for (var line = 0; line <= lineLimit; line++)
            for (var span = 0; span < spanCount; span++)
            {
                if (!TryResolveEdgeAt(storey, side, vertical, line, span, kind, exteriorOnly, out var edge)) continue;
                edges.Add(edge);
            }
        }

        private bool TryResolveEdgeAt(int storey, int side, bool vertical, int line, int span,
            HouseEdgeKind kind, bool exteriorOnly, out EdgeRecord edge)
        {
            edge = default;
            var edgeKind = vertical ? Plan.GetVEdge(storey, line, span) : Plan.GetHEdge(storey, line, span);
            if (edgeKind != kind) return false;
            if (exteriorOnly &&
                !(vertical ? Plan.IsExteriorVEdge(storey, line, span) : Plan.IsExteriorHEdge(storey, line, span)))
                return false;

            var sign = vertical
                ? OutwardSign(storey, line - 1, span, line, span)
                : OutwardSign(storey, span, line - 1, span, line);
            var positiveOutward = side == 1 || side == 3;
            if ((sign > 0f) != positiveOutward) return false;

            edge = ResolveEdge(storey, vertical, line, span, sign);
            return true;
        }

        private EdgeRecord ResolveEdge(int storey, bool vertical, int line, int span, float sign)
        {
            var y = Plan.StoreyBaseLocalY(storey);
            var cell = Plan.cellSize;
            var origin = Plan.originLocal;

            if (vertical)
            {
                var local = new Vector3(origin.x + line * cell, y, origin.z + (span + 0.5f) * cell);
                return new EdgeRecord
                {
                    Centre = LocalToWorld(local),
                    Outward = Rotate(SafeRotation, new Vector3(sign, 0f, 0f)),
                    Width = cell,
                };
            }

            var horizontal = new Vector3(origin.x + (span + 0.5f) * cell, y, origin.z + line * cell);
            return new EdgeRecord
            {
                Centre = LocalToWorld(horizontal),
                Outward = Rotate(SafeRotation, new Vector3(0f, 0f, sign)),
                Width = cell,
            };
        }

        private void ResolveDoorLocal(HouseDoorRecord door, out Vector3 local, out Vector3 outward)
        {
            if (door.vertical)
            {
                var x = Plan.originLocal.x + door.line * Plan.cellSize;
                var z = Plan.originLocal.z + (door.span + 0.5f) * Plan.cellSize;
                local = new Vector3(x, Plan.StoreyBaseLocalY(door.storey), z);
                outward = new Vector3(OutwardSign(door.storey, door.line - 1, door.span, door.line, door.span), 0f, 0f);
                return;
            }

            var hx = Plan.originLocal.x + (door.span + 0.5f) * Plan.cellSize;
            var hz = Plan.originLocal.z + door.line * Plan.cellSize;
            local = new Vector3(hx, Plan.StoreyBaseLocalY(door.storey), hz);
            outward = new Vector3(0f, 0f, OutwardSign(door.storey, door.span, door.line - 1, door.span, door.line));
        }

        /// <summary>+1 when only the negative-side cell is occupied (the outside is positive), else -1.</summary>
        private float OutwardSign(int storey, int negX, int negZ, int posX, int posZ)
        {
            var negativeSide = Plan.IsOccupied(storey, negX, negZ);
            var positiveSide = Plan.IsOccupied(storey, posX, posZ);
            return negativeSide && !positiveSide ? 1f : -1f;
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

    /// <summary>
    ///     Pure door-approach math, kept here so <see cref="HouseInstance.TryGetDoorApproach" /> and
    ///     <see cref="DoorInteractionIntent" /> share one side test and one near-side point instead of two copies that
    ///     can drift apart (the registry API previously landed on the side ACROSS the door).
    /// </summary>
    internal static class DoorApproachMath
    {
        /// <summary>
        ///     Distance from the door centre to the walk target. The closed door's carve is a doorway-deep box, so
        ///     1.1 m keeps the target off it while staying well inside the 2.5 m interaction reach.
        /// </summary>
        public const float OffsetMeters = 1.1f;

        private const float MinDirectionSqr = 0.0001f;

        /// <summary>+1 on the outward side of the door, -1 on the room side, 0 on the door plane itself.</summary>
        public static int SideOfDoor(Vector3 center, Vector3 outward, Vector3 point)
        {
            var normal = outward;
            normal.y = 0f;
            if (normal.sqrMagnitude <= MinDirectionSqr) return 0;

            var offset = point - center;
            offset.y = 0f;
            var dot = Vector3.Dot(offset, normal);
            if (dot > MinDirectionSqr) return 1;
            if (dot < -MinDirectionSqr) return -1;
            return 0;
        }

        /// <summary>
        ///     The approach point on the SAME side of the door as <paramref name="from" />. The closed door's carve
        ///     splits the NavMesh at the opening, so a far-side target makes the walk's path partial — which is what
        ///     made the unit's auto-open logic open the very door the player was walking to.
        /// </summary>
        public static Vector3 ResolveApproach(Vector3 center, Vector3 outward, Vector3 from,
            float offsetMeters = OffsetMeters)
        {
            var normal = outward;
            normal.y = 0f;
            if (normal.sqrMagnitude <= MinDirectionSqr) return center;

            normal.Normalize();
            var side = SideOfDoor(center, normal, from);
            if (side == 0) side = 1;
            return center + normal * (side * Mathf.Max(0f, offsetMeters));
        }

        /// <summary>True when a NavMesh sample stayed on the actor's side instead of crossing the closed doorway.</summary>
        public static bool IsOnActorSide(Vector3 center, Vector3 outward, Vector3 from, Vector3 point)
        {
            var actorSide = SideOfDoor(center, outward, from);
            return actorSide == 0 || SideOfDoor(center, outward, point) == actorSide;
        }
    }
}
