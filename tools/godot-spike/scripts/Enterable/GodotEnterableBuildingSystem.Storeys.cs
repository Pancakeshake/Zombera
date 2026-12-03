// Routes player interactions and window state to the occupied floor, independently of inspection.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        private readonly Dictionary<(int Building, int Floor), EnterableBuildingProxy> _upperProxies = new();
        private readonly Dictionary<(int Building, int Floor), EnterableBuildingSnapshot> _upperSnapshots = new();
        private readonly List<EnterableBuildingProxy> _visibleFloors = new(MaxActiveProxies + 1);
        private readonly List<(int Building, int Floor)> _expiredFloors = new();
        private EnterableBuildingProxy _walkedUpperProxy, _shownUpperProxy;

        internal EnterableBuildingProxy UpperProxy(int building, KitUpperFloor floor, Transform3D xf)
        {
            if (floor == null || !_activeByIdx.TryGetValue(building, out var ground)) return null;
            var key = (building, floor.Level);
            if (_upperProxies.TryGetValue(key, out var proxy)) return proxy;
            proxy = UpperFrame(ground, floor, xf);
            if (BuildingKits?.FitAuthoredEntrances(_host.WorldScene, proxy) != true) return null;
            RestoreSnapshotIfAny(proxy);
            ApplyWindowStates(proxy);
            _upperProxies[key] = proxy;
            return proxy;
        }

        internal static EnterableBuildingProxy UpperFrame(EnterableBuildingProxy ground, KitUpperFloor floor, Transform3D xf)
        {
            var origin = ground.Origin;
            origin.Y = (xf * new Vector3(0, floor.BaseY, 0)).Y;
            return new EnterableBuildingProxy { BuildingIndex = ground.BuildingIndex, BuildingUse = ground.BuildingUse,
                Origin = origin, YawRad = ground.YawRad, WidthM = ground.WidthM, DepthM = ground.DepthM,
                HeightM = (floor.CeilingY - floor.BaseY) * xf.Basis.Y.Length(), OwnedByPlayer = ground.OwnedByPlayer,
                StoreyLevel = floor.Level, RoofCutawayActive = true, CutawayBlend = 1f };
        }

        internal void ShowStoreyProxy(EnterableBuildingProxy proxy)
        {
            if (ReferenceEquals(_shownUpperProxy, proxy)) return;
            _shownUpperProxy = proxy;
            _visualsDirty = true;
        }

        internal void WalkStoreyProxy(EnterableBuildingProxy proxy)
        {
            if (ReferenceEquals(_walkedUpperProxy, proxy)) return;
            _walkedUpperProxy = proxy;
            _visualsDirty = true;
            InvalidateSightBlockers();
        }

        internal EnterableBuildingProxy InteractionProxy(EnterableBuildingProxy ground) =>
            _walkedUpperProxy == null ? ground : ground?.BuildingIndex == _walkedUpperProxy.BuildingIndex ? _walkedUpperProxy : null;

        internal bool CanUseOpening(EnterableBuildingProxy proxy) =>
            proxy != null && (_walkedUpperProxy == null ? proxy.StoreyLevel == 0 : ReferenceEquals(proxy, _walkedUpperProxy));

        private IReadOnlyList<EnterableBuildingProxy> VisibleFloors()
        {
            if (_shownUpperProxy == null) return _activeList;
            _visibleFloors.Clear();
            _visibleFloors.AddRange(_activeList);
            _visibleFloors.Add(_shownUpperProxy);
            return _visibleFloors;
        }

        private void ForgetStoreyProxies(int building)
        {
            if (_walkedUpperProxy?.BuildingIndex == building) WalkStoreyProxy(null);
            if (_shownUpperProxy?.BuildingIndex == building) ShowStoreyProxy(null);
            _expiredFloors.Clear();
            foreach (var key in _upperProxies.Keys) if (key.Building == building) _expiredFloors.Add(key);
            foreach (var key in _expiredFloors) _upperProxies.Remove(key);
        }
        private EnterableDoorRecord FindNearestDoor(Vector3 pos, float maxDist, out EnterableBuildingProxy owner)
        {
            owner = null; EnterableDoorRecord best = null; var bestD2 = maxDist * maxDist;
            for (var i = 0; i < _activeList.Count; i++)
            {
                var proxy = InteractionProxy(_activeList[i]);
                if (proxy == null) continue;
                for (var j = 0; j < proxy.Doors.Count; j++)
                {
                    var d = proxy.Doors[j];
                    var d2 = new Vector2(d.WorldPos.X - pos.X, d.WorldPos.Z - pos.Z).LengthSquared();
                    if (d2 <= bestD2) { bestD2 = d2; best = d; owner = proxy; }
                }
            }
            return best;
        }

        private EnterableWindowRecord FindNearestWindow(Vector3 pos, float maxDist, out EnterableBuildingProxy owner)
        {
            owner = null; EnterableWindowRecord best = null; var bestD2 = maxDist * maxDist;
            for (var i = 0; i < _activeList.Count; i++)
            {
                var proxy = InteractionProxy(_activeList[i]);
                if (proxy == null) continue;
                for (var j = 0; j < proxy.Windows.Count; j++)
                {
                    var w = proxy.Windows[j];
                    var d2 = new Vector2(w.WorldPos.X - pos.X, w.WorldPos.Z - pos.Z).LengthSquared();
                    if (d2 <= bestD2) { bestD2 = d2; best = w; owner = proxy; }
                }
            }
            return best;
        }

    }
}
