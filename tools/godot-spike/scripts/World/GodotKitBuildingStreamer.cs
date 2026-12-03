// GodotKitBuildingStreamer.cs — every seed building as a Layout_Kit GLB instance (viewer matcher + 28/64 m
// non-repeat + RES_WALL_TINTS via INSTANCE_CUSTOM + 0.62 m residential podium). Nearby exteriors are batched
// by kit and area; tinted box shells cover the rest out to ShellRadiusM. Rebuilt when the focus moves.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float KitRadiusM = 700f;
        private const float DenseKitRadiusM = 500f;
        private const float ShellRadiusM = 1700f;
        private const float RebuildMoveM = 120f;
        private const int Stride = 16; // Transform3D (12) + custom data (4)

        private readonly GodotKitLibrary _lib;
        private readonly ZomberaMain _host;
        private readonly LoadedWorldSimScene _scene;
        private readonly SceneBuildingRec[] _recs;
        private readonly KitAssignment[] _assign;
        private readonly Node3D _root;
        private readonly ShaderMaterial _mat;
        private readonly BuildingEntryLights _entryLights;
        private Vector3 _entryLightFocus = new(0f, -10000f, 0f);
        private bool _lightsOn;
        private readonly List<int>[] _perKit;
        private readonly List<int> _shell = new(4096);
        private readonly MultiMeshInstance3D _shellPool;
        private readonly bool[] _suppressed;
        private readonly Dictionary<long, List<int>> _bldgGrid = new(4096, new LotCellComparer());
        private Vector2 _lastFocus = new(float.MaxValue, float.MaxValue);
        private bool _denseKits;
        private ulong _detailSwitchAfterMs;
        private Vector3 _lastPlayerPos = new(0f, -10000f, 0f);
        private int _cutIndex = -1;
        private readonly HashSet<int> _proxyExcluded = new(); // G24: kit buildings hidden because a destructible proxy owns them
        private MeshInstance3D _cutNode;

        public int RenderedCount { get; private set; }
        public int LoadedKitCount { get; private set; }

        public GodotKitBuildingStreamer(Node3D parent, GodotKitLibrary lib, GodotWorldSceneData data, LoadedWorldSimScene scene, Func<float,float,float> sampleSurface = null)
        {
            _lib = lib;
            _host = parent as ZomberaMain;
            _scene = scene;
            _recs = data.Buildings;
            var t0 = Time.GetTicksMsec();
            _assign = BuildingKitAssigner.Assign(_recs, lib.Entries, scene);
            _suppressed = new bool[_recs.Length];
            var deduped = BuildSpatialIndexAndDeduplicate();
            GD.Print($"[KIT] assigned {_recs.Length} buildings to {lib.Count} kits (deduped={deduped}) in {Time.GetTicksMsec() - t0} ms");
            _root = new Node3D { Name = "KitBuildings" };
            parent.AddChild(_root);
            _entryLights = new BuildingEntryLights(_root);
            _mat = GodotKitLibrary.CreateBuildingMaterial();
            _mat.SetShaderParameter("packed_lot_condition", true);
            IndexDecayLots();
            InitializeLodPools(lib.Count);
            _perKit = new List<int>[lib.Count];
            for (var i = 0; i < lib.Count; i++) _perKit[i] = new List<int>(64);
            _shellPool = NewPool("Shells", BuildShellBox());
            InitPlinths(scene.Terrain);
            InitEntryAccess(sampleSurface);
            InitRoofDetails();
            SelectDecayNeighbours();
        }

        public void SetNight(float night)
        {
            _mat.SetShaderParameter("night_windows", night);
            SetRoofDetailsNight(night);
            var on = night > 0.5f;
            if (_lightsOn == on) return;
            _lightsOn = on;
            if (on) RefreshEntryLights();
            else _entryLights.Hide();
        }

        private void RefreshEntryLights()
        {
            if (!_lightsOn) return;
            _entryLights.Clear();
            for (int kit = 0; kit < _perKit.Length; kit++)
            {
                if (_perKit[kit].Count == 0 || !_lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var floor)) continue;
                if (floor.EntryLights is not { Length: > 0 } fixtures) continue;
                foreach (var record in _perKit[kit]) _entryLights.Add(record, fixtures, KitTransform(record));
            }
            _entryLights.Update(_entryLightFocus, _cutIndex, true);
        }

        public void SetWetness(float wetness) => _mat.SetShaderParameter("rain_wetness", wetness);

        public void SetPlayerWorldPos(Vector3 worldPos)
        {
            if (worldPos.DistanceSquaredTo(_lastPlayerPos) < 0.0025f) return;
            _lastPlayerPos = worldPos;
            _mat.SetShaderParameter("player_world_pos", worldPos);
        }

        public void SetPlayerWorldPos(Vector2 focusXZ, WorldTerrainSampler terrain)
        {
            float y = terrain != null ? terrain.Sample(focusXZ.X, focusXZ.Y) + 1.1f : 0f;
            _entryLightFocus = new Vector3(focusXZ.X, y, focusXZ.Y);
            SetPlayerWorldPos(_entryLightFocus);
            if (_lightsOn) _entryLights.Update(_entryLightFocus, _cutIndex);
        }

        public void Update(Vector2 focus, bool force = false)
        {
            UpdateWorldVines(focus, force);
            var detailChanged = UpdateDetailDistance();
            if (!force && !detailChanged && focus.DistanceSquaredTo(_lastFocus) < RebuildMoveM * RebuildMoveM)
            {
                StreamWindowDamage(focus, false);
                return;
            }
            _lastFocus = focus;
            Collect(focus);
            FitEntryFoundations();
            StreamWindowDamage(focus, true);
            StreamDecayNeighbours(focus);
            RefreshEntryLights();
            var rendered = 0;
            DistantInstances = 0;
            for (var k = 0; k < _perKit.Length; k++) rendered += FillKitPool(k);
            WriteInstances(_shellPool.Multimesh, _shell, ShellTransform);
            WritePlinths();
            WriteEntryAccess();
            WriteRoofDetails();
            RenderedCount = rendered + _shell.Count;
            if (detailChanged)
                GD.Print($"[KIT] DetailRadiusM={(_denseKits ? DenseKitRadiusM : KitRadiusM)} Kits={rendered} Shells={_shell.Count}");
        }

        private bool UpdateDetailDistance()
        {
            var dense = _host?.FrameGovernor?.DenseReliefActive == true;
            if (dense == _denseKits)
            {
                _detailSwitchAfterMs = 0;
                return false;
            }
            var now = Time.GetTicksMsec();
            // Rebuilding rewrites every kit pool. Ignore brief loading spikes and require a longer recovery.
            if (_detailSwitchAfterMs == 0) _detailSwitchAfterMs = now + (dense ? 2000UL : 6000UL);
            if (now < _detailSwitchAfterMs) return false;
            _detailSwitchAfterMs = 0;
            _denseKits = dense;
            return true;
        }

        private void Collect(Vector2 focus)
        {
            var radius = _denseKits ? DenseKitRadiusM : KitRadiusM;
            var kitRadiusSquared = radius * radius;
            foreach (var list in _perKit) list.Clear();
            _shell.Clear();
            for (var i = 0; i < _recs.Length; i++)
            {
                if (i == _cutIndex || _suppressed[i] || _proxyExcluded.Contains(i)) continue;
                float dx = _recs[i].Cx - focus.X, dz = _recs[i].Cz - focus.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 > ShellRadiusM * ShellRadiusM) continue;
                var kit = _assign[i].Kit;
                if (kit >= 0 && d2 <= kitRadiusSquared) _perKit[kit].Add(i);
                else _shell.Add(i);
            }
        }

        private int FillKitPool(int kit)
        {
            var list = _perKit[kit];
            var nearBatches = _nearBatches[kit];
            var farBatches = _farBatches[kit];
            bool firstUse = nearBatches.Count == 0 && farBatches.Count == 0;
            if (list.Count == 0 && firstUse) return 0;
            PartitionKitDistances(kit, list);
            int near = WriteDetailPool(kit, _nearLists[kit], nearBatches, false);
            int far = WriteDetailPool(kit, _distanceLists[kit], farBatches, true);
            DistantInstances += far;
            if (firstUse && near + far > 0) LoadedKitCount++;
            return near + far;
        }

        private MultiMeshInstance3D NewPool(string name, Mesh mesh)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = mesh,
            };
            var node = new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = _mat };
            _root.AddChild(node);
            return node;
        }

        // Exact-size buffer per rebuild: rebuilds happen every RebuildMoveM of travel, never per frame.
        private void WriteInstances(MultiMesh mm, List<int> list, Func<int, Transform3D> xform, bool fitBounds = false)
        {
            if (mm.InstanceCount != list.Count) mm.InstanceCount = list.Count;
            if (list.Count == 0) return;
            var buf = new float[list.Count * Stride];
            var local = fitBounds ? mm.Mesh.GetAabb() : default;
            Aabb bounds = default;
            for (var j = 0; j < list.Count; j++)
            {
                var i = list[j];
                var t = xform(i);
                if (fitBounds) bounds = j == 0 ? t * local : bounds.Merge(t * local);
                var o = j * Stride;
                PackTransform(buf, o, t);
                var tint = BuildingKitMatcher.ResolveWallTint(_assign[i].Tint);
                buf[o + 12] = tint.R; buf[o + 13] = tint.G; buf[o + 14] = tint.B;
                buf[o + 15] = (1 + ConditionBand(_scene.Seed, i) * 7 + RoofStyleSlot(i)) / 255f;
            }
            if (fitBounds) mm.CustomAabb = bounds;
            mm.Buffer = buf;
        }

        // Packed alongside the condition band. Zero keeps the kit's authored roof.
        private int RoofStyleSlot(int i)
        {
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District == 0 || a.Kit < 0) return 0;
            if (b.UseId is 4 or 8 or 19 or 20) return 0;
            var name = _lib.Entries[a.Kit].Name;
            if (BuildingKitMatcher.IsGabledKitName(name) || name.Contains("gas", StringComparison.OrdinalIgnoreCase))
                return 0;
            var slot = ((a.RoofVariant % BuildingKitMatcher.CommercialRoofVariants) + BuildingKitMatcher.CommercialRoofVariants)
                       % BuildingKitMatcher.CommercialRoofVariants;
            return slot + 1;
        }

        private Transform3D KitTransform(int i) => KitTransform(i, _assign[i]);

        private Transform3D KitTransform(int i, in KitAssignment a)
        {
            ref readonly var b = ref _recs[i];
            var e = _lib.Entries[a.Kit];
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var wMod = MathF.Max(0.55f, a.WidthMod);
            var dMod = MathF.Max(0.55f, a.DepthMod);
            var hMod = MathF.Max(0.45f, a.HeightMod);
            var targetW = (quarterTurn ? b.D : b.W) * wMod;
            var targetD = (quarterTurn ? b.W : b.D) * dMod;
            var sx = targetW / MathF.Max(0.1f, e.Width);
            var sz = targetD / MathF.Max(0.1f, e.Depth);
            var sy = (sx + sz) * 0.5f * hMod;
            var basis = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad) * Basis.FromScale(new Vector3(sx, sy, sz));
            return new Transform3D(basis, new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ));
        }

        private Transform3D ShellTransform(int i)
        {
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var h = Math.Clamp(b.H * MathF.Max(0.45f, a.HeightMod), 3f, 160f);
            var w = MathF.Max(2f, (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod));
            var d = MathF.Max(2f, (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod));
            var basis = new Basis(Vector3.Up, b.YawRad + a.YawOffsetRad) * Basis.FromScale(new Vector3(w, h, d));
            return new Transform3D(basis, new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ));
        }

        private const float SpatialGridCellM = 24f;
        private const float ResDedupeOverlapM = 0.65f;

        private static long GridKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;

        private void AssignedFootprint(int i, out float cx, out float cz, out float hw, out float hd, out float yaw)
            => AssignedFootprint(i, _assign[i], out cx, out cz, out hw, out hd, out yaw);

        private void AssignedFootprint(int i, in KitAssignment a, out float cx, out float cz, out float hw, out float hd, out float yaw)
        {
            ref readonly var b = ref _recs[i];
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            cx = b.Cx + a.OffsetX;
            cz = b.Cz + a.OffsetZ;
            hw = MathF.Max(1f, (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod)) * 0.5f;
            hd = MathF.Max(1f, (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod)) * 0.5f;
            yaw = b.YawRad + a.YawOffsetRad;
        }

        internal bool IsSpotClearOfOtherBuildings(
            int selfIdx, float wx, float wz, float halfW, float halfD, float yawRad, float padM)
        {
            float checkHW = halfW + padM, checkHD = halfD + padM;
            int gx = (int)MathF.Floor(wx / SpatialGridCellM), gz = (int)MathF.Floor(wz / SpatialGridCellM);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!_bldgGrid.TryGetValue(GridKey(gx + dx, gz + dz), out var bucket)) continue;
                if (!IsBucketClear(bucket, selfIdx, wx, wz, checkHW, checkHD, yawRad)) return false;
            }
            return true;
        }

        private bool IsBucketClear(
            List<int> bucket, int selfIdx, float wx, float wz, float checkHW, float checkHD, float yawRad)
        {
            for (var k = 0; k < bucket.Count; k++)
            {
                var j = bucket[k];
                if (j == selfIdx || _suppressed[j]) continue;
                AssignedFootprint(j, out var bx, out var bz, out var bhw, out var bhd, out var bYaw);
                if (ObbOverlapDepthM(wx, wz, checkHW, checkHD, yawRad, bx, bz, bhw, bhd, bYaw) > 0f)
                    return false;
            }
            return true;
        }

        private static float ObbOverlapDepthM(
            float ax, float az, float ahw, float ahd, float aYaw,
            float bx, float bz, float bhw, float bhd, float bYaw)
        {
            float dx = bx - ax, dz = bz - az;
            var maxReach = ahw + ahd + bhw + bhd;
            if (dx * dx + dz * dz >= maxReach * maxReach) return -1f;
            float ca = MathF.Cos(aYaw), sa = MathF.Sin(aYaw), cb = MathF.Cos(bYaw), sb = MathF.Sin(bYaw);
            var minPen = SatAxisPen(dx, dz, ca, -sa, ahw, ahd, ca, sa, bhw, bhd, cb, sb);
            if (minPen <= 0f) return -1f;
            minPen = MathF.Min(minPen, SatAxisPen(dx, dz, sa, ca, ahw, ahd, ca, sa, bhw, bhd, cb, sb));
            if (minPen <= 0f) return -1f;
            minPen = MathF.Min(minPen, SatAxisPen(dx, dz, cb, -sb, ahw, ahd, ca, sa, bhw, bhd, cb, sb));
            if (minPen <= 0f) return -1f;
            return MathF.Min(minPen, SatAxisPen(dx, dz, sb, cb, ahw, ahd, ca, sa, bhw, bhd, cb, sb));
        }

        private static float SatAxisPen(
            float dx, float dz, float nx, float nz,
            float ahw, float ahd, float ca, float sa,
            float bhw, float bhd, float cb, float sb)
        {
            var dist = MathF.Abs(dx * nx + dz * nz);
            var pa = ahw * MathF.Abs(ca * nx - sa * nz) + ahd * MathF.Abs(sa * nx + ca * nz);
            var pb = bhw * MathF.Abs(cb * nx - sb * nz) + bhd * MathF.Abs(sb * nx + cb * nz);
            return pa + pb - dist;
        }
    }
}
