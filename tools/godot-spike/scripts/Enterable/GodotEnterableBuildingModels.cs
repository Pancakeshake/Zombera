// GodotEnterableBuildingModels.cs — Milestone G31 data models for seamless enterable
// streamed buildings (doors, windows, barricading, lockpicking, on-demand roof cutaway & self-test).

using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct ResolvedKitBounds(Vector3 Origin, float WidthM, float DepthM, float YawRad);

    public readonly record struct WallCollisionSegment(
        float Ax, float Az, float Bx, float Bz, float HalfThickness, bool IsDoorwayOpen)
    {
        public int? ExteriorBuildingIndex { get; init; }
    }

    public readonly record struct SightBlockerSegment(Vector2 A, Vector2 B, bool IsWindow);

    public enum EnterableDoorState : byte { Closed = 0, Open = 1, Locked = 2, Barricaded = 3, Broken = 4 }
    public enum EnterableWindowState : byte { Intact = 0, Open = 1, Smashed = 2, Barricaded = 3 }

    public sealed class EnterableDoorRecord
    {
        public const int MaxPlanks = 4;
        public const float HpPerPlank = 65f;

        internal bool VehicleOpening;
        public int DoorIndex;
        public string Label = "Front Door";
        public HouseDoorLeafAsset AuthoredLeaf;
        public Vector3 LocalPos;
        public Vector3 WorldPos;
        public float LocalYawRad;
        public float WidthM = 1.05f;
        public float HeightM = 2.15f;
        public EnterableDoorState State = EnterableDoorState.Closed;
        public int PlankCount;
        public float Hp = 100f;
        public float LockpickProgress;
        public float CurrentAngleRad;
        public float TargetAngleRad;

        public bool BlocksMovement => State is EnterableDoorState.Closed or EnterableDoorState.Locked or EnterableDoorState.Barricaded;
        public bool BlocksZombies => State is EnterableDoorState.Locked or EnterableDoorState.Barricaded;
    }

    public sealed class EnterableWindowRecord
    {
        public const int MaxPlanks = 4;
        public const float HpPerPlank = 55f;

        public int WindowIndex;
        public Vector3 LocalPos;
        public Vector3 WorldPos;
        public float LocalYawRad;
        public float WidthM = 1.35f;
        public float HeightM = 1.15f;
        public float SillY = 0.95f;
        public EnterableWindowState State = EnterableWindowState.Intact;
        public int PlankCount;
        public float Hp = 50f;
        public bool GlassShardDanger;

        public bool Operable = true;
        internal bool HasExteriorLanding = true;
        public bool UsesDecayShopVisuals;
        public bool CanClimbThrough => Operable && HasExteriorLanding && State is (EnterableWindowState.Open or EnterableWindowState.Smashed);
    }

    public sealed class EnterableBuildingProxy
    {
        public int BuildingIndex = -1;
        public int StoreyLevel;
        public string BuildingUse = "";
        public Vector3 Origin;
        public float YawRad;
        public float WidthM;
        public float DepthM;
        public float HeightM;
        public bool RoofCutawayActive;
        public float CutawayBlend;
        public bool InteriorLootSeeded;
        public bool OwnedByPlayer;
        internal AuthoredBuildingPerimeter Perimeter;
        public readonly List<EnterableDoorRecord> Doors = new(2);
        public readonly List<EnterableWindowRecord> Windows = new(6);

        public Vector3 LocalToWorld(Vector3 localPos)
        {
            var rot = Basis.FromEuler(new Vector3(0f, YawRad, 0f));
            return Origin + rot * localPos;
        }

        public Vector3 WorldToLocal(Vector3 worldPos)
        {
            var invRot = Basis.FromEuler(new Vector3(0f, -YawRad, 0f));
            return invRot * (worldPos - Origin);
        }

        public bool ContainsXZ(Vector2 worldXZ, float marginM)
        {
            if (Perimeter != null) return Perimeter.Contains(worldXZ, marginM);
            var local = WorldToLocal(new Vector3(worldXZ.X, Origin.Y, worldXZ.Y));
            return MathF.Abs(local.X) <= WidthM * 0.5f + marginM
                && MathF.Abs(local.Z) <= DepthM * 0.5f + marginM;
        }

        public bool IsNearOpenDoorXZ(Vector2 worldXZ, float radiusM)
        {
            var rSq = radiusM * radiusM;
            for (var i = 0; i < Doors.Count; i++)
            {
                var d = Doors[i];
                if (d.BlocksMovement) continue;
                var dx = d.WorldPos.X - worldXZ.X; var dz = d.WorldPos.Z - worldXZ.Y;
                if (dx * dx + dz * dz <= rSq) return true;
            }
            return false;
        }
    }

    internal static class BuildingWallSegmentBuilder
    {
        public readonly record struct LocalWallLine(float Ax, float Az, float Bx, float Bz);

        public const float ExteriorWallHalfThickM = 0.14f;
        public const float InteriorWallHalfThickM = 0.09f;
        public const float ExteriorDoorwayWidthM = 1.25f;
        public const float InteriorDoorwayWidthM = 1.15f;

        public static bool ContainsBuildingXZ(WorldSimBuildingMeta b, Vector2 worldXZ, float marginM)
        {
            var dx = worldXZ.X - b.X; var dz = worldXZ.Y - b.Z;
            var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
            var lx = c * dx - s * dz;
            var lz = s * dx + c * dz;
            var hw = Math.Clamp(b.Width, 4.5f, 24f) * 0.5f + marginM;
            var hd = Math.Clamp(b.Depth, 4.5f, 24f) * 0.5f + marginM;
            return MathF.Abs(lx) <= hw && MathF.Abs(lz) <= hd;
        }

        public static void AppendExteriorWallsForBuilding(
            WorldSimBuildingMeta b, EnterableBuildingProxy proxy, List<WallCollisionSegment> dst)
        {
            if (b == null || dst == null) return;
            if (proxy?.Perimeter != null) { proxy.Perimeter.AppendWalls(proxy, dst); return; }
            var bx = proxy != null ? proxy.Origin.X : b.X;
            var bz = proxy != null ? proxy.Origin.Z : b.Z;
            var yaw = proxy != null ? proxy.YawRad : b.YawRad;
            var w = Math.Clamp(proxy != null ? proxy.WidthM : b.Width, 4.5f, 24f);
            var d = Math.Clamp(proxy != null ? proxy.DepthM : b.Depth, 4.5f, 24f);
            var hasBackDoor = d >= 7.5f;
            var frontOpen = false;
            var backOpen = false;
            if (proxy != null && proxy.Doors.Count > 0)
            {
                frontOpen = IsDoorStatePassable(proxy.Doors[0].State);
                if (proxy.Doors.Count > 1) backOpen = IsDoorStatePassable(proxy.Doors[1].State);
            }
            AppendBuildingExteriorWalls(bx, bz, yaw, w, d, frontOpen, hasBackDoor, backOpen, dst);
        }

        private static WeakReference<Node> _cachedPlinthRoot;
        private static WeakReference<MultiMeshInstance3D> _cachedPlinthMmi;
        private static MethodInfo _tryGetKitBoundsMethod;
        private static Type _probedWorldBuilderType;

        public static bool TryResolveKitBounds(
            Node sceneRoot, IGodotWorldBuilder worldBuilder, int bIdx, WorldSimBuildingMeta b, out ResolvedKitBounds bounds)
        {
            bounds = default;
            if (b == null || worldBuilder == null || worldBuilder.LoadedKitCount <= 0) return false;
            if (TryResolveViaWorldBuilderMethod(worldBuilder, bIdx, out bounds)) return true;
            var mm = FindCachedPlinthMultiMesh(sceneRoot);
            if (mm == null || mm.InstanceCount <= 0) return false;
            int bestIdx = -1; float bestD2 = 3.25f * 3.25f;
            for (var i = 0; i < mm.InstanceCount; i++)
            {
                var o = mm.GetInstanceTransform(i).Origin;
                float dx = o.X - b.X, dz = o.Z - b.Z, d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            if (bestIdx < 0) return false;
            var xf = mm.GetInstanceTransform(bestIdx);
            bounds = new ResolvedKitBounds(
                new Vector3(xf.Origin.X, xf.Origin.Y + 0.41f, xf.Origin.Z),
                Math.Clamp(xf.Basis.X.Length() / 0.98f, 4.5f, 24f),
                Math.Clamp(xf.Basis.Z.Length() / 0.98f, 4.5f, 24f),
                MathF.Atan2(xf.Basis.Z.X, xf.Basis.Z.Z));
            return true;
        }

        private static bool TryResolveViaWorldBuilderMethod(IGodotWorldBuilder wb, int bIdx, out ResolvedKitBounds bounds)
        {
            bounds = default;
            if (wb is ZomberaSceneBuilder city && city.BuildingKits?.TryGetEntryBounds(bIdx,out bounds) == true) return true;
            var t = wb.GetType();
            if (_probedWorldBuilderType != t) { _probedWorldBuilderType = t; _tryGetKitBoundsMethod = t.GetMethod("TryGetKitBuildingBounds", BindingFlags.Public | BindingFlags.Instance); }
            if (_tryGetKitBoundsMethod == null || _tryGetKitBoundsMethod.GetParameters().Length != 5) return false;
            var args = new object[] { bIdx, Vector3.Zero, 0f, 0f, 0f };
            if (!Equals(_tryGetKitBoundsMethod.Invoke(wb, args), true)) return false;
            bounds = new ResolvedKitBounds((Vector3)args[1], (float)args[2], (float)args[3], (float)args[4]);
            return true;
        }

        private static MultiMesh FindCachedPlinthMultiMesh(Node root)
        {
            if (root == null) return null;
            if (_cachedPlinthRoot?.TryGetTarget(out var prev) == true && ReferenceEquals(prev, root)
                && _cachedPlinthMmi?.TryGetTarget(out var cached) == true && GodotObject.IsInstanceValid(cached))
                return cached.Multimesh;
            var mmi = root.GetNodeOrNull<MultiMeshInstance3D>("KitBuildings/Plinths") ?? FindPlinthNodeRecursive(root);
            if (mmi == null) return null;
            _cachedPlinthRoot = new WeakReference<Node>(root); _cachedPlinthMmi = new WeakReference<MultiMeshInstance3D>(mmi);
            return mmi.Multimesh;
        }

        private static MultiMeshInstance3D FindPlinthNodeRecursive(Node n)
        {
            if (n is MultiMeshInstance3D mmi && mmi.Name.ToString() == "Plinths") return mmi;
            for (var i = 0; i < n.GetChildCount(); i++) { var hit = FindPlinthNodeRecursive(n.GetChild(i)); if (hit != null) return hit; }
            return null;
        }

        public static bool IsDoorStatePassable(EnterableDoorState state) =>
            state is EnterableDoorState.Open or EnterableDoorState.Broken;

        public static void AppendBuildingExteriorWalls(
            float bx, float bz, float yawRad, float widthM, float depthM,
            bool frontDoorOpen, bool hasBackDoor, bool backDoorOpen, List<WallCollisionSegment> dst)
        {
            if (dst == null) return;
            var c = MathF.Cos(yawRad); var s = MathF.Sin(yawRad);
            var hw = MathF.Max(2.25f, widthM * 0.5f);
            var hd = MathF.Max(2.25f, depthM * 0.5f);

            AddLocalSeg(bx, bz, c, s, -hw, -hd, -hw, hd, ExteriorWallHalfThickM, false, dst);
            AddLocalSeg(bx, bz, c, s, hw, -hd, hw, hd, ExteriorWallHalfThickM, false, dst);
            AppendSplitWallSegment(bx, bz, c, s, -hw, -hd, hw, -hd, 0.5f, ExteriorDoorwayWidthM, ExteriorWallHalfThickM, frontDoorOpen, dst);
            if (hasBackDoor)
                AppendSplitWallSegment(bx, bz, c, s, -hw, hd, hw, hd, 0.5f, ExteriorDoorwayWidthM, ExteriorWallHalfThickM, backDoorOpen, dst);
            else
                AddLocalSeg(bx, bz, c, s, -hw, hd, hw, hd, ExteriorWallHalfThickM, false, dst);
        }

        public static void AppendInteriorPartitionWallSegments(
            float bx, float bz, float yawRad, IReadOnlyList<LocalWallLine> lines, List<WallCollisionSegment> dst,
            IReadOnlyList<bool> doorOpenStates = null)
        {
            if (lines == null || dst == null || lines.Count == 0) return;
            var c = MathF.Cos(yawRad); var s = MathF.Sin(yawRad);
            for (var i = 0; i < lines.Count; i++)
            {
                var ln = lines[i];
                var isOpen = doorOpenStates != null && i < doorOpenStates.Count && doorOpenStates[i];
                AppendSplitWallSegment(bx, bz, c, s, ln.Ax, ln.Az, ln.Bx, ln.Bz, 0.5f, InteriorDoorwayWidthM, InteriorWallHalfThickM, isOpen, dst);
            }
        }

        public static void FitLayoutRoomsToFootprint(
            IndoorLayoutDef layout, float w, float d,
            out float rawMinX, out float rawMinZ, out float scaleX, out float scaleZ)
        {
            rawMinX = float.MaxValue; rawMinZ = float.MaxValue;
            var rawMaxX = float.MinValue; var rawMaxZ = float.MinValue;
            for (var li = 0; li < layout.Levels.Count; li++)
                for (var ri = 0; ri < layout.Levels[li].Rooms.Count; ri++)
                {
                    var rm = layout.Levels[li].Rooms[ri];
                    if (rm.MinX < rawMinX) rawMinX = rm.MinX; if (rm.MaxX > rawMaxX) rawMaxX = rm.MaxX;
                    if (rm.MinZ < rawMinZ) rawMinZ = rm.MinZ; if (rm.MaxZ > rawMaxZ) rawMaxZ = rm.MaxZ;
                }
            if (rawMinX > rawMaxX) { rawMinX = 0f; rawMinZ = 0f; scaleX = 1f; scaleZ = 1f; return; }
            var spanX = MathF.Max(1f, rawMaxX - rawMinX);
            var spanZ = MathF.Max(1f, rawMaxZ - rawMinZ);
            scaleX = MathF.Max(0.4f, w - 0.48f) / spanX;
            scaleZ = MathF.Max(0.4f, d - 0.48f) / spanZ;
        }

        public static void PopulateFloor0Rooms(
            IndoorLayoutDef layout, string blueprintId, float w, float d,
            bool preserveRawLayout, List<InteriorRectXZ> outRooms, out Vector2 centerXZ)
        {
            outRooms.Clear();
            if (layout != null && layout.Levels.Count > 0 && layout.Levels[0].Rooms.Count > 0)
            {
                var rooms = layout.Levels[0].Rooms;
                if (preserveRawLayout)
                {
                    centerXZ = new Vector2(layout.CenterX, layout.CenterZ);
                    for (var i = 0; i < rooms.Count; i++)
                        outRooms.Add(new InteriorRectXZ(rooms[i].MinX, rooms[i].MinZ, rooms[i].MaxX - rooms[i].MinX, rooms[i].MaxZ - rooms[i].MinZ));
                    return;
                }
                FitLayoutRoomsToFootprint(layout, w, d, out var minX, out var minZ, out var sx, out var sz);
                centerXZ = new Vector2(w * 0.5f, d * 0.5f);
                for (var i = 0; i < rooms.Count; i++)
                {
                    var rm = rooms[i];
                    outRooms.Add(new InteriorRectXZ(
                        0.24f + (rm.MinX - minX) * sx, 0.24f + (rm.MinZ - minZ) * sz,
                        (rm.MaxX - rm.MinX) * sx, (rm.MaxZ - rm.MinZ) * sz));
                }
                return;
            }
            centerXZ = new Vector2(w * 0.5f, d * 0.5f);
            AppendCanonicalFloor0Rooms(blueprintId, w, d, outRooms);
        }

        public static void PopulateCanonicalRoomRects(
            string blueprintId, float w, float d, Dictionary<string, InteriorRectXZ[]> dst)
        {
            var hw = w * 0.5f; var hd = d * 0.5f;
            if (blueprintId == "corner-shop")
            {
                dst["l0_shop_floor"] = new[] { new InteriorRectXZ(0.24f, 0.24f, w - 0.48f, d * 0.64f) };
                dst["l0_back_office"] = new[] { new InteriorRectXZ(0.24f, d * 0.68f, hw - 0.34f, d * 0.28f) };
                dst["l0_storage"] = new[] { new InteriorRectXZ(hw + 0.10f, d * 0.68f, hw - 0.34f, d * 0.28f) };
                return;
            }
            if (blueprintId == "clinic")
            {
                dst["l0_waiting"] = new[] { new InteriorRectXZ(0.24f, 0.24f, hw - 0.34f, hd - 0.34f) };
                dst["l0_exam_1"] = new[] { new InteriorRectXZ(hw + 0.10f, 0.24f, hw - 0.34f, hd - 0.34f) };
                dst["l0_consult"] = new[] { new InteriorRectXZ(0.24f, hd + 0.10f, hw - 0.34f, hd - 0.34f) };
                dst["l0_ward"] = new[] { new InteriorRectXZ(hw + 0.10f, hd + 0.10f, hw - 0.34f, hd - 0.34f) };
                return;
            }
            dst["l0_living"] = new[] { new InteriorRectXZ(0.24f, 0.24f, hw - 0.34f, hd - 0.34f) };
            dst["l0_kitchen"] = new[] { new InteriorRectXZ(hw + 0.10f, 0.24f, hw - 0.34f, hd - 0.34f) };
            dst["l0_dining"] = new[] { new InteriorRectXZ(0.24f, hd + 0.10f, hw - 0.34f, hd - 0.34f) };
            dst["l1_bedroom_master"] = new[] { new InteriorRectXZ(0.24f, 0.24f, hw - 0.34f, hd - 0.34f) };
            dst["l1_bedroom_guest"] = new[] { new InteriorRectXZ(hw + 0.10f, 0.24f, hw - 0.34f, hd - 0.34f) };
            dst["l1_bathroom"] = new[] { new InteriorRectXZ(0.24f, hd + 0.10f, hw * 0.65f, hd * 0.65f) };
        }

        private static void AppendCanonicalFloor0Rooms(string blueprintId, float w, float d, List<InteriorRectXZ> dst)
        {
            var hw = w * 0.5f; var hd = d * 0.5f;
            if (blueprintId == "corner-shop")
            {
                dst.Add(new InteriorRectXZ(0.24f, 0.24f, w - 0.48f, d * 0.64f));
                dst.Add(new InteriorRectXZ(0.24f, d * 0.68f, hw - 0.34f, d * 0.28f));
                dst.Add(new InteriorRectXZ(hw + 0.10f, d * 0.68f, hw - 0.34f, d * 0.28f));
                return;
            }
            if (blueprintId == "clinic")
            {
                dst.Add(new InteriorRectXZ(0.24f, 0.24f, hw - 0.34f, hd - 0.34f));
                dst.Add(new InteriorRectXZ(hw + 0.10f, 0.24f, hw - 0.34f, hd - 0.34f));
                dst.Add(new InteriorRectXZ(0.24f, hd + 0.10f, hw - 0.34f, hd - 0.34f));
                dst.Add(new InteriorRectXZ(hw + 0.10f, hd + 0.10f, hw - 0.34f, hd - 0.34f));
                return;
            }
            dst.Add(new InteriorRectXZ(0.24f, 0.24f, hw - 0.34f, hd - 0.34f));
            dst.Add(new InteriorRectXZ(hw + 0.10f, 0.24f, hw - 0.34f, hd - 0.34f));
            dst.Add(new InteriorRectXZ(0.24f, hd + 0.10f, hw - 0.34f, hd - 0.34f));
        }

        public static void ExtractSharedInteriorPartitions(
            IReadOnlyList<InteriorRectXZ> floor0Rooms, Vector2 centerXZ, float w, float d, List<LocalWallLine> outLines)
        {
            outLines.Clear();
            if (floor0Rooms == null || floor0Rooms.Count < 2) return;
            var hw = MathF.Max(2.25f, w * 0.5f);
            var hd = MathF.Max(2.25f, d * 0.5f);
            for (var i = 0; i < floor0Rooms.Count; i++)
            {
                ToLocalBounds(floor0Rooms[i], centerXZ, out var ax0, out var ax1, out var az0, out var az1);
                for (var j = i + 1; j < floor0Rooms.Count; j++)
                {
                    ToLocalBounds(floor0Rooms[j], centerXZ, out var bx0, out var bx1, out var bz0, out var bz1);
                    TryAddSharedEdge(ax0, ax1, az0, az1, bx0, bx1, bz0, bz1, hw, hd, outLines);
                }
            }
        }

        private static void ToLocalBounds(
            InteriorRectXZ r, Vector2 centerXZ, out float x0, out float x1, out float z0, out float z1)
        {
            x0 = r.XMin - centerXZ.X; x1 = r.XMax - centerXZ.X;
            z0 = -(r.ZMax - centerXZ.Y); z1 = -(r.ZMin - centerXZ.Y);
        }

        private static void TryAddSharedEdge(
            float ax0, float ax1, float az0, float az1,
            float bx0, float bx1, float bz0, float bz1,
            float hw, float hd, List<LocalWallLine> dst)
        {
            if (TryMatchCoord(ax1, bx0, out var vx) || TryMatchCoord(bx1, ax0, out vx))
            {
                var ov0 = MathF.Max(MathF.Max(az0, bz0), -hd + 0.16f);
                var ov1 = MathF.Min(MathF.Min(az1, bz1), hd - 0.16f);
                if (ov1 - ov0 >= 1.25f && MathF.Abs(vx) < hw - 0.35f)
                    AddUniqueLine(new LocalWallLine(vx, ov0, vx, ov1), dst);
            }
            if (TryMatchCoord(az1, bz0, out var hz) || TryMatchCoord(bz1, az0, out hz))
            {
                var ov0 = MathF.Max(MathF.Max(ax0, bx0), -hw + 0.16f);
                var ov1 = MathF.Min(MathF.Min(ax1, bx1), hw - 0.16f);
                if (ov1 - ov0 >= 1.25f && MathF.Abs(hz) < hd - 0.35f)
                    AddUniqueLine(new LocalWallLine(ov0, hz, ov1, hz), dst);
            }
        }

        private static bool TryMatchCoord(float a, float b, out float mid)
        {
            mid = 0.5f * (a + b);
            return MathF.Abs(a - b) <= 0.42f;
        }

        private static void AddUniqueLine(LocalWallLine ln, List<LocalWallLine> dst)
        {
            for (var i = 0; i < dst.Count; i++)
            {
                var e = dst[i];
                if (MathF.Abs(e.Ax - ln.Ax) < 0.22f && MathF.Abs(e.Az - ln.Az) < 0.22f
                    && MathF.Abs(e.Bx - ln.Bx) < 0.22f && MathF.Abs(e.Bz - ln.Bz) < 0.22f)
                    return;
            }
            dst.Add(ln);
        }

        public static void AppendSplitWallSegment(
            float bx, float bz, float c, float s,
            float ax, float az, float bxL, float bzL,
            float doorPos01, float doorWidthM, float halfThick, bool doorOpen,
            List<WallCollisionSegment> dst)
        {
            if (dst == null) return;
            var dx = bxL - ax; var dz = bzL - az;
            var len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.25f) return;

            var effDoor = MathF.Min(doorWidthM, MathF.Max(0.92f, len - 0.14f));
            if (len <= effDoor + 0.08f)
            {
                AddLocalSeg(bx, bz, c, s, ax, az, bxL, bzL, halfThick, doorOpen, dst);
                return;
            }

            var halfGap = effDoor * 0.5f;
            var jambMargin = MathF.Min(0.22f, (len - effDoor) * 0.5f);
            var center = Math.Clamp(len * doorPos01, halfGap + jambMargin, len - halfGap - jambMargin);
            var t0 = (center - halfGap) / len;
            var t1 = (center + halfGap) / len;
            var g0x = ax + dx * t0; var g0z = az + dz * t0;
            var g1x = ax + dx * t1; var g1z = az + dz * t1;

            AddLocalSeg(bx, bz, c, s, ax, az, g0x, g0z, halfThick, false, dst);
            AddLocalSeg(bx, bz, c, s, g0x, g0z, g1x, g1z, halfThick, doorOpen, dst);
            AddLocalSeg(bx, bz, c, s, g1x, g1z, bxL, bzL, halfThick, false, dst);
        }

        private static void AddLocalSeg(
            float bx, float bz, float c, float s,
            float ax, float az, float bxL, float bzL,
            float halfThick, bool isDoorOpen, List<WallCollisionSegment> dst)
        {
            var wax = bx + c * ax + s * az;
            var waz = bz - s * ax + c * az;
            var wbx = bx + c * bxL + s * bzL;
            var wbz = bz - s * bxL + c * bzL;
            dst.Add(new WallCollisionSegment(wax, waz, wbx, wbz, halfThick, isDoorOpen));
        }
    }

    public sealed class EnterableBuildingSnapshot
    {
        public EnterableDoorState[] DoorStates = Array.Empty<EnterableDoorState>();
        public int[] DoorPlanks = Array.Empty<int>();
        public float[] DoorHp = Array.Empty<float>();
        public EnterableWindowState[] WindowStates = Array.Empty<EnterableWindowState>();
        public int[] WindowPlanks = Array.Empty<int>();
        public bool[] WindowGlassDanger = Array.Empty<bool>();
        public bool InteriorLootSeeded;
    }

    public sealed record EnterableBuildingsSelfTestResult(
        bool Ok, int Buildings, bool CutawayOk, bool DoorStatesOk,
        bool BarricadeOk, bool WindowSmashOk, bool EvictOk,
        bool PlanksOk = true, bool ShardBurstOk = true,
        bool WallBlockOk = true, bool DoorPassOk = true,
        bool RoomFogOk = true, bool WalkwayClearOk = true,
        bool DoorOpeningClearOk = true, bool InteriorFloorElevationOk = true,
        bool InteriorSpawnOk = true, bool DoorwayGapOk = true, bool SightWindowSealOk = true)
    {
        public string FormatSmokeLine() =>
            $"[EnterableBldgs] SelfTest={(Ok ? "PASS" : "FAIL")} Buildings={Buildings} " +
            $"CutawayOk={CutawayOk} DoorStatesOk={DoorStatesOk} BarricadeOk={BarricadeOk} " +
            $"WindowSmashOk={WindowSmashOk} EvictOk={EvictOk} PlanksOk={PlanksOk} ShardBurstOk={ShardBurstOk} " +
            $"WallBlockOk={WallBlockOk} DoorPassOk={DoorPassOk} RoomFogOk={RoomFogOk} WalkwayClearOk={WalkwayClearOk} " +
            $"DoorOpeningClearOk={DoorOpeningClearOk} InteriorFloorElevationOk={InteriorFloorElevationOk} " +
            $"InteriorSpawnOk={InteriorSpawnOk} DoorwayGapOk={DoorwayGapOk} SightWindowSealOk={SightWindowSealOk}";
    }
}
