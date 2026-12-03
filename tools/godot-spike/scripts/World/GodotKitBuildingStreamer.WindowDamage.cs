// Stream authored broken and boarded windows around the camera and the player's active buildings.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float WindowRadius = 105f;
        private const float WindowRescan = 8f;
        private const int WindowNeighbourLimit = 24;
        private const int ShardVariants = 4;
        private const float SamplePaneWidth = 1.45f, SamplePaneHeight = 1.20f;

        private sealed class WindowPool
        {
            internal MultiMeshInstance3D Node;
            internal readonly List<Transform3D> Transforms = new(32);
        }

        private readonly List<(float Distance, int Record)> _windowNeighbours = new(96);
        private HashSet<int> _windowRecords = new(40), _previousWindowRecords = new(40);
        private readonly List<int> _windowPlayers = new(12);
        private readonly List<ActiveEntranceMask.Opening> _windowOpenings = new(128);
        private readonly Dictionary<(int Building, int Storey, int Window), int> _drawnWindows = new(128);
        private readonly Dictionary<(int Style, bool Cut), WindowPool> _windowPools = new();
        private readonly Dictionary<int, Mesh> _windowStyles = new();
        private IReadOnlyList<EnterableBuildingProxy> _maskProxies = Array.Empty<EnterableBuildingProxy>();
        private Vector2 _windowFocus;
        private long _windowRevision = -1;
        private int _windowMaskRevision;
        private bool _windowAgeDirty = true;
        private int _windowCutRecord = -1;
        private float _windowClip = 100000f;

        internal int StreamedWindowCount => _drawnWindows.Count;
        internal bool IsStreamedWindow(int sceneBuilding, int window) => IsStreamedWindow(sceneBuilding, 0, window);
        internal bool IsStreamedWindow(int sceneBuilding, int storey, int window) => _drawnWindows.ContainsKey((sceneBuilding, storey, window));

        private void InvalidateWindowDamage() => _windowAgeDirty = true;

        private void SetWindowCutaway(int record, float clip, bool cutting)
        {
            _windowCutRecord = cutting ? record : -1;
            _windowClip = clip;
            InvalidateWindowDamage();
        }

        private void StreamWindowDamage(Vector2 focus, bool force)
        {
            if (_scene?.Buildings == null) return;
            var system = _host?.EnterableBuildings;
            var players = system?.ActiveProxies ?? _maskProxies;
            long revision = system?.WindowStateRevision ?? 0;
            bool checkOnlyMovement = !force && !_windowAgeDirty && revision == _windowRevision && SameWindowPlayers(players);
            if (checkOnlyMovement && _windowFocus.DistanceSquaredTo(focus) < WindowRescan * WindowRescan) return;
            _windowAgeDirty = false;
            _windowRevision = revision;
            _windowFocus = focus;
            (_previousWindowRecords, _windowRecords) = (_windowRecords, _previousWindowRecords);
            _windowRecords.Clear();
            SelectWindowRecords(focus, players);
            if (checkOnlyMovement && _windowRecords.SetEquals(_previousWindowRecords)) return;
            _windowOpenings.Clear();
            _drawnWindows.Clear();
            foreach (var pool in _windowPools.Values) pool.Transforms.Clear();
            foreach (int record in _windowRecords) CollectRecordWindows(record, system);
            WriteWindowPools();
            _entrances.Sync(_maskProxies, _mat, _windowOpenings, ++_windowMaskRevision);
        }

        private bool SameWindowPlayers(IReadOnlyList<EnterableBuildingProxy> players)
        {
            if (_windowPlayers.Count != players.Count) return false;
            for (int i = 0; i < players.Count; i++)
                if (_windowPlayers[i] != players[i].BuildingIndex) return false;
            return true;
        }

        private void SelectWindowRecords(Vector2 focus, IReadOnlyList<EnterableBuildingProxy> players)
        {
            _windowPlayers.Clear();
            foreach (var p in players)
            {
                _windowPlayers.Add(p.BuildingIndex);
                if (p.StoreyLevel != 0 || p.Perimeter?.HasWindowAnchors != true) continue;
                int record = FindRecordCached(_scene, p.BuildingIndex);
                if (record >= 0 && DetailInRange(record, focus)) _windowRecords.Add(record);
            }
            if (_windowCutRecord >= 0 && _lib.GroundFloors.ContainsKey(_lib.Entries[_assign[_windowCutRecord].Kit].Name))
                _windowRecords.Add(_windowCutRecord);
            SelectWindowNeighbours(focus);
        }

        private void SelectWindowNeighbours(Vector2 focus)
        {
            _windowNeighbours.Clear();
            int x0 = Mathf.FloorToInt((focus.X - WindowRadius) / SpatialGridCellM);
            int x1 = Mathf.FloorToInt((focus.X + WindowRadius) / SpatialGridCellM);
            int z0 = Mathf.FloorToInt((focus.Y - WindowRadius) / SpatialGridCellM);
            int z1 = Mathf.FloorToInt((focus.Y + WindowRadius) / SpatialGridCellM);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    if (_bldgGrid.TryGetValue(GridKey(x, z), out var bucket)) CollectWindowNeighbours(bucket, focus);
            _windowNeighbours.Sort();
            int count = Math.Min(WindowNeighbourLimit, _windowNeighbours.Count);
            for (int i = 0; i < count; i++) _windowRecords.Add(_windowNeighbours[i].Record);
        }

        private void CollectWindowNeighbours(List<int> bucket, Vector2 focus)
        {
            foreach (int record in bucket)
            {
                int kit = _assign[record].Kit;
                if (kit < 0 || _windowRecords.Contains(record) || _proxyExcluded.Contains(record) ||
                    !_lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var floor)) continue;
                if (floor.Windows is not {Length: > 0} && floor.UpperFloors is not {Length: > 0}) continue;
                float distance = RecordCenter(record).DistanceSquaredTo(focus);
                if (distance <= WindowRadius * WindowRadius) _windowNeighbours.Add((distance, record));
            }
        }

        private void CollectRecordWindows(int record, GodotEnterableBuildingSystem system)
        {
            int building = DecaySceneIndexForRecord(record);
            if (building < 0 || _proxyExcluded.Contains(record)) return;
            var floor = DecayFloor(record);
            FitEntryFoundation(record);
            var kit = KitTransform(record);
            bool legacyGround = system != null && system.TryGetActiveProxy(building, out var proxy) && proxy.Perimeter?.HasWindowAnchors != true;
            if (!legacyGround) CollectStoreyWindows(floor.Windows, kit, building, record, 0, system);
            foreach (var upper in floor.UpperFloors ?? Array.Empty<KitUpperFloor>())
                CollectStoreyWindows(upper.Windows, kit, building, record, upper.Level, system);
        }

        private void CollectStoreyWindows(KitEntrance[] panes, Transform3D kit, int building, int record, int storey,
            GodotEnterableBuildingSystem system)
        {
            if (panes == null) return;
            for (int i = 0; i < panes.Length; i++)
            {
                if (storey == 0 && IsDecayShopPane(building, i)) continue;
                int planks = 0;
                var state = EnterableWindowState.Intact;
                if (system?.TryGetRetainedWindow(building, storey, i, out state, out planks) != true &&
                    IsWeatheredRecordWindow(record, storey, i))
                    state = EnterableWindowState.Smashed;
                if (state == EnterableWindowState.Intact) continue;
                AddWindowOpening(panes[i], kit, building, record, storey, i, state, planks);
            }
        }

        private void AddWindowOpening(KitEntrance pane, Transform3D kit, int building, int record, int storey, int index,
            EnterableWindowState state, int planks)
        {
            var frame = kit * ShopWindowDamage.PaneFrame(pane);
            var normal = frame.Basis.X.Cross(frame.Basis.Y).Normalized();
            _windowOpenings.Add(new(frame.Origin, Mathf.Atan2(normal.X, normal.Z), frame.Basis.X.Length() * pane.Width,
                frame.Basis.Y.Length() * pane.Height, true));
            if (state == EnterableWindowState.Open) return;
            int variant = (int)(DecayRoll(_scene.Seed, record, 12000 + storey * 512 + index) * ShardVariants);
            int style = Math.Clamp(planks, 0, EnterableWindowRecord.MaxPlanks) * ShardVariants + variant;
            var key = (style, record == _windowCutRecord);
            if (!_windowPools.TryGetValue(key, out var pool)) _windowPools[key] = pool = new WindowPool();
            var scale = Basis.FromScale(new Vector3(pane.Width / SamplePaneWidth, pane.Height / SamplePaneHeight, 1f));
            pool.Transforms.Add(new Transform3D(frame.Basis * scale, frame.Origin));
            _drawnWindows[(building, storey, index)] = _windowOpenings.Count - 1;
        }

        private void WriteWindowPools()
        {
            foreach (var (key, pool) in _windowPools)
            {
                if (pool.Node == null) pool.Node = CreateWindowPool(key.Style, key.Cut);
                var mm = pool.Node.Multimesh;
                mm.VisibleInstanceCount = 0;
                int count = pool.Transforms.Count;
                if (count > mm.InstanceCount) mm.InstanceCount = Mathf.NearestPo2(count);
                for (int i = 0; i < count; i++) mm.SetInstanceTransform(i, pool.Transforms[i]);
                mm.VisibleInstanceCount = count;
                if (key.Cut) pool.Node.SetInstanceShaderParameter("clip_y", _windowClip);
            }
        }

        private MultiMeshInstance3D CreateWindowPool(int style, bool cut)
        {
            if (!_windowStyles.TryGetValue(style, out var mesh))
                _windowStyles[style] = mesh = ShopWindowDamage.BuildMesh(Transform3D.Identity, SamplePaneWidth,
                    SamplePaneHeight, style / ShardVariants, style % ShardVariants);
            var node = new MultiMeshInstance3D
            {
                Name = $"WindowDamage_{style}_{(cut ? "Cut" : "Exterior")}",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh }
            };
            _root.AddChild(node);
            return node;
        }
    }
}
