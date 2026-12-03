// GodotTacticalLineOfSightSystem.cs — Single-observer 360-degree raycasted tactical line-of-sight
// and indoor/outdoor fog-of-war occlusion system. Enforces strict single-character vision (selected
// character, or squad leader when multiple units are selected), blocks sight across solid walls,
// closed doors, and tall privacy fences, and allows peering outside through windows and open doors.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike.AtlasUiParity
{
    public readonly record struct TacticalLosSelfTestResult(
        bool Pass, bool WallBlocksSight, bool WindowSeesYard, bool FenceBlocksBeyond, bool SingleObserverRuleOk, int RayCount)
    {
        public string FormatSmokeLine() =>
            $"[TacticalLOS] SelfTest={(Pass ? "PASS" : "FAIL")} Rays={RayCount} WallBlocks={WallBlocksSight} " +
            $"WindowYard={WindowSeesYard} FenceBlocks={FenceBlocksBeyond} SingleObserver={SingleObserverRuleOk}";
    }

    public sealed partial class GodotTacticalLineOfSightSystem
    {
        private const string ShaderPath = "res://shaders/tactical_fow_overlay.gdshader";
        private const int RayCount = 360;
        private const float MaxVisionRangeM = 58f;
        private const float CacheRebuildDistM = 16f;
        private const float CacheRadiusM = 66f;
        private const float WindowWidthM = 1.65f;
        private const float DoorWidthM = 1.35f;

        public readonly struct SightSegment
        {
            public readonly float Ax, Az, Bx, Bz;
            public SightSegment(float ax, float az, float bx, float bz) { Ax = ax; Az = az; Bx = bx; Bz = bz; }
        }

        private readonly List<SightSegment> _allFences = new(2048);
        private readonly Dictionary<long, List<int>> _fenceGrid = new(512);
        private readonly List<SightSegment> _localBlockers = new(512);
        private readonly List<SightBlockerSegment> _activeSightScratch = new(64);
        private readonly float[] _rayHitDist = new float[RayCount];
        private readonly float[] _rayCos = new float[RayCount];
        private readonly float[] _raySin = new float[RayCount];
        private readonly byte[] _polarBytes = new byte[RayCount * sizeof(float)];
        private readonly HashSet<int> _seenFenceScratch = new(128);

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private Camera3D _attachedCamera;
        private MeshInstance3D _overlayQuad;
        private ShaderMaterial _overlayMat;
        private Image _polarImg;
        private ImageTexture _polarTex;

        private Vector2 _lastCacheCenter = new(float.NaN, float.NaN);
        private Vector2 _lastRayOrigin = new(float.NaN, float.NaN);
        private int _lastCutawayIdx = -2, _lastSightVer = -1;
        private float _indoorBlend;
        private bool _initialized;

        public bool IsEnabled { get; set; } = true;
        public bool IsObserverIndoors { get; private set; }
        public int ActiveObserverSquadIndex { get; private set; }
        public Vector2 ActiveObserverXZ { get; private set; }
        public float ActiveObserverY { get; private set; }
        public bool IsVisionFilterActive { get; private set; }

        public GodotTacticalLineOfSightSystem()
        {
            for (var i = 0; i < RayCount; i++)
            {
                // Matches shader: ang = fract((atan(dz, dx) + PI) / TAU) -> angle = (i + 0.5)/360 * TAU - PI
                var a = ((i + 0.5f) / RayCount) * Mathf.Tau - Mathf.Pi;
                _rayCos[i] = MathF.Cos(a);
                _raySin[i] = MathF.Sin(a);
                _rayHitDist[i] = MaxVisionRangeM;
            }
        }

        public void Initialize(ZomberaMain host)
        {
            Dispose();
            _host = host;
            _scene = host?.WorldScene;
            if (host == null) return;

            _polarImg = Image.CreateEmpty(RayCount, 1, false, Image.Format.Rf);
            _polarTex = ImageTexture.CreateFromImage(_polarImg);

            var shader = ResourceLoader.Exists(ShaderPath) ? GD.Load<Shader>(ShaderPath) : null;
            if (shader != null)
            {
                // Shade the opaque depth buffer before transparent water and weather are composited.
                _overlayMat = new ShaderMaterial { Shader = shader, RenderPriority = -1 };
                _overlayMat.SetShaderParameter("polar_vis", _polarTex);
                _overlayMat.SetShaderParameter("max_range", MaxVisionRangeM);
                _overlayMat.SetShaderParameter("fow_strength", 1.0f);
            }

            TryLoadOpaqueFences();
            AttachOverlayToCamera();
            _initialized = true;
        }

        public void Update(float dt, GameSimFrame frame)
        {
            if (!_initialized || _host == null) return;

            if (!ReferenceEquals(_scene, _host.WorldScene))
            {
                _scene = _host.WorldScene;
                _lastCacheCenter = new Vector2(float.NaN, float.NaN);
                _lastRayOrigin = new Vector2(float.NaN, float.NaN);
            }

            TryLoadOpaqueFences();
            AttachOverlayToCamera();
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var qaActive = _host.Subsystems?.QaHarness?.IsActive == true;
            var inMenu = pt?.IsMenuActive == true;
            var active = IsEnabled && !inMenu && !qaActive && _scene?.Terrain != null;
            IsVisionFilterActive = active;

            if (_overlayQuad != null && GodotObject.IsInstanceValid(_overlayQuad))
                _overlayQuad.Visible = active && _overlayMat != null;
            if (!active) return;

            var observer = ResolveActiveObserver(pt, frame, out var obsIdx);
            ActiveObserverSquadIndex = obsIdx;
            ActiveObserverXZ = new Vector2(observer.X, observer.Z);
            ActiveObserverY = observer.Y;

            var indoorBuildingIdx = FindContainingBuildingIndex(ActiveObserverXZ);
            IsObserverIndoors = indoorBuildingIdx >= 0;
            var targetIndoor = IsObserverIndoors ? 1f : 0f;
            _indoorBlend = Mathf.MoveToward(_indoorBlend, targetIndoor, Math.Clamp(dt, 0.005f, 0.1f) * 6.5f);

            var cutIdx = _host.Subsystems?.InteriorSystem?.ActiveCutawayBuildingIndex ?? -1;
            var sightVer = _host.EnterableBuildings?.SightBlockersVersion ?? 0;
            var needCache = float.IsNaN(_lastCacheCenter.X)
                || ActiveObserverXZ.DistanceSquaredTo(_lastCacheCenter) >= CacheRebuildDistM * CacheRebuildDistM
                || cutIdx != _lastCutawayIdx
                || sightVer != _lastSightVer;
            if (needCache) RebuildLocalBlockers(ActiveObserverXZ, cutIdx, sightVer);

            var movedSq = float.IsNaN(_lastRayOrigin.X) ? 999f : ActiveObserverXZ.DistanceSquaredTo(_lastRayOrigin);
            if (needCache || movedSq >= 0.015f)
            {
                _lastRayOrigin = ActiveObserverXZ;
                CastPolarRays(ActiveObserverXZ, _localBlockers, _rayHitDist);
                UploadPolarTexture();
            }

            if (_overlayMat != null)
            {
                _overlayMat.SetShaderParameter("observer_pos", observer);
                _overlayMat.SetShaderParameter("indoor_factor", _indoorBlend);
            }
        }

        public bool IsPointVisible(float wx, float wz, float gracePadM = 0.70f)
        {
            if (!IsVisionFilterActive) return true;
            var dx = wx - ActiveObserverXZ.X;
            var dz = wz - ActiveObserverXZ.Y;
            var distSq = dx * dx + dz * dz;
            var bubbleSq = IsObserverIndoors ? 0.36f : 2.25f;
            if (distSq <= bubbleSq) return true;
            var pad = IsObserverIndoors ? MathF.Min(gracePadM, 0.30f) : gracePadM;
            if (distSq > (MaxVisionRangeM + pad) * (MaxVisionRangeM + pad)) return false;

            var dist = MathF.Sqrt(distSq);
            var u = (MathF.Atan2(dz, dx) + Mathf.Pi) / Mathf.Tau;
            var bin = (int)MathF.Floor(u * RayCount);
            if (bin < 0) bin = (bin % RayCount + RayCount) % RayCount;
            else if (bin >= RayCount) bin %= RayCount;

            var left = bin == 0 ? RayCount - 1 : bin - 1;
            var right = bin == RayCount - 1 ? 0 : bin + 1;
            var allow = MathF.Max(_rayHitDist[bin], MathF.Max(_rayHitDist[left], _rayHitDist[right]) * 0.96f) + pad;
            return dist <= allow;
        }

        // Single-observer rule: strictly the single selected character, or the squad leader (0) when multiple are selected.
        public static int SelectObserverUnitIndex(int selectedCount, int selectedSquadIdx)
        {
            if (selectedCount == 1 && selectedSquadIdx > 0) return selectedSquadIdx;
            return 0;
        }

        private Vector3 ResolveActiveObserver(GodotPlaytestController pt, GameSimFrame frame, out int unitIdx)
        {
            var selCount = pt?.SelectedSquadCount ?? 1;
            var selIdx = pt?.RtsOverlay?.SelectedSquadIndex ?? 0;
            var activeSquad = Math.Clamp(_host?.GameStartApplier?.ActiveGameStart?.SquadCount ?? frame?.Squad?.Count ?? 1, 1, 4);
            unitIdx = SelectObserverUnitIndex(selCount, selIdx);
            if (unitIdx >= activeSquad) unitIdx = 0;

            if (unitIdx > 0 && frame?.Squad != null && unitIdx < frame.Squad.Count)
            {
                var u = frame.Squad[unitIdx];
                if (float.IsFinite(u.X) && float.IsFinite(u.Z) && (MathF.Abs(u.X) > 1f || MathF.Abs(u.Z) > 1f))
                {
                    var sy = _scene?.Terrain?.Sample(u.X, u.Z) ?? 0f;
                    return new Vector3(u.X, sy + 1.55f, u.Z);
                }
                unitIdx = 0;
            }

            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr))
                return pr.GlobalPosition + new Vector3(0f, 1.55f, 0f);

            if (frame?.Player != null)
            {
                var py = _scene?.Terrain?.Sample(frame.Player.X, frame.Player.Z) ?? 0f;
                return new Vector3(frame.Player.X, py + 1.55f, frame.Player.Z);
            }

            var camXZ = _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
            var cy = _scene?.Terrain?.Sample(camXZ.X, camXZ.Y) ?? 0f;
            return new Vector3(camXZ.X, cy + 1.55f, camXZ.Y);
        }

        private int FindContainingBuildingIndex(Vector2 xz)
        {
            var cutIdx = _host?.Subsystems?.InteriorSystem?.ActiveCutawayBuildingIndex ?? -1;
            var eb = _host?.EnterableBuildings;
            if (cutIdx >= 0 && eb != null && eb.TryGetActiveProxy(cutIdx, out var cutProxy) && cutProxy != null)
                return cutProxy.ContainsXZ(xz, -0.22f) ? cutIdx : -1;
            if (eb != null)
            {
                var proxies = eb.ActiveProxies;
                for (var i = 0; i < proxies.Count; i++)
                    if (proxies[i].ContainsXZ(xz, -0.22f)) return proxies[i].BuildingIndex;
            }
            var bldgs = _scene?.Buildings;
            if (bldgs == null) return -1;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                var dx = xz.X - b.X; var dz = xz.Y - b.Z;
                if (dx * dx + dz * dz > 48f * 48f) continue;
                var hw = Math.Clamp(b.Width, 4.5f, 24f) * 0.5f - 0.22f;
                var hd = Math.Clamp(b.Depth, 4.5f, 24f) * 0.5f - 0.22f;
                var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                var lx = c * dx - s * dz;
                var lz = s * dx + c * dz;
                if (MathF.Abs(lx) <= hw && MathF.Abs(lz) <= hd) return i;
            }
            return -1;
        }

        private void RebuildLocalBlockers(Vector2 center, int cutawayIdx, int sightVer)
        {
            _lastCacheCenter = center;
            _lastCutawayIdx = cutawayIdx;
            _lastSightVer = sightVer;
            _localBlockers.Clear();

            var usedExactActive = false;
            if (cutawayIdx >= 0 && _host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser)
            {
                _activeSightScratch.Clear();
                dresser.CollectSightBlockers(_activeSightScratch);
                for (var k = 0; k < _activeSightScratch.Count; k++)
                {
                    var seg = _activeSightScratch[k];
                    if (!seg.IsWindow) _localBlockers.Add(new SightSegment(seg.A.X, seg.A.Y, seg.B.X, seg.B.Y));
                }
                usedExactActive = _activeSightScratch.Count > 0;
            }

            var bldgs = _scene?.Buildings;
            var rSq = CacheRadiusM * CacheRadiusM;
            if (bldgs != null)
            {
                for (var i = 0; i < bldgs.Count; i++)
                {
                    if (usedExactActive && i == cutawayIdx) continue;
                    var b = bldgs[i];
                    var dx = b.X - center.X; var dz = b.Z - center.Y;
                    if (dx * dx + dz * dz > rSq) continue;
                    EmitBuildingSightWalls(b, isHomeOrCutaway: i == cutawayIdx || IsNearObserver(b, center));
                }
            }

            CollectNearbyFences(center, CacheRadiusM);
        }

        private static bool IsNearObserver(WorldSimBuildingMeta b, Vector2 center)
        {
            var dx = b.X - center.X; var dz = b.Z - center.Y;
            return dx * dx + dz * dz <= 18f * 18f;
        }

        private void EmitBuildingSightWalls(WorldSimBuildingMeta b, bool isHomeOrCutaway)
        {
            var hw = Math.Clamp(b.Width, 4.5f, 24f) * 0.5f;
            var hd = Math.Clamp(b.Depth, 4.5f, 24f) * 0.5f;
            var cosY = MathF.Cos(b.YawRad); var sinY = MathF.Sin(b.YawRad);

            if (!isHomeOrCutaway)
            {
                AddLocalSeg(b.X, b.Z, cosY, sinY, -hw, -hd, hw, -hd);
                AddLocalSeg(b.X, b.Z, cosY, sinY, -hw, hd, hw, hd);
                AddLocalSeg(b.X, b.Z, cosY, sinY, -hw, -hd, -hw, hd);
                AddLocalSeg(b.X, b.Z, cosY, sinY, hw, -hd, hw, hd);
                return;
            }

            // Cut window + front/rear doorway sight portals so a player inside can peer through windows & doors to fences/walls outside!
            EmitWallWithPortals(b.X, b.Z, cosY, sinY, -hw, hw, -hd, isHorizontal: true, hasDoor: true, hasWindows: true);
            EmitWallWithPortals(b.X, b.Z, cosY, sinY, -hw, hw, hd, isHorizontal: true, hasDoor: b.Depth >= 7.5f, hasWindows: true);
            EmitWallWithPortals(b.X, b.Z, cosY, sinY, -hd, hd, -hw, isHorizontal: false, hasDoor: false, hasWindows: true);
            EmitWallWithPortals(b.X, b.Z, cosY, sinY, -hd, hd, hw, isHorizontal: false, hasDoor: false, hasWindows: true);
        }

        private void EmitWallWithPortals(
            float ox, float oz, float cosY, float sinY, float minT, float maxT, float fixedC,
            bool isHorizontal, bool hasDoor, bool hasWindows)
        {
            var len = maxT - minT;
            if (len < 3.4f)
            {
                EmitWallSpan(ox, oz, cosY, sinY, minT, maxT, fixedC, isHorizontal);
                return;
            }

            Span<float> cuts = stackalloc float[6];
            var cutCount = 0;
            if (hasDoor)
            {
                var dh = DoorWidthM * 0.5f;
                cuts[cutCount++] = -dh; cuts[cutCount++] = dh;
                if (hasWindows && len >= 9.0f)
                {
                    var wCenter = len * 0.30f;
                    var wh = WindowWidthM * 0.5f;
                    cuts[cutCount++] = -wCenter - wh; cuts[cutCount++] = -wCenter + wh;
                    cuts[cutCount++] = wCenter - wh; cuts[cutCount++] = wCenter + wh;
                }
            }
            else if (hasWindows)
            {
                var wh = WindowWidthM * 0.5f;
                cuts[cutCount++] = -wh; cuts[cutCount++] = wh;
            }

            SortCutPairs(cuts, cutCount);
            var cur = minT;
            for (var i = 0; i < cutCount; i += 2)
            {
                var c0 = Math.Clamp(cuts[i], minT + 0.5f, maxT - 0.5f);
                var c1 = Math.Clamp(cuts[i + 1], minT + 0.5f, maxT - 0.5f);
                if (c0 > cur + 0.15f) EmitWallSpan(ox, oz, cosY, sinY, cur, c0, fixedC, isHorizontal);
                if (c1 > cur) cur = c1;
            }
            if (maxT > cur + 0.15f) EmitWallSpan(ox, oz, cosY, sinY, cur, maxT, fixedC, isHorizontal);
        }

        private static void SortCutPairs(Span<float> cuts, int count)
        {
            for (var i = 0; i < count; i += 2)
                for (var j = i + 2; j < count; j += 2)
                    if (cuts[j] < cuts[i]) { (cuts[i], cuts[j]) = (cuts[j], cuts[i]); (cuts[i + 1], cuts[j + 1]) = (cuts[j + 1], cuts[i + 1]); }
        }

        private void EmitWallSpan(float ox, float oz, float cosY, float sinY, float t0, float t1, float fixedC, bool isHorizontal)
        {
            if (isHorizontal) AddLocalSeg(ox, oz, cosY, sinY, t0, fixedC, t1, fixedC);
            else AddLocalSeg(ox, oz, cosY, sinY, fixedC, t0, fixedC, t1);
        }

        private void AddLocalSeg(float ox, float oz, float cosY, float sinY, float ax, float az, float bx, float bz)
        {
            _localBlockers.Add(new SightSegment(
                ox + cosY * ax + sinY * az, oz - sinY * ax + cosY * az,
                ox + cosY * bx + sinY * bz, oz - sinY * bx + cosY * bz));
        }

        private void CastPolarRays(Vector2 origin, List<SightSegment> blockers, float[] outDists)
        {
            var n = blockers.Count;
            for (var r = 0; r < RayCount; r++)
            {
                var dx = _rayCos[r]; var dz = _raySin[r];
                var best = MaxVisionRangeM;
                for (var i = 0; i < n; i++)
                {
                    var s = blockers[i];
                    var sx = s.Bx - s.Ax; var sz = s.Bz - s.Az;
                    var denom = dx * sz - dz * sx;
                    if (MathF.Abs(denom) < 1e-6f) continue;
                    var qx = s.Ax - origin.X; var qz = s.Az - origin.Y;
                    var t = (qx * sz - qz * sx) / denom;
                    if (t <= 0.05f || t >= best) continue;
                    var u = (qx * dz - qz * dx) / denom;
                    if (u >= 0f && u <= 1f) best = t;
                }
                outDists[r] = best;
            }
        }

        private void UploadPolarTexture()
        {
            if (_polarImg == null || _polarTex == null) return;
            for (var i = 0; i < RayCount; i++)
            {
                var norm = Math.Clamp(_rayHitDist[i] / MaxVisionRangeM, 0f, 1f);
                var bits = BitConverter.SingleToInt32Bits(norm);
                var off = i * 4;
                _polarBytes[off] = (byte)(bits & 0xFF);
                _polarBytes[off + 1] = (byte)((bits >> 8) & 0xFF);
                _polarBytes[off + 2] = (byte)((bits >> 16) & 0xFF);
                _polarBytes[off + 3] = (byte)((bits >> 24) & 0xFF);
            }
            _polarImg.SetData(RayCount, 1, false, Image.Format.Rf, _polarBytes);
            _polarTex.Update(_polarImg);
        }

        private void AttachOverlayToCamera()
        {
            var cam = _host?.CameraController?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam) || _overlayMat == null) return;
            if (ReferenceEquals(cam, _attachedCamera) && _overlayQuad != null && GodotObject.IsInstanceValid(_overlayQuad)) return;

            if (_overlayQuad != null && GodotObject.IsInstanceValid(_overlayQuad)) _overlayQuad.QueueFree();
            _attachedCamera = cam;
            _overlayQuad = new MeshInstance3D
            {
                Name = "TacticalFogOfWarOverlay",
                Mesh = new QuadMesh { Size = new Vector2(2f, 2f), FlipFaces = true },
                MaterialOverride = _overlayMat,
                ExtraCullMargin = 16384f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            cam.AddChild(_overlayQuad);
        }

        public TacticalLosSelfTestResult RunHeadlessSelfTest()
        {
            var testBlockers = new List<SightSegment>
            {
                // Solid north house wall with 2m window opening at x=[-1, +1], z=-4
                new(-6f, -4f, -1f, -4f),
                new(1f, -4f, 6f, -4f),
                // Solid south house wall at z=+4
                new(-6f, 4f, 6f, 4f),
                // Solid outside backyard fence at z=-10
                new(-12f, -10f, 12f, -10f)
            };
            var dists = new float[RayCount];
            CastPolarRays(Vector2.Zero, testBlockers, dists);

            float Sample(float x, float z)
            {
                var u = (MathF.Atan2(z, x) + Mathf.Pi) / Mathf.Tau;
                var b = Math.Clamp((int)MathF.Floor(u * RayCount), 0, RayCount - 1);
                return dists[b];
            }

            var wallBlocks = Sample(0f, 8f) < 4.5f;             // blocked by south wall at z=4
            var windowYard = Sample(0f, -7f) > 8.5f;            // sees through north window into yard (past z=-4)
            var fenceBlocks = Sample(0f, -15f) < 10.6f;         // stopped by outside fence at z=-10
            var singleObsOk = SelectObserverUnitIndex(1, 2) == 2 && SelectObserverUnitIndex(3, 2) == 0 && SelectObserverUnitIndex(1, 0) == 0;
            var pass = wallBlocks && windowYard && fenceBlocks && singleObsOk;
            return new TacticalLosSelfTestResult(pass, wallBlocks, windowYard, fenceBlocks, singleObsOk, RayCount);
        }

        public void Dispose()
        {
            _initialized = false;
            _sightFences = null;
            IsVisionFilterActive = false;
            if (_overlayQuad != null && GodotObject.IsInstanceValid(_overlayQuad)) _overlayQuad.QueueFree();
            _overlayQuad = null; _attachedCamera = null; _overlayMat = null; _polarTex = null; _polarImg = null;
            _localBlockers.Clear(); _allFences.Clear(); _fenceGrid.Clear();
        }
    }
}
