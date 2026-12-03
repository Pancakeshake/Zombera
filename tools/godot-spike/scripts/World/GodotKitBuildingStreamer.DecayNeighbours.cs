// Pick one adjoining shop and house in the generated city and stream their facade details with the kits.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private int _decayShop = -1, _decayHouse = -1, _decayWindow = -1, _decayShopScene = -1;
        private KitEntrance _vineFace;
        private MeshInstance3D _brokenPane, _houseVine;
        private int _decayPlanks;
        internal int DecayShopSceneIndex => _decayShopScene;
        internal int DecayShopWindowIndex => _decayWindow;

        internal bool IsDecayShopPane(int building, int window) =>
            _decayShopScene >= 0 && building == _decayShopScene && window == _decayWindow;

        internal bool TryGetDecayShopApproach(out Vector3 worldPos)
        {
            worldPos = default;
            if (_decayShopScene < 0) return false;
            FitEntryFoundation(_decayShop);
            var xf = KitTransform(_decayShop);
            var pane = DecayPane;
            worldPos = xf * new Vector3(pane.X, pane.Y, pane.Z) + FacadeNormal(xf, pane) * 1.45f;
            worldPos.Y = _entryGround(worldPos.X, worldPos.Z);
            return true;
        }

        private KitGroundFloor DecayFloor(int record) => _lib.GroundFloors[_lib.Entries[_assign[record].Kit].Name];
        private KitEntrance DecayPane => DecayFloor(_decayShop).Windows[_decayWindow];
        private Vector2 RecordCenter(int record) => new(_recs[record].Cx, _recs[record].Cz);

        private void SelectDecayNeighbours()
        {
            if (_host == null || _scene?.Buildings == null || _ground == null ||
                !_lib.GroundFloors.TryGetValue("corner-shop", out var shop) || shop.Windows == null) return;
            float best = float.PositiveInfinity;
            for (int i = 0; i < _recs.Length; i++)
            {
                if (_suppressed[i] || _assign[i].Kit < 0 || _lib.Entries[_assign[i].Kit].Name != "corner-shop") continue;
                var center = RecordCenter(i);
                int gx = Mathf.FloorToInt(center.X / SpatialGridCellM), gz = Mathf.FloorToInt(center.Y / SpatialGridCellM);
                for (int x = gx - 2; x <= gx + 2; x++)
                    CheckNeighbourColumn(i, shop, x, gz, ref best);
            }
            if (_decayShop < 0) return;
            var target = RecordCenter(_decayShop);
            _decayShopScene = _scene.Buildings.FindIndex(b => Mathf.Abs(b.X - target.X) < 0.01f && Mathf.Abs(b.Z - target.Y) < 0.01f);
        }

        private void CheckNeighbourColumn(int shop, KitGroundFloor plan, int x, int gz, ref float best)
        {
            for (int z = gz - 2; z <= gz + 2; z++)
            {
                if (!_bldgGrid.TryGetValue(GridKey(x, z), out var bucket)) continue;
                foreach (int house in bucket) ConsiderDecayHouse(shop, plan, house, ref best);
            }
        }

        private void ConsiderDecayHouse(int shop, KitGroundFloor plan, int house, ref float best)
        {
            int kit = _assign[house].Kit;
            if (kit < 0 || !_lib.Entries[kit].Name.StartsWith("house-", StringComparison.Ordinal) ||
                !_lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var home) || home.Doors is not { Length: > 0 }) return;
            var delta = RecordCenter(house) - RecordCenter(shop);
            float distance = delta.Length();
            if (distance < 5f || distance > 32f) return;
            var front = Array.Find(home.Doors, door => door.Kind == "front_door") ?? home.Doors[0];
            var homeNormal = FacadeNormal(KitTransform(house), front);
            var shopTransform = KitTransform(shop);
            float cityDistance = _host.CityCenter.DistanceTo(RecordCenter(shop));
            var score = BestStorefront(plan, shopTransform, homeNormal, delta, RecordCenter(house), out int window);
            score += cityDistance * 0.025f;
            if (score >= best || StreetBetween(RecordCenter(shop), RecordCenter(house))) return;
            best = score;
            (_decayShop, _decayHouse, _decayWindow, _vineFace) = (shop, house, window, front);
        }

        // Prefer adjoining frontages facing the same street, with the broken opening towards the bungalow.
        private static float BestStorefront(KitGroundFloor plan, Transform3D shopTransform, Vector3 homeNormal,
            Vector2 delta, Vector2 homeCenter, out int window)
        {
            window = -1;
            float best = float.PositiveInfinity;
            float distance = delta.Length();
            for (int w = 0; w < plan.Windows.Length; w++)
            {
                var win = plan.Windows[w];
                if (win.Kind != "storefront") continue;
                var normal = FacadeNormal(shopTransform, win);
                float parallel = normal.Dot(homeNormal);
                float along = Mathf.Abs(normal.X * delta.X + normal.Z * delta.Y);
                if (parallel < 0.5f || along > distance * 0.65f) continue;
                var sill = shopTransform * new Vector3(win.X, win.Y, win.Z);
                float score = distance + along * 1.8f + (1f - parallel) * 12f + homeCenter.DistanceTo(new(sill.X, sill.Z)) * 0.24f;
                if (score >= best) continue;
                best = score;
                window = w;
            }
            return best;
        }

        private bool StreetBetween(Vector2 a, Vector2 b)
        {
            var mid = (a + b) * 0.5f;
            foreach (var road in _scene.QueryPolylinesNear(mid.X, mid.Y, a.DistanceTo(mid)))
            {
                if (road?.pointsXZ is not { Count: > 1 } points) continue;
                for (int i = 1; i < points.Count; i++)
                {
                    var p = points[i - 1]; var q = points[i];
                    if (Geometry2D.SegmentIntersectsSegment(a, b, new(p.x, p.y), new(q.x, q.y)).VariantType != Variant.Type.Nil)
                        return true;
                }
            }
            return false;
        }

        private static Vector3 FacadeNormal(Transform3D xf, KitEntrance face) =>
            (xf.Basis.Inverse().Transposed() * new Vector3(face.Nx, 0f, face.Nz)).Normalized();

        private void StreamDecayNeighbours(Vector2 focus)
        {
            if (_decayShopScene < 0) return;
            bool shop = DetailInRange(_decayShop, focus), house = DetailInRange(_decayHouse, focus);
            if (shop && _brokenPane == null) BuildDecayPane();
            if (house && _houseVine == null) BuildHouseVine();
            if (_brokenPane != null) _brokenPane.Visible = shop;
            if (_houseVine != null) _houseVine.Visible = house && _cutIndex != _decayHouse;
        }

        private bool DetailInRange(int record, Vector2 focus) =>
            !_proxyExcluded.Contains(record) && RecordCenter(record).DistanceSquaredTo(focus) <=
                (_denseKits ? DenseKitRadiusM * DenseKitRadiusM : KitRadiusM * KitRadiusM);

        private void SetDecayCutaway(int record, float clip, bool cutting)
        {
            SetWorldVineCutaway(record, cutting);
            if (record == _decayShop && _brokenPane != null) _brokenPane.SetInstanceShaderParameter("clip_y", clip);
            if (record == _decayHouse && _houseVine != null)
                _houseVine.Visible = !cutting && DetailInRange(record, _lastFocus);
        }

        private void BuildDecayPane()
        {
            FitEntryFoundation(_decayShop);
            var xf = KitTransform(_decayShop);
            _brokenPane = ShopWindowDamage.Build(DecayPane, _decayPlanks);
            _brokenPane.Transform = xf;
            _root.AddChild(_brokenPane);
            ShopWindowDamage.MaskGlass(_mat, xf, DecayPane);
            if (_cutIndex == _decayShop && _cutNode != null)
                _brokenPane.SetInstanceShaderParameter("clip_y", _cutNode.GetInstanceShaderParameter("clip_y"));
        }

        private void BuildHouseVine()
        {
            FitEntryFoundation(_decayHouse);
            var xf = KitTransform(_decayHouse);
            float LocalGround(Vector3 p)
            {
                var world = xf * p;
                world.Y = _entryGround(world.X, world.Z);
                return (xf.AffineInverse() * world).Y;
            }
            _houseVine = FacadeClimbingVine.Build(DecayFloor(_decayHouse), _vineFace, _scene.Seed ^ _decayHouse,
                LocalGround, _lib.Exterior(_assign[_decayHouse].Kit));
            if (_houseVine == null) return;
            _houseVine.Transform = xf;
            _root.AddChild(_houseVine);
        }

        internal void SetDecayWindowBoards(int building, int window, int count)
        {
            if (!IsDecayShopPane(building, window) || count == _decayPlanks) return;
            _decayPlanks = count;
            if (_brokenPane == null) return;
            bool visible = _brokenPane.Visible;
            _brokenPane.Hide();
            _brokenPane.QueueFree();
            BuildDecayPane();
            _brokenPane.Visible = visible;
        }
    }
}
