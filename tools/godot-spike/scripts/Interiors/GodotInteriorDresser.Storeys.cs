// Selects the floor shown by the dresser and protects the walking floor during camera inspection.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private KitGroundFloor _selectedKit;
        private KitUpperFloor _selectedUpper;
        private EnterableBuildingProxy _selectedUpperProxy;
        private KitFloorPlan _selectedPlan;
        private int _requestedAtRender, _walkedBuilding = -1, _walkedLevel;
        private int _snapshotBuilding = -1, _snapshotLevel;
        private float _walkedDeck;
        private readonly List<CutawayRoomInfo> _walkedRooms = new(32);
        private readonly List<WallCollisionSegment> _walkedWalls = new(96);
        private readonly List<SightBlockerSegment> _walkedSight = new(96);
        private readonly List<Rect2> _stairClearances = new(8);
        private readonly List<Rect2> _upperSlabs = new(24);
        public int ActiveStoreyIndex => _selectedUpper?.Level ?? 0;
        public int AvailableStoreyCount => ActiveCutawayBuildingIndex < 0 ? 0 : 1 + (_selectedKit?.UpperFloors?.Length ?? 0);
        internal float ActiveDeckWorldY => _activeGroundOrigin.Y + _activeFloorDeckRelY;
        private bool IsInspectingOtherStorey => ActiveStoreyIndex != (_walkedBuilding == ActiveCutawayBuildingIndex ? _walkedLevel : 0);

        public void SetWalkedStorey(int buildingIndex, int level)
        {
            bool inspected = IsInspectingOtherStorey;
            _walkedBuilding = buildingIndex;
            _walkedLevel = Math.Max(0, level);
            if (_walkedLevel == 0 || buildingIndex < 0) _host?.EnterableBuildings?.WalkStoreyProxy(null);
            else if (_selectedUpper?.Level == _walkedLevel && ActiveCutawayBuildingIndex == buildingIndex)
                _host?.EnterableBuildings?.WalkStoreyProxy(_selectedUpperProxy);
            if (buildingIndex < 0)
            {
                if (ActiveCutawayBuildingIndex >= 0 && ActiveStoreyIndex != 0) SwitchStorey(0);
                return;
            }
            if (buildingIndex != ActiveCutawayBuildingIndex) return;
            if (ActiveStoreyIndex != _walkedLevel) SwitchStorey(_walkedLevel);
            else if (inspected)
            {
                RecomputeActiveRoomVisibility(_host?.LastFrame);
                SyncRoomFogShrouds();
                RefreshVisiblePropsAndOccupantsOnly();
            }
        }

        public bool InspectStorey(int level)
        {
            if (ActiveCutawayBuildingIndex < 0 || _selectedKit == null) return false;
            var target = _selectedKit.GetUpperFloor(level)?.Level ?? 0;
            if (target == ActiveStoreyIndex) return false;
            RememberWalkingFloor();
            SwitchStorey(target);
            return true;
        }

        private void RememberWalkingFloor()
        {
            if (!HasActiveCutawayFrame || IsInspectingOtherStorey) return;
            _snapshotBuilding = ActiveCutawayBuildingIndex;
            _snapshotLevel = ActiveStoreyIndex;
            _walkedDeck = ActiveDeckWorldY + 0.018f;
            _walkedRooms.Clear();
            _walkedRooms.AddRange(_activeRooms);
            _walkedWalls.Clear();
            EnterableBuildingProxy proxy = null;
            _host?.EnterableBuildings?.TryGetActiveProxy(ActiveCutawayBuildingIndex, out proxy);
            AppendActiveBuildingWallSegments(proxy, _walkedWalls);
            _walkedSight.Clear();
            CollectSightBlockers(_walkedSight);
        }

        private bool HasWalkedSnapshot => _snapshotBuilding == ActiveCutawayBuildingIndex
            && _snapshotLevel == (_walkedBuilding == ActiveCutawayBuildingIndex ? _walkedLevel : 0);

        private int WalkedRoomAt(float x, float z)
        {
            if (!HasWalkedSnapshot) return -1;
            WorldToActiveLocalXZ(x, z, out var lx, out var lz);
            foreach (var room in _walkedRooms) if (room.Contains(lx, lz, 0.12f)) return room.Index;
            return -1;
        }

        private void SwitchStorey(int level)
        {
            int building = ActiveCutawayBuildingIndex;
            _forcedMaxFloor = level;
            SendWorldRoofCutaway(building, level);
            var cut = FindCutawayMeshNodeForBuilding(building);
            RenderActiveBuildingCutaway(building, cut);
            if (_pinnedExternalBuildingIdx == building && cut != null) _lastExternalCutId = cut.GetInstanceId();
            _host?.EnterableBuildings?.InvalidateSightBlockers();
        }

        private void PrepareStorey(int building, MeshInstance3D cut)
        {
            _requestedAtRender = _forcedMaxFloor;
            _selectedKit = ResolveAuthoredFloor(building, cut);
            _selectedUpper = _selectedKit?.GetUpperFloor(_forcedMaxFloor);
            _selectedPlan = (KitFloorPlan)_selectedUpper ?? _selectedKit;
            var entries = _host?.EnterableBuildings;
            _selectedUpperProxy = cut != null ? entries?.UpperProxy(building, _selectedUpper, cut.GlobalTransform) : null;
            entries?.ShowStoreyProxy(_selectedUpperProxy);
            if (_walkedBuilding == building && _walkedLevel == ActiveStoreyIndex) entries?.WalkStoreyProxy(_selectedUpperProxy);
            _stairClearances.Clear();
            _upperSlabs.Clear();
            var cache = GetOrCreateCutCache(building);
            if (cache.Storey == ActiveStoreyIndex) return;
            _cutCache[building] = new BuildingCutCache { Storey = ActiveStoreyIndex };
            _cachedDoorScanCutId = _cachedFloorScanCutId = 0;
        }

        private static Rect2 TransformStoreyRect(float[] rect, Transform3D transform)
        {
            var a = transform * new Vector3(rect[0], 0, rect[1]);
            var b = transform * new Vector3(rect[2], 0, rect[3]);
            return new Rect2(new Vector2(MathF.Min(a.X, b.X), MathF.Min(a.Z, b.Z)),
                new Vector2(MathF.Abs(b.X - a.X), MathF.Abs(b.Z - a.Z)));
        }

        private void ReserveStoreyStairs(Transform3D transform)
        {
            foreach (var stair in _selectedKit.Stairs ?? Array.Empty<KitStair>())
            {
                bool lower = stair.FromLevel == ActiveStoreyIndex;
                if (!lower && stair.ToLevel != ActiveStoreyIndex) continue;
                if (stair.Rect is { Length: 4 })
                {
                    var flight = TransformStoreyRect(stair.Rect, transform);
                    _stairClearances.Add(flight);
                }
                var landing = lower ? stair.BottomLanding : stair.TopLanding;
                if (landing is not { Length: 4 }) continue;
                var rect = TransformStoreyRect(landing, transform);
                _stairClearances.Add(rect);
                _authoredEntrances.Add(rect.GetCenter());
            }
        }

        private float ReadUpperDeck(MeshInstance3D cut, Vector3 origin, float yaw)
        {
            _kitFloorTris.Clear();
            var inv = Basis.FromEuler(new Vector3(0f, -yaw, 0f));
            var transform = new Transform3D(inv, inv * -origin) * cut.GlobalTransform;
            Rect2 bounds = default;
            foreach (var source in _selectedUpper.FloorRects ?? Array.Empty<float[]>())
            {
                if (source is not { Length: 4 }) continue;
                var rect = TransformStoreyRect(source, transform);
                bounds = _upperSlabs.Count == 0 ? rect : bounds.Merge(rect);
                _upperSlabs.Add(rect);
                var a = rect.Position;
                var b = new Vector2(rect.End.X, a.Y);
                var c = rect.End;
                var d = new Vector2(a.X, c.Y);
                _kitFloorTris.Add((a, b, c));
                _kitFloorTris.Add((a, c, d));
            }
            _hasKitBounds = _upperSlabs.Count > 0;
            _kitMinX = bounds.Position.X; _kitMaxX = bounds.End.X;
            _kitMinZ = bounds.Position.Y; _kitMaxZ = bounds.End.Y;
            return (transform * new Vector3(0f, _selectedUpper.BaseY, 0f)).Y;
        }

        private void EmitUpperFinish(ref int cursor, Basis rotation, Vector3 origin, Rect2 brush,
            float y, float thickness, Color color, GodotKitLibrary.Finish? finish)
        {
            if (!brush.HasArea()) return;
            foreach (var slab in _upperSlabs)
            {
                var piece = brush.Intersection(slab);
                if (!piece.HasArea()) continue;
                var center = piece.GetCenter();
                EmitSlab(ref cursor, rotation, origin, new(center.X, y, center.Y),
                    new(piece.Size.X, thickness, piece.Size.Y), color, finish);
            }
        }

        private bool RevealInspectedStorey()
        {
            bool changed = false;
            for (int i = 0; i < _activeRooms.Count; i++)
            {
                var room = _activeRooms[i];
                changed |= !room.IsVisible;
                room.IsVisible = true;
                _activeRooms[i] = room;
                _lastRoomVisibility[i] = true;
            }
            return changed;
        }
    }
}
