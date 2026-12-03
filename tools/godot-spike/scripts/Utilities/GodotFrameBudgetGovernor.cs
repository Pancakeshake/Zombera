// GodotFrameBudgetGovernor.cs — Lane L12 + W2-L8 + W4-A1 zero-allocation adaptive 60 FPS governor.
// Tracks rolling 30-frame avg/p95 frame time via fixed ring buffer, applies draw-call hysteresis (>520 downshift,
// <380 upshift, >=2.5s shadow-mode cooldown) with zero Parallel2Splits<->Parallel4Splits thrashing, smoothly slews
// SunLight shadow distance (55-75m dense city) & the landscape clipping distance, runs same-frame post-atmosphere clamps
// and residential cutaway lawn-apron suppression, and provides stack-only 70m + frustum VFX culling.

using System;
using System.Diagnostics;
using Godot;

namespace Zombera.GodotSpike
{
    public enum FrameBudgetTier { Nominal = 0, Balanced = 1, Performance = 2, Emergency = 3 }

    public readonly struct VfxCullSnapshot
    {
        public readonly Vector3 CamPos, CamForward, CamRight, CamUp;
        public readonly float MaxDistM, TanHalfFovY, TanHalfFovX;
        public readonly bool HasCamera;

        public VfxCullSnapshot(Vector3 camPos, Vector3 forward, Vector3 right, Vector3 up, float maxDistM, float tanHalfFovY, float tanHalfFovX, bool hasCamera)
        {
            CamPos = camPos; CamForward = forward; CamRight = right; CamUp = up;
            MaxDistM = maxDistM; TanHalfFovY = tanHalfFovY; TanHalfFovX = tanHalfFovX; HasCamera = hasCamera;
        }

        public bool IsPointVisible(Vector3 point, float radius = 0f)
        {
            float dx = point.X - CamPos.X, dy = point.Y - CamPos.Y, dz = point.Z - CamPos.Z;
            var limit = MaxDistM + radius;
            if (!HasCamera) return dx * dx + dz * dz <= limit * limit;
            if (dx * dx + dy * dy + dz * dz > limit * limit) return false;
            var z = dx * CamForward.X + dy * CamForward.Y + dz * CamForward.Z;
            if (z < -radius) return false;
            if (z <= 0.01f) return true;
            if (MathF.Abs(dx * CamUp.X + dy * CamUp.Y + dz * CamUp.Z) > z * TanHalfFovY + radius) return false;
            return MathF.Abs(dx * CamRight.X + dy * CamRight.Y + dz * CamRight.Z) <= z * TanHalfFovX + radius;
        }

        public static VfxCullSnapshot CreateSynthetic(Vector3 pos, Vector3 forward, Vector3 up, float fovDeg, float aspect, float maxDistM)
        {
            var fwd = forward.LengthSquared() > 1e-6f ? forward.Normalized() : Vector3.Forward;
            var right = fwd.Cross(up);
            right = right.LengthSquared() > 1e-6f ? right.Normalized() : Vector3.Right;
            var tanY = MathF.Tan(Mathf.DegToRad(Math.Clamp(fovDeg, 20f, 120f) * 0.5f));
            return new VfxCullSnapshot(pos, fwd, right, right.Cross(fwd).Normalized(), maxDistM, tanY, tanY * Math.Clamp(aspect, 0.5f, 4.0f), true);
        }

        public static VfxCullSnapshot CreateFallback(Vector2 focusXZ, float maxDistM) =>
            new(new Vector3(focusXZ.X, 0f, focusXZ.Y), Vector3.Forward, Vector3.Right, Vector3.Up, maxDistM, 1f, 1.777f, false);
    }

    public readonly record struct FrameGovernorSelfTestResult(
        bool Pass, bool SteadyBudgetOk, bool SpikeCapOk, bool ZeroAllocOk,
        float SteadyAvgMs, float SpikeP95Ms, long AllocBytes, string Error)
    {
        public string FormatSmokeLine() =>
            $"[FrameGovernor] SelfTest={(Pass ? "PASS" : "FAIL")} SteadyBudgetOk={SteadyBudgetOk} " +
            $"SpikeCapOk={SpikeCapOk} ZeroAllocOk={ZeroAllocOk}";
    }

    public partial class GodotFrameBudgetGovernor : Node
    {
        public const int WindowFrames = 30;
        public const float TargetFrameMs = 16.667f, SteadyVfxBudgetMs = 1.5f, SpikeVfxBudgetMs = 2.5f, MaxVfxCullDistanceM = 70.0f;
        public const float DenseLoadEnterMs = 28.0f, DenseLoadExitMs = 22.0f, DenseShadowHighM = 120.0f, DenseShadowLowM = 55.0f;
        public const float DenseCameraFarHighM = 6500f, DenseCameraFarLowM = 4200f, DrawCallShadowClampM = 68.0f;
        public const ulong DrawCallEnterCount = 520, DrawCallExitCount = 380;
        public const float ShadowModeCooldownSec = 2.5f;
        private const float SignLabelRefreshIntervalSec = 0.25f;
        private const int MaxManagedPools = 128;

        internal static readonly StringName CullBoundsRadius = "cull_bounds_radius";
        private struct ManagedPoolEntry { public MultiMeshInstance3D Node; public float BaseRangeEndM, BoundsRadiusM; public bool IsVfxPool; }

        private static readonly float[] TierShadowScale = { 1.00f, 0.72f, 0.45f, 0.25f };
        private static readonly float[] TierShadowMaxM = { 160f, 110f, 75f, 55f };
        private static readonly float[] TierVfxScale = { 1.00f, 0.78f, 0.55f, 0.35f };
        private static readonly float[] TierWeatherScale = { 1.00f, 0.75f, 0.50f, 0.25f };
        private static readonly float[] TierFarCullM = { 520f, 400f, 300f, 210f };
        private static readonly float[] TierCameraFarM = { DenseCameraFarHighM, 5900f, 5000f, DenseCameraFarLowM };
        private static readonly float[] TierVfxCullM = { 70f, 62f, 54f, 45f };
        private static readonly float[] DownAvgMs = { 16.3f, 19.0f, 23.0f };
        private static readonly float[] DownP95Ms = { 18.8f, 22.5f, 28.0f };
        private static readonly float[] UpAvgMs = { 14.5f, 16.8f, 19.8f };
        private static readonly float[] UpP95Ms = { 16.5f, 19.5f, 23.5f };

        private readonly float[] _frameMsRing = new float[WindowFrames];
        private readonly float[] _sortScratch = new float[WindowFrames];
        private readonly ManagedPoolEntry[] _managedPools = new ManagedPoolEntry[MaxManagedPools];

        private ZomberaMain _host;
        private DirectionalLight3D _sunLight;
        private GpuParticles3D _stormRain;
        private MeshInstance3D _cutawayApronNode;
        private DirectionalLight3D.ShadowMode _baseShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
        private DirectionalLight3D.ShadowMode _lastAppliedShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
        private int _managedPoolCount, _ringHead, _downgradeStreak, _upgradeStreak, _denseEnterStreak, _denseExitStreak, _drawEnterStreak, _drawExitStreak;
        private float _baseShadowDistance = 320f, _baseCameraFar = 8500f, _cachedAspect = 16f / 9f, _labelCullAccum, _shadowModeLockSec;
        private float _lastAppliedShadowDist = -1f, _lastAppliedCamFar = -1f, _lastAppliedRainRatio = -1f, _lastAppliedVfxCull = -1f, _lastAppliedFarScale = -1f;
        private bool _postInitScanned;
        private VfxCullSnapshot _cullSnapshot = VfxCullSnapshot.CreateFallback(Vector2.Zero, MaxVfxCullDistanceM);

        public FrameBudgetTier CurrentTier { get; private set; } = FrameBudgetTier.Nominal;
        public bool DenseReliefActive { get; private set; }
        public bool HeavyDrawClampActive { get; private set; }
        public float AvgFrameMs { get; private set; } = TargetFrameMs;
        public float P95FrameMs { get; private set; } = TargetFrameMs;
        public float LastFrameMs { get; private set; } = TargetFrameMs;
        public int SampleCount { get; private set; }
        public float ShadowDistanceScale { get; private set; } = 1.0f;
        public float VfxParticleScale { get; private set; } = 1.0f;
        public float WeatherDensityScale { get; private set; } = 1.0f;
        public float FarCullDistanceM { get; private set; } = 520f;
        public float VfxCullDistanceM { get; private set; } = MaxVfxCullDistanceM;
        public float ActiveShadowDistanceM { get; private set; } = 160f;
        public float ActiveCameraFarM { get; private set; } = DenseCameraFarHighM;
        public float VfxFrameBudgetUsedMs { get; private set; }
        public float VfxSteadyAvgMs { get; private set; }
        public float VfxSpikePeakMs { get; private set; }
        public float VfxBudgetThrottle { get; private set; } = 1.0f;
        public VfxCullSnapshot CullSnapshot => _cullSnapshot;
        public bool HasCamera => _cullSnapshot.HasCamera;

        public void AttachHost(ZomberaMain host)
        {
            _host = host; _managedPoolCount = 0; _sunLight = null; _stormRain = null; _cutawayApronNode = null; _postInitScanned = false;
            if (host == null) return;
            _sunLight = FindPrimarySunLight(host);
            if (_sunLight != null)
            {
                if (_sunLight.DirectionalShadowMaxDistance > 10f) _baseShadowDistance = _sunLight.DirectionalShadowMaxDistance;
                _baseShadowMode = _sunLight.DirectionalShadowMode;
                _lastAppliedShadowMode = _baseShadowMode;
                ActiveShadowDistanceM = MathF.Min(_baseShadowDistance, TierShadowMaxM[0]);
            }
            var cam = host.CameraController?.Camera;
            if (cam != null && GodotObject.IsInstanceValid(cam) && cam.Far > 100f) _baseCameraFar = cam.Far;
            _stormRain = host.GetNodeOrNull<GpuParticles3D>("StormRain");
            if (_stormRain != null) { _stormRain.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; _stormRain.VisibilityRangeEnd = VfxCullDistanceM; }
            _cutawayApronNode = host.GetNodeOrNull<MeshInstance3D>("ZomberaWalkableInteriors/CutawayConcreteApron");
            ScanManagedScenePools(host);
            RefreshCameraCullSnapshot();
            ApplyToSceneNodes();
        }

        public override void _Process(double delta)
        {
            var clampedDt = Math.Clamp((float)delta, 0.0005f, 0.25f);
            if (!_postInitScanned && _host != null) { _postInitScanned = true; _managedPoolCount = 0; ScanManagedScenePools(_host); _cutawayApronNode ??= _host.GetNodeOrNull<MeshInstance3D>("ZomberaWalkableInteriors/CutawayConcreteApron"); }
            UpdateDrawCallHysteresis(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame), clampedDt);
            SampleFrame(clampedDt);
            BeginVfxBudgetFrame();
            RefreshCameraCullSnapshot();
            ApplyToSceneNodes();
            _host?.WeatherWater?.EnsurePostAtmosphereClamps();
            if (_cutawayApronNode != null && GodotObject.IsInstanceValid(_cutawayApronNode) && _cutawayApronNode.Visible) _cutawayApronNode.Visible = false;
            TickThrottledSignLabels(clampedDt);
        }

        public void UpdateDrawCallHysteresis(ulong totalDrawCalls, float dt)
        {
            if (_shadowModeLockSec > 0f) _shadowModeLockSec = MathF.Max(0f, _shadowModeLockSec - dt);
            if (!HeavyDrawClampActive)
            {
                _drawExitStreak = 0;
                if (totalDrawCalls > DrawCallEnterCount && ++_drawEnterStreak >= 4 && _shadowModeLockSec <= 0f) { HeavyDrawClampActive = true; _drawEnterStreak = 0; }
                else if (totalDrawCalls <= DrawCallEnterCount) _drawEnterStreak = 0;
                return;
            }
            _drawEnterStreak = 0;
            if (totalDrawCalls < DrawCallExitCount && ++_drawExitStreak >= 20 && _shadowModeLockSec <= 0f) { HeavyDrawClampActive = false; _drawExitStreak = 0; }
            else if (totalDrawCalls >= DrawCallExitCount) _drawExitStreak = 0;
        }

        public void SampleFrame(float deltaSec)
        {
            var clampedDt = Math.Clamp(deltaSec, 0.0005f, 0.25f);
            var frameMs = clampedDt * 1000f; LastFrameMs = frameMs;
            _frameMsRing[_ringHead] = frameMs; _ringHead = (_ringHead + 1) % WindowFrames;
            if (SampleCount < WindowFrames) SampleCount++;
            ComputeRollingStats(); UpdateTierWithHysteresis(frameMs); UpdateDenseReliefHysteresis(frameMs); SlewMultipliers(clampedDt);
        }

        public void BeginVfxBudgetFrame()
        {
            var prev = VfxFrameBudgetUsedMs;
            VfxSteadyAvgMs = VfxSteadyAvgMs <= 0.0001f ? prev : VfxSteadyAvgMs * 0.88f + prev * 0.12f;
            VfxSpikePeakMs = prev > VfxSpikePeakMs ? prev : VfxSpikePeakMs * 0.992f;
            var targetThrottle = (prev > SpikeVfxBudgetMs || VfxSteadyAvgMs > SteadyVfxBudgetMs)
                ? Math.Clamp(SteadyVfxBudgetMs / MathF.Max(SteadyVfxBudgetMs, MathF.Max(VfxSteadyAvgMs, prev * 0.72f)), 0.35f, 0.92f) : 1.0f;
            VfxBudgetThrottle = Mathf.Lerp(VfxBudgetThrottle, targetThrottle, targetThrottle < VfxBudgetThrottle ? 0.25f : 0.06f);
            VfxFrameBudgetUsedMs = 0f;
        }

        public bool TryConsumeVfxBudget(float estimatedMs, bool isBurstSpike = false)
        {
            if (estimatedMs <= 0f) return true;
            if (VfxFrameBudgetUsedMs + estimatedMs > (isBurstSpike ? SpikeVfxBudgetMs : SteadyVfxBudgetMs)) return false;
            VfxFrameBudgetUsedMs += estimatedMs;
            return true;
        }

        public void RecordVfxWorkMs(float actualMs) { if (actualMs > 0f) VfxFrameBudgetUsedMs += actualMs; }
        public static float ElapsedMsSince(long startTicks) => (float)((Stopwatch.GetTimestamp() - startTicks) * (1000.0 / Stopwatch.Frequency));
        public bool IsPointVisible(Vector3 worldPos, float radius = 0f) => _cullSnapshot.IsPointVisible(worldPos, radius);
        public void SetCullSnapshot(in VfxCullSnapshot snapshot) => _cullSnapshot = snapshot;
        public int ScalePoolCap(int baseCap, int minCap, bool isWeather) =>
            baseCap <= 0 ? 0 : Math.Clamp((int)MathF.Round(baseCap * (isWeather ? WeatherDensityScale : VfxParticleScale) * VfxBudgetThrottle), Math.Min(minCap, baseCap), baseCap);

        private static DirectionalLight3D FindPrimarySunLight(Node3D root)
        {
            var direct = root.GetNodeOrNull<DirectionalLight3D>("SunLight");
            if (direct != null) return direct;
            for (var i = 0; i < root.GetChildCount(); i++)
                if (root.GetChild(i) is DirectionalLight3D dl && dl.ShadowEnabled) return dl;
            return null;
        }

        private void ScanManagedScenePools(Node node, int depth = 0, bool inVfxBranch = false)
        {
            if (node == null || depth > 3 || _managedPoolCount >= MaxManagedPools) return;
            var count = node.GetChildCount();
            for (var i = 0; i < count && _managedPoolCount < MaxManagedPools; i++)
            {
                var child = node.GetChild(i);
                var name = child.Name.ToString();
                if (name == "_RigTemplates" || child.ProcessMode == ProcessModeEnum.Disabled) continue;
                var isVfx = inVfxBranch || name == "FireVfxBatchRoot" || name == "ZomberaBallisticsVfx" || name == "G48PooledDecalVfx";
                if (child is MultiMeshInstance3D mmi) RegisterManagedPool(mmi, isVfx);
                else if (child is Node3D) ScanManagedScenePools(child, depth + 1, isVfx);
            }
        }

        private void RegisterManagedPool(MultiMeshInstance3D mmi, bool isVfx)
        {
            if (isVfx)
            {
                mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                mmi.VisibilityRangeEnd = VfxCullDistanceM;
                _managedPools[_managedPoolCount++] = new ManagedPoolEntry { Node = mmi, BaseRangeEndM = VfxCullDistanceM, IsVfxPool = true };
                return;
            }
            if (mmi.VisibilityRangeEnd <= 1f) return;
            float radius = mmi.GetMeta(CullBoundsRadius, 0f).AsSingle();
            _managedPools[_managedPoolCount++] = new ManagedPoolEntry { Node = mmi, BaseRangeEndM = mmi.VisibilityRangeEnd - radius, BoundsRadiusM = radius };
        }

        private void ComputeRollingStats()
        {
            var n = SampleCount;
            if (n <= 0) return;
            var sum = 0f;
            for (var i = 0; i < n; i++)
            {
                var v = _frameMsRing[i];
                sum += v;
                var j = i - 1;
                while (j >= 0 && _sortScratch[j] > v) { _sortScratch[j + 1] = _sortScratch[j]; j--; }
                _sortScratch[j + 1] = v;
            }
            AvgFrameMs = sum / n;
            P95FrameMs = _sortScratch[Math.Clamp((int)MathF.Ceiling(n * 0.95f) - 1, 0, n - 1)];
        }

        private void UpdateTierWithHysteresis(float lastMs)
        {
            var tier = (int)CurrentTier;
            if (tier < 3 && (AvgFrameMs > DownAvgMs[tier] || P95FrameMs > DownP95Ms[tier]))
            {
                _upgradeStreak = 0;
                if (++_downgradeStreak >= 4 || lastMs > 33.3f) { CurrentTier = (FrameBudgetTier)(tier + 1); _downgradeStreak = 0; }
                return;
            }
            _downgradeStreak = 0;
            if (tier > 0 && AvgFrameMs < UpAvgMs[tier - 1] && P95FrameMs < UpP95Ms[tier - 1])
            {
                if (++_upgradeStreak >= 20) { CurrentTier = (FrameBudgetTier)(tier - 1); _upgradeStreak = 0; }
                return;
            }
            _upgradeStreak = 0;
        }

        private void UpdateDenseReliefHysteresis(float lastMs)
        {
            if (AvgFrameMs > DenseLoadEnterMs || lastMs > 42.0f)
            {
                _denseExitStreak = 0;
                if (++_denseEnterStreak >= 3 || AvgFrameMs > 32.0f) DenseReliefActive = true;
                return;
            }
            _denseEnterStreak = 0;
            if (DenseReliefActive && AvgFrameMs < DenseLoadExitMs)
            {
                if (++_denseExitStreak >= 20) { DenseReliefActive = false; _denseExitStreak = 0; }
                return;
            }
            _denseExitStreak = 0;
        }

        private void SlewMultipliers(float dt)
        {
            var idx = (int)CurrentTier;
            ShadowDistanceScale = MoveSmooth(ShadowDistanceScale, TierShadowScale[idx], dt, 0.08f);
            VfxParticleScale = MoveSmooth(VfxParticleScale, TierVfxScale[idx], dt, 0.08f);
            WeatherDensityScale = MoveSmooth(WeatherDensityScale, TierWeatherScale[idx], dt, 0.08f);
            FarCullDistanceM = MoveSmooth(FarCullDistanceM, TierFarCullM[idx], dt, 24f);
            VfxCullDistanceM = MathF.Min(MaxVfxCullDistanceM, MoveSmooth(VfxCullDistanceM, TierVfxCullM[idx], dt, 4f));

            var denseT = DenseReliefActive ? Math.Clamp((AvgFrameMs - DenseLoadEnterMs) / 14f, 0f, 1f) : 0f;
            var targetShadowM = MathF.Min(_baseShadowDistance, TierShadowMaxM[idx]);
            if (HeavyDrawClampActive) targetShadowM = MathF.Min(targetShadowM, DrawCallShadowClampM);
            if (DenseReliefActive) targetShadowM = MathF.Min(targetShadowM, Mathf.Lerp(DenseShadowHighM, DenseShadowLowM, denseT));
            ActiveShadowDistanceM = MoveSmooth(ActiveShadowDistanceM, targetShadowM, dt, 10f);

            var targetCamFarM = DenseReliefActive ? MathF.Min(TierCameraFarM[idx], Mathf.Lerp(DenseCameraFarHighM, DenseCameraFarLowM, denseT)) : TierCameraFarM[idx];
            ActiveCameraFarM = MoveSmooth(ActiveCameraFarM, targetCamFarM, dt, 180f);
        }

        private static float MoveSmooth(float current, float target, float dt, float maxStep)
        {
            var alpha = 1f - MathF.Exp(-(target < current ? 3.5f : 1.2f) * dt);
            var delta = Math.Clamp((target - current) * alpha, -maxStep, maxStep);
            return MathF.Abs(target - current) < 0.0005f ? target : current + delta;
        }

        private void RefreshCameraCullSnapshot()
        {
            var camCtrl = _host?.CameraController;
            var cam = camCtrl?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam)) { _cullSnapshot = VfxCullSnapshot.CreateFallback(camCtrl?.TargetXZ ?? Vector2.Zero, VfxCullDistanceM); return; }
            if (cam.IsInsideTree()) { var sz = cam.GetViewport()?.GetVisibleRect().Size ?? Vector2.Zero; if (sz.Y > 1f) _cachedAspect = sz.X / sz.Y; }
            var xf = cam.GlobalTransform;
            var tanY = MathF.Tan(Mathf.DegToRad(Math.Clamp(cam.Fov, 20f, 120f) * 0.5f));
            _cullSnapshot = new VfxCullSnapshot(xf.Origin, -xf.Basis.Z, xf.Basis.X, xf.Basis.Y, VfxCullDistanceM, tanY, tanY * _cachedAspect, true);
        }

        private void ApplyToSceneNodes()
        {
            ApplySunAndCameraBudget();
            if (_stormRain != null && GodotObject.IsInstanceValid(_stormRain))
            {
                var targetRatio = Math.Clamp(WeatherDensityScale * VfxBudgetThrottle, 0.20f, 1.0f);
                if (MathF.Abs(targetRatio - _lastAppliedRainRatio) >= 0.02f) { _stormRain.AmountRatio = targetRatio; _lastAppliedRainRatio = targetRatio; }
            }
            var vfxDirty = MathF.Abs(VfxCullDistanceM - _lastAppliedVfxCull) >= 1.0f;
            var farScale = Math.Clamp(FarCullDistanceM / 520f, 0.38f, 1.0f);
            var farDirty = MathF.Abs(farScale - _lastAppliedFarScale) >= 0.02f;
            if (!vfxDirty && !farDirty) return;

            if (vfxDirty) { _lastAppliedVfxCull = VfxCullDistanceM; if (_stormRain != null && GodotObject.IsInstanceValid(_stormRain)) _stormRain.VisibilityRangeEnd = VfxCullDistanceM; }
            if (farDirty) _lastAppliedFarScale = farScale;
            for (var i = 0; i < _managedPoolCount; i++)
            {
                ref readonly var entry = ref _managedPools[i];
                if (entry.Node == null || !GodotObject.IsInstanceValid(entry.Node)) continue;
                if (entry.IsVfxPool && vfxDirty) entry.Node.VisibilityRangeEnd = VfxCullDistanceM;
                else if (!entry.IsVfxPool && farDirty) entry.Node.VisibilityRangeEnd = entry.BoundsRadiusM + MathF.Max(32f, entry.BaseRangeEndM * farScale);
            }
        }

        private void ApplySunAndCameraBudget()
        {
            if (_sunLight != null && GodotObject.IsInstanceValid(_sunLight))
            {
                var targetShadow = Math.Clamp(ActiveShadowDistanceM, DenseShadowLowM, _baseShadowDistance);
                if (MathF.Abs(targetShadow - _lastAppliedShadowDist) >= 1.5f) { _sunLight.DirectionalShadowMaxDistance = targetShadow; _lastAppliedShadowDist = targetShadow; }
                var wantMode = (HeavyDrawClampActive || DenseReliefActive || CurrentTier >= FrameBudgetTier.Performance)
                    ? DirectionalLight3D.ShadowMode.Parallel2Splits : _baseShadowMode;
                if (wantMode != _lastAppliedShadowMode && _shadowModeLockSec <= 0f)
                {
                    _sunLight.DirectionalShadowMode = wantMode;
                    _lastAppliedShadowMode = wantMode;
                    _shadowModeLockSec = ShadowModeCooldownSec;
                }
            }
            var cam = _host?.CameraController?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam)) return;
            var wantCamFar = (DenseReliefActive || CurrentTier >= FrameBudgetTier.Balanced) ? MathF.Min(ActiveCameraFarM, _baseCameraFar) : _baseCameraFar;
            if (MathF.Abs(wantCamFar - _lastAppliedCamFar) >= 4.0f) { cam.Far = wantCamFar; _lastAppliedCamFar = wantCamFar; }
        }

        private void TickThrottledSignLabels(float dt)
        {
            _labelCullAccum += dt;
            if (_labelCullAccum < SignLabelRefreshIntervalSec) return;
            _labelCullAccum = 0f;
            _host?.LivingStreetscape?.UpdateSignLabelVisibility(_cullSnapshot.CamPos, FarCullDistanceM / 520f);
        }

        public static FrameGovernorSelfTestResult RunHeadlessSelfTest()
        {
            var gov = new GodotFrameBudgetGovernor();
            try
            {
                var steadyOk = VerifySteadyAndSmoothTransitions(gov, out var steadyAvgMs, out var spikeP95Ms);
                var spikeOk = VerifySpikeBudgetAndCulling(gov);
                var zeroAllocOk = VerifyZeroAllocHotLoop(gov, out var allocBytes);
                var pass = steadyOk && spikeOk && zeroAllocOk;
                return new FrameGovernorSelfTestResult(pass, steadyOk, spikeOk, zeroAllocOk, steadyAvgMs, spikeP95Ms, allocBytes, pass ? "" : $"Steady={steadyOk} Spike={spikeOk} Alloc={allocBytes}B");
            }
            catch (Exception ex) { return new FrameGovernorSelfTestResult(false, false, false, false, 0f, 0f, -1, ex.Message); }
            finally { gov.Free(); }
        }

        private static bool VerifySteadyAndSmoothTransitions(GodotFrameBudgetGovernor gov, out float steadyAvg, out float spikeP95)
        {
            for (var i = 0; i < 30; i++) gov.SampleFrame(0.016f);
            steadyAvg = gov.AvgFrameMs;
            var nominalOk = MathF.Abs(gov.AvgFrameMs - 16f) < 0.2f && gov.CurrentTier == FrameBudgetTier.Nominal
                            && gov.ShadowDistanceScale >= 0.99f && gov.VfxParticleScale >= 0.99f && !gov.DenseReliefActive;

            var maxJump = 0f;
            for (var i = 0; i < 45; i++)
            {
                var prevShadow = gov.ShadowDistanceScale;
                gov.SampleFrame(0.042f);
                maxJump = MathF.Max(maxJump, MathF.Abs(gov.ShadowDistanceScale - prevShadow));
            }
            spikeP95 = gov.P95FrameMs;
            var degradedOk = gov.CurrentTier >= FrameBudgetTier.Performance && gov.DenseReliefActive && maxJump <= 0.085f
                             && gov.ActiveShadowDistanceM <= 70f && gov.ActiveCameraFarM >= DenseCameraFarLowM && gov.ActiveCameraFarM < 4500f
                             && gov.VfxParticleScale < 0.78f && gov.WeatherDensityScale < 0.75f && gov.FarCullDistanceM < 450f;

            for (var i = 0; i < 240; i++) gov.SampleFrame(0.012f);
            var recoveredOk = gov.CurrentTier == FrameBudgetTier.Nominal && !gov.DenseReliefActive
                              && gov.ShadowDistanceScale > 0.85f && gov.ActiveShadowDistanceM > 130f && gov.ActiveCameraFarM > 6200f;

            // Verify draw-call hysteresis: >520 enters clamp, 450 deadband holds steady (no thrashing), <380 clears.
            for (var i = 0; i < 5; i++) gov.UpdateDrawCallHysteresis(560, 0.016f);
            var enteredDraw = gov.HeavyDrawClampActive;
            for (var i = 0; i < 25; i++) gov.UpdateDrawCallHysteresis(450, 0.016f);
            var heldDeadband = gov.HeavyDrawClampActive;
            for (var i = 0; i < 22; i++) gov.UpdateDrawCallHysteresis(320, 0.15f);
            var exitedDraw = !gov.HeavyDrawClampActive;

            gov.BeginVfxBudgetFrame();
            var steadyGateOk = gov.TryConsumeVfxBudget(0.8f, false) && gov.TryConsumeVfxBudget(0.6f, false) && !gov.TryConsumeVfxBudget(0.2f, false);
            return nominalOk && degradedOk && recoveredOk && enteredDraw && heldDeadband && exitedDraw && steadyGateOk;
        }

        private static bool VerifySpikeBudgetAndCulling(GodotFrameBudgetGovernor gov)
        {
            var spikeGateOk = gov.TryConsumeVfxBudget(1.0f, true) && !gov.TryConsumeVfxBudget(0.2f, true);
            var snap = VfxCullSnapshot.CreateSynthetic(Vector3.Zero, Vector3.Forward, Vector3.Up, 60f, 16f / 9f, MaxVfxCullDistanceM);
            gov.SetCullSnapshot(in snap);
            var frontOk = gov.IsPointVisible(new Vector3(0f, 0f, -25f), 0.5f);
            var farCulled = !gov.IsPointVisible(new Vector3(0f, 0f, -72f), 0.5f);
            var backCulled = !gov.IsPointVisible(new Vector3(0f, 0f, 8f), 0.5f);
            var sideCulled = !gov.IsPointVisible(new Vector3(45f, 0f, -10f), 0.5f);
            var cap = gov.ScalePoolCap(96, 8, isWeather: true);
            return spikeGateOk && frontOk && farCulled && backCulled && sideCulled && cap >= 8 && cap <= 96;
        }

        private static bool VerifyZeroAllocHotLoop(GodotFrameBudgetGovernor gov, out long allocBytes)
        {
            var snap = VfxCullSnapshot.CreateSynthetic(Vector3.Zero, Vector3.Forward, Vector3.Up, 60f, 16f / 9f, MaxVfxCullDistanceM);
            gov.SetCullSnapshot(in snap);
            RunGovernorHotCycle(gov, 10);
            var before = GC.GetAllocatedBytesForCurrentThread();
            RunGovernorHotCycle(gov, 120);
            allocBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            return allocBytes == 0;
        }

        private static void RunGovernorHotCycle(GodotFrameBudgetGovernor gov, int frames)
        {
            Vector3 pFront = new(0f, 0f, -24f), pFar = new(0f, 0f, -85f), pBack = new(0f, 0f, 12f);
            for (var i = 0; i < frames; i++)
            {
                gov.UpdateDrawCallHysteresis(460, 0.0166f);
                gov.SampleFrame(0.0166f);
                gov.BeginVfxBudgetFrame();
                _ = gov.TryConsumeVfxBudget(0.45f, false);
                gov.RecordVfxWorkMs(0.15f);
                _ = gov.ScalePoolCap(96, 8, true);
                _ = gov.IsPointVisible(pFront, 0.5f);
                _ = gov.IsPointVisible(pFar, 0.5f);
                _ = gov.IsPointVisible(pBack, 0.5f);
            }
        }
    }
}
