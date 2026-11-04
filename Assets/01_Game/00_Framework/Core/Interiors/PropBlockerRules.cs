// Pure box-collider rules for interior props. No UnityEditor (or UnityEngine) dependency: the editor pass
// measures the local bounds and the collider/layer facts, then asks this type what to do.

using System;

namespace Zombera.Interiors
{
    /// <summary>Combined renderer bounds expressed in the prop root's local space.</summary>
    public readonly struct PropBlockerBounds
    {
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float CenterZ;
        public readonly float SizeX;
        public readonly float SizeY;
        public readonly float SizeZ;

        public PropBlockerBounds(
            float centerX, float centerY, float centerZ,
            float sizeX, float sizeY, float sizeZ)
        {
            CenterX = centerX;
            CenterY = centerY;
            CenterZ = centerZ;
            SizeX = sizeX;
            SizeY = sizeY;
            SizeZ = sizeZ;
        }

        /// <summary>The longest of the three local axes; what the size threshold is judged on.</summary>
        public float LargestDimension => Math.Max(SizeX, Math.Max(SizeY, SizeZ));
    }

    /// <summary>What is known about one placed interior prop before deciding whether to block it.</summary>
    public readonly struct PropBlockerFacts
    {
        public readonly PropBlockerBounds Bounds;
        public readonly bool HasRenderer;
        public readonly bool HasCollider;
        public readonly int Layer;

        public PropBlockerFacts(PropBlockerBounds bounds, bool hasRenderer, bool hasCollider, int layer)
        {
            Bounds = bounds;
            HasRenderer = hasRenderer;
            HasCollider = hasCollider;
            Layer = layer;
        }
    }

    /// <summary>What the prop-blocker pass should do with one placed interior prop.</summary>
    public enum PropBlockerAction
    {
        SkipNoRenderer,
        SkipAlreadyBlocked,
        SkipNavMeshLayer,
        SkipTooSmall,
        AddBox,
    }

    /// <summary>
    ///     An oriented rectangle on the XZ plane, in the house root's local space. Both axes are unit vectors:
    ///     a yaw-only prop and a yawed doorway both keep their own frame, and an axis-aligned stair square is
    ///     just the identity frame.
    /// </summary>
    public readonly struct PropBlockerRect
    {
        public readonly float CenterX;
        public readonly float CenterZ;
        public readonly float HalfSizeX;
        public readonly float HalfSizeZ;
        public readonly float AxisXx;
        public readonly float AxisXz;
        public readonly float AxisZx;
        public readonly float AxisZz;

        private PropBlockerRect(
            float centerX, float centerZ, float halfSizeX, float halfSizeZ,
            float axisXx, float axisXz, float axisZx, float axisZz)
        {
            CenterX = centerX;
            CenterZ = centerZ;
            HalfSizeX = halfSizeX;
            HalfSizeZ = halfSizeZ;
            AxisXx = axisXx;
            AxisXz = axisXz;
            AxisZx = axisZx;
            AxisZz = axisZz;
        }

        /// <summary>An axis-aligned rectangle: X along house +X, Z along house +Z.</summary>
        public static PropBlockerRect AxisAligned(
            float centerX, float centerZ, float sizeX, float sizeZ) =>
            new(centerX, centerZ, Math.Abs(sizeX) * 0.5f, Math.Abs(sizeZ) * 0.5f, 1f, 0f, 0f, 1f);

        /// <summary>
        ///     A rectangle rotated by <paramref name="yawDegrees" /> about +Y. Unity yaw turns +X toward -Z, so
        ///     the X axis is (cos, -sin) and the Z axis is (sin, cos).
        /// </summary>
        public static PropBlockerRect FromYaw(
            float centerX, float centerZ, float sizeX, float sizeZ, float yawDegrees)
        {
            var radians = yawDegrees * (Math.PI / 180d);
            var cos = (float)Math.Cos(radians);
            var sin = (float)Math.Sin(radians);
            return new PropBlockerRect(
                centerX, centerZ, Math.Abs(sizeX) * 0.5f, Math.Abs(sizeZ) * 0.5f,
                cos, -sin, sin, cos);
        }

        /// <summary>
        ///     A door's keep-clear volume: the opening width along the wall and 0.9 m to EACH side of it (the
        ///     wall plane is the rectangle's centre line, not one of its edges).
        /// </summary>
        public static PropBlockerRect DoorClearance(
            float centerX, float centerZ, float yawDegrees, float openingWidth) =>
            FromYaw(centerX, centerZ, openingWidth,
                PropBlockerRules.DoorClearanceMeters * 2f, yawDegrees);

        /// <summary>The 0.9 m square kept clear at a stair foot or landing.</summary>
        public static PropBlockerRect StairClearance(float centerX, float centerZ) =>
            AxisAligned(centerX, centerZ,
                PropBlockerRules.StairClearanceMeters, PropBlockerRules.StairClearanceMeters);

        /// <summary>Expands both half extents, so a prop clears a doorway by the agent's own radius.</summary>
        public PropBlockerRect Grow(float meters)
        {
            var grow = Math.Max(0f, meters);
            return new PropBlockerRect(
                CenterX, CenterZ, HalfSizeX + grow, HalfSizeZ + grow,
                AxisXx, AxisXz, AxisZx, AxisZz);
        }

        /// <summary>
        ///     True when <paramref name="inner" /> lies entirely inside this rectangle. Used to let a cushion or a
        ///     stack of books add nothing on top of the sofa or shelf whose hole already covers it.
        /// </summary>
        public bool Contains(in PropBlockerRect inner)
        {
            if (!ContainsPoint(inner.CenterX + inner.AxisXx * inner.HalfSizeX
                                     + inner.AxisZx * inner.HalfSizeZ,
                    inner.CenterZ + inner.AxisXz * inner.HalfSizeX
                                     + inner.AxisZz * inner.HalfSizeZ))
                return false;

            if (!ContainsPoint(inner.CenterX - inner.AxisXx * inner.HalfSizeX
                                     + inner.AxisZx * inner.HalfSizeZ,
                    inner.CenterZ - inner.AxisXz * inner.HalfSizeX
                                     + inner.AxisZz * inner.HalfSizeZ))
                return false;

            if (!ContainsPoint(inner.CenterX + inner.AxisXx * inner.HalfSizeX
                                     - inner.AxisZx * inner.HalfSizeZ,
                    inner.CenterZ + inner.AxisXz * inner.HalfSizeX
                                     - inner.AxisZz * inner.HalfSizeZ))
                return false;

            return ContainsPoint(inner.CenterX - inner.AxisXx * inner.HalfSizeX
                                      - inner.AxisZx * inner.HalfSizeZ,
                inner.CenterZ - inner.AxisXz * inner.HalfSizeX
                                      - inner.AxisZz * inner.HalfSizeZ);
        }

        /// <summary>True when a house-local XZ point is inside this oriented rectangle.</summary>
        public bool ContainsPoint(float x, float z)
        {
            var dx = x - CenterX;
            var dz = z - CenterZ;
            var alongX = dx * AxisXx + dz * AxisXz;
            var alongZ = dx * AxisZx + dz * AxisZz;
            return Math.Abs(alongX) <= HalfSizeX + 0.0001f
                && Math.Abs(alongZ) <= HalfSizeZ + 0.0001f;
        }

        /// <summary>Separating-axis overlap test. Touching counts as overlap, so a prop never squeezes past.</summary>
        public bool Overlaps(in PropBlockerRect other)
        {
            return !SeparatedOn(this, other, AxisXx, AxisXz)
                && !SeparatedOn(this, other, AxisZx, AxisZz)
                && !SeparatedOn(this, other, other.AxisXx, other.AxisXz)
                && !SeparatedOn(this, other, other.AxisZx, other.AxisZz);
        }

        private static bool SeparatedOn(
            in PropBlockerRect a, in PropBlockerRect b, float axisX, float axisZ)
        {
            var distance = Math.Abs(
                (b.CenterX - a.CenterX) * axisX + (b.CenterZ - a.CenterZ) * axisZ);
            var radiusA = a.HalfSizeX * Math.Abs(a.AxisXx * axisX + a.AxisXz * axisZ)
                        + a.HalfSizeZ * Math.Abs(a.AxisZx * axisX + a.AxisZz * axisZ);
            var radiusB = b.HalfSizeX * Math.Abs(b.AxisXx * axisX + b.AxisXz * axisZ)
                        + b.HalfSizeZ * Math.Abs(b.AxisZx * axisX + b.AxisZz * axisZ);
            return distance > radiusA + radiusB;
        }
    }

    /// <summary>What is known about one prop before deciding whether it needs a proxy NavMesh blocker.</summary>
    public readonly struct PropNavBlockerFacts
    {
        public readonly bool HasRenderer;

        /// <summary>Ground storey is 0. Only the ground storey is marked.</summary>
        public readonly int Storey;

        /// <summary>House-metre X footprint, already multiplied by the prop's own scale.</summary>
        public readonly float SizeX;

        /// <summary>House-metre height, already multiplied by the prop's own scale.</summary>
        public readonly float SizeY;

        /// <summary>House-metre Z footprint, already multiplied by the prop's own scale.</summary>
        public readonly float SizeZ;

        /// <summary>The prop's XZ box after <see cref="PropBlockerRules.AgentRadiusMeters" /> has been added.</summary>
        public readonly PropBlockerRect GrownFootprint;

        /// <summary>Ground-storey doorway and stair keep-clear rectangles, in the same local space.</summary>
        public readonly PropBlockerRect[] Clearances;

        /// <summary>Height of the prop's lowest renderer point above its own storey floor, in house metres.</summary>
        public readonly float UndersideAboveFloor;

        public PropNavBlockerFacts(
            bool hasRenderer, int storey, float sizeX, float sizeY, float sizeZ,
            float undersideAboveFloor, PropBlockerRect grownFootprint,
            PropBlockerRect[] clearances)
        {
            HasRenderer = hasRenderer;
            Storey = storey;
            SizeX = sizeX;
            SizeY = sizeY;
            SizeZ = sizeZ;
            UndersideAboveFloor = undersideAboveFloor;
            GrownFootprint = grownFootprint;
            Clearances = clearances;
        }
    }

    /// <summary>What the proxy NavMesh blocker pass should do with one placed interior prop.</summary>
    public enum PropNavBlockerAction
    {
        SkipNoRenderer,
        SkipStorey,
        SkipWallMounted,
        SkipSize,
        SkipClearance,
        AddBlocker,
    }

    /// <summary>Decides which interior props get a single box collider, and why the rest do not.</summary>
    public static class PropBlockerRules
    {
        /// <summary>Props below this largest local dimension are too small to block a player.</summary>
        public const float ColliderMinSizeMeters = 0.30f;

        /// <summary>Mirrors StreamingNavMeshTileService.NavMeshBlockerLayer; colliders here drive NavMesh baking.</summary>
        public const int NavMeshBlockerLayer = 7;

        /// <summary>
        ///     Ground-storey XZ footprint needed to earn a proxy NavMesh blocker. 0.20 m² is the q2-stems floor:
        ///     a dining chair is 0.44 x 0.53 = 0.23 m², and a base cabinet is 0.42 x 0.60 = 0.25 m². The old
        ///     0.30 m² gate missed both, while still admitting the 0.30 m height floor.
        /// </summary>
        public const float BlockerMinFootprintSqm = 0.20f;

        /// <summary>Ground-storey height needed to earn a proxy NavMesh blocker. Thin boxes are fine.</summary>
        public const float BlockerMinHeightMeters = 0.30f;

        /// <summary>
        ///     A prop whose underside is this high above its floor is a wall cabinet or wall shelf: the player
        ///     walks under it, so it must not become a floor hole.
        /// </summary>
        public const float WallMountedUndersideMeters = 1.4f;

        /// <summary>Clear width of a doorway. The plan's Door edge leaves 1.2 m between its two side walls.</summary>
        public const float DoorOpeningWidthMeters = 1.2f;

        /// <summary>How far a prop's XZ box grows before it is tested against a doorway or stair.</summary>
        public const float AgentRadiusMeters = 0.35f;

        /// <summary>
        ///     Mirrors StreamingNavMeshBlockerSources.NavMeshBlockerMinThicknessMeters: the bake widens a
        ///     blocker's thinnest axis to this width before lossyScale, so clearance must be judged on it.
        /// </summary>
        public const float NavMeshBlockerMinThicknessMeters = 0.6f;

        /// <summary>Clear depth kept on EACH side of a doorway's wall plane.</summary>
        public const float DoorClearanceMeters = 0.9f;

        /// <summary>Side of the square kept clear at a stair foot or landing.</summary>
        public const float StairClearanceMeters = 0.9f;

        public static PropBlockerAction Decide(in PropBlockerFacts facts)
        {
            if (!facts.HasRenderer) return PropBlockerAction.SkipNoRenderer;
            if (facts.HasCollider) return PropBlockerAction.SkipAlreadyBlocked;
            if (facts.Layer == NavMeshBlockerLayer) return PropBlockerAction.SkipNavMeshLayer;
            if (facts.Bounds.LargestDimension < ColliderMinSizeMeters) return PropBlockerAction.SkipTooSmall;
            return PropBlockerAction.AddBox;
        }

        /// <summary>
        ///     Ground storey, then wall-mounted, then size, then clearance. A prop that is both upstairs and
        ///     large is reported as a storey skip, which is the reason that keeps the whole pass cheap.
        /// </summary>
        public static PropNavBlockerAction DecideNavBlocker(in PropNavBlockerFacts facts)
        {
            if (!facts.HasRenderer) return PropNavBlockerAction.SkipNoRenderer;
            if (facts.Storey != 0) return PropNavBlockerAction.SkipStorey;
            if (facts.UndersideAboveFloor >= WallMountedUndersideMeters)
                return PropNavBlockerAction.SkipWallMounted;
            if (!MeetsNavBlockerThresholds(facts.SizeX, facts.SizeY, facts.SizeZ))
                return PropNavBlockerAction.SkipSize;
            if (OverlapsAnyClearance(in facts.GrownFootprint, facts.Clearances))
                return PropNavBlockerAction.SkipClearance;
            return PropNavBlockerAction.AddBlocker;
        }

        /// <summary>
        ///     True when a candidate is already inside the hole of a larger marked prop. Such a cushion or
        ///     tabletop item adds no walkable-space information and would only spend another collider.
        /// </summary>
        public static bool IsInsideAnyMarked(
            in PropBlockerRect footprint, PropBlockerRect[] marked)
        {
            if (marked == null) return false;

            for (var i = 0; i < marked.Length; i++)
                if (marked[i].Contains(in footprint))
                    return true;

            return false;
        }

        /// <summary>The XZ footprint is an AREA; the height is a single dimension.</summary>
        public static bool MeetsNavBlockerThresholds(float sizeX, float sizeY, float sizeZ) =>
            Math.Abs(sizeX) * Math.Abs(sizeZ) >= BlockerMinFootprintSqm
            && Math.Abs(sizeY) >= BlockerMinHeightMeters;

        /// <summary>
        ///     The size the bake actually rasterises: the thinnest axis (x when x&lt;=y &amp;&amp; x&lt;=z, else z
        ///     when z&lt;=y, else y) is widened to <see cref="NavMeshBlockerMinThicknessMeters" /> when thinner.
        ///     Ties follow Recast's source order exactly, because the clearance test must agree with the bake.
        /// </summary>
        public static void BakedSize(float sx, float sy, float sz, out float bx, out float by, out float bz)
        {
            var x = Math.Abs(sx);
            var y = Math.Abs(sy);
            var z = Math.Abs(sz);
            bx = x;
            by = y;
            bz = z;

            if (x <= y && x <= z)
                bx = Math.Max(x, NavMeshBlockerMinThicknessMeters);
            else if (z <= y)
                bz = Math.Max(z, NavMeshBlockerMinThicknessMeters);
            else
                by = Math.Max(y, NavMeshBlockerMinThicknessMeters);
        }

        public static bool OverlapsAnyClearance(
            in PropBlockerRect grownFootprint, PropBlockerRect[] clearances)
        {
            if (clearances == null) return false;

            for (var i = 0; i < clearances.Length; i++)
                if (grownFootprint.Overlaps(in clearances[i]))
                    return true;

            return false;
        }
    }
}
