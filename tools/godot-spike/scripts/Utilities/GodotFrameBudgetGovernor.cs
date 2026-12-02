// GodotFrameBudgetGovernor.cs — Lane L12 zero-allocation adaptive 60 FPS frame-budget governor.
// Tracks rolling 30-frame avg/p95 frame time via fixed ring buffer, smoothly slews shadow/VFX/weather/cull
// multipliers without popping, enforces <= 1.5 ms steady / <= 2.5 ms spike VFX caps, and provides
// stack-only 70m + perspective camera frustum culling for ShadersVfx and WeatherWater pools.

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
            var trueUp = right.Cross(fwd).Normalized();
            var tanY = MathF.Tan(Mathf.DegToRad(Math.Clamp(fovDeg, 20f, 120f) * 0.5f));
            return new VfxCullSnapshot(pos, fwd, right, trueUp, maxDistM, tanY, tanY * Math.Clamp(aspect, 0.5f, 4.0f), true);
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
        public const float TargetFrameMs = 16.667f;
        public const float SteadyVfxBudgetMs = 1.5f;
        public const float SpikeVfxBudgetMs = 2.5f;
        public const float MaxVfxCullDistanceM = 70.0f;

        private static readonly float[] TierShadowScale = { 1.00f, 0.80f, 0.62f, 0.45f };
        private static readonly float[] TierVfxScale = { 1.00f, 0.78f, 0.55f, 0.35f };
        private static readonly float[] TierWeatherScale = { 1.00f, 0.75f, 0.50f, 0.25f };
        private static readonly float[] TierFarCullM = { 520f, 400f, 300f, 210f };
        private static readonly float[] TierVfxCullM = { 70f, 62f, 54f, 45f };
        private static readonly float[] DownAvgMs = { 16.3f, 19.0f, 23.0f };
        private static readonly float[] DownP95Ms = { 18.8f, 22.5f, 28.0f };
        private static readonly float[] UpAvgMs = { 14.5f, 16.8f, 19.8f };
        private static readonly float[] UpP95Ms = { 16.5f, 19.5f, 23.5f };

        private readonly float[] _frameMsRing = new float[WindowFrames];
        private readonly float[] _sortScratch = new float[WindowFrames];
        private readonly MultiMeshInstance3D[] _managedVfxNodes = new MultiMeshInstance3D[16];

        private ZomberaMain _host;
        private DirectionalLight3D _sunLight;
        private GpuParticles3D _stormRain;
        private int _managedVfxCount, _ringHead, _downgradeStreak, _upgradeStreak;
        private float _baseShadowDistance = 320f, _lastAppliedShadowDist = -1f, _lastAppliedRainRatio = -1f, _lastAppliedVfxCull = -1f;
        private float _cachedAspect = 16f / 9f;
        private VfxCullSnapshot _cullSnapshot = VfxCullSnapshot.CreateFallback(Vector2.Zero, MaxVfxCullDistanceM);

        public FrameBudgetTier CurrentTier { get; private set; } = FrameBudgetTier.Nominal;
        public float AvgFrameMs { get; private set; } = TargetFrameMs;
        public float P95FrameMs { get; private set; } = TargetFrameMs;
        public float LastFrameMs { get; private set; } = TargetFrameMs;
        public int SampleCount { get; private set; }
        public float ShadowDistanceScale { get; private set; } = 1.0f;
        public float VfxParticleScale { get; private set; } = 1.0f;
        public float WeatherDensityScale { get; private set; } = 1.0f;
        public float FarCullDistanceM { get; private set; } = 520f;
        public float VfxCullDistanceM { get; private set; } = MaxVfxCullDistanceM;
        public float VfxFrameBudgetUsedMs { get; private set; }
        public float VfxSteadyAvgMs { get; private set; }
        public float VfxSpikePeakMs { get; private set; }
        public float VfxBudgetThrottle { get; private set; } = 1.0f;
        public VfxCullSnapshot CullSnapshot => _cullSnapshot;
        public bool HasCamera => _cullSnapshot.HasCamera;

        public void AttachHost(ZomberaMain host)
        {
            _host = host; _managedVfxCount = 0; _sunLight = null; _stormRain = null;
            if (host == null) return;

            _sunLight = host.GetNodeOrNull<DirectionalLight3D>("SunLight");
            if (_sunLight != null && _sunLight.DirectionalShadowMaxDistance > 10f)
                _baseShadowDistance = _sunLight.DirectionalShadowMaxDistance;

            _stormRain = host.GetNodeOrNull<GpuParticles3D>("StormRain");
            if (_stormRain != null)
            {
                _stormRain.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                _stormRain.VisibilityRangeEnd = VfxCullDistanceM;
            }

            CacheManagedVfxChildren(host.GetNodeOrNull<Node3D>("FireVfxBatchRoot"));
            CacheManagedVfxChildren(host.GetNodeOrNull<Node3D>("ZomberaBallisticsVfx"));
            RefreshCameraCullSnapshot();
            ApplyToSceneNodes();
        }

        public override void _Process(double delta)
        {
            SampleFrame((float)delta);
            BeginVfxBudgetFrame();
            RefreshCameraCullSnapshot();
            ApplyToSceneNodes();
        }

        public void SampleFrame(float deltaSec)
        {
            var clampedDt = Math.Clamp(deltaSec, 0.0005f, 0.25f);
            var frameMs = clampedDt * 1000f;
            LastFrameMs = frameMs;
            _frameMsRing[_ringHead] = frameMs;
            _ringHead = (_ringHead + 1) % WindowFrames;
            if (SampleCount < WindowFrames) SampleCount++;

            ComputeRollingStats();
            UpdateTierWithHysteresis(frameMs);
            SlewMultipliers(clampedDt);
        }

        public void BeginVfxBudgetFrame()
        {
            var prev = VfxFrameBudgetUsedMs;
            VfxSteadyAvgMs = VfxSteadyAvgMs <= 0.0001f ? prev : VfxSteadyAvgMs * 0.88f + prev * 0.12f;
            VfxSpikePeakMs = prev > VfxSpikePeakMs ? prev : VfxSpikePeakMs * 0.992f;

            var targetThrottle = 1.0f;
            if (prev > SpikeVfxBudgetMs || VfxSteadyAvgMs > SteadyVfxBudgetMs)
            {
                var denom = MathF.Max(SteadyVfxBudgetMs, MathF.Max(VfxSteadyAvgMs, prev * 0.72f));
                targetThrottle = Math.Clamp(SteadyVfxBudgetMs / denom, 0.35f, 0.92f);
            }

            VfxBudgetThrottle = Mathf.Lerp(VfxBudgetThrottle, targetThrottle, targetThrottle < VfxBudgetThrottle ? 0.25f : 0.06f);
            VfxFrameBudgetUsedMs = 0f;
        }

        public bool TryConsumeVfxBudget(float estimatedMs, bool isBurstSpike = false)
        {
            if (estimatedMs <= 0f) return true;
            var cap = isBurstSpike ? SpikeVfxBudgetMs : SteadyVfxBudgetMs;
            if (VfxFrameBudgetUsedMs + estimatedMs > cap) return false;
            VfxFrameBudgetUsedMs += estimatedMs;
            return true;
        }

        public void RecordVfxWorkMs(float actualMs)
        {
            if (actualMs > 0f) VfxFrameBudgetUsedMs += actualMs;
        }

        public static float ElapsedMsSince(long startTicks) =>
            (float)((Stopwatch.GetTimestamp() - startTicks) * (1000.0 / Stopwatch.Frequency));

        public int ScalePoolCap(int baseCap, int minCap, bool isWeather)
        {
            if (baseCap <= 0) return 0;
            var mult = (isWeather ? WeatherDensityScale : VfxParticleScale) * VfxBudgetThrottle;
            return Math.Clamp((int)MathF.Round(baseCap * mult), Math.Min(minCap, baseCap), baseCap);
        }

        public bool IsPointVisible(Vector3 worldPos, float radius = 0f) => _cullSnapshot.IsPointVisible(worldPos, radius);
        public void SetCullSnapshot(in VfxCullSnapshot snapshot) => _cullSnapshot = snapshot;

        private void CacheManagedVfxChildren(Node3D container)
        {
            if (container == null) return;
            var count = container.GetChildCount();
            for (var i = 0; i < count && _managedVfxCount < _managedVfxNodes.Length; i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi) continue;
                mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                mmi.VisibilityRangeEnd = VfxCullDistanceM;
                _managedVfxNodes[_managedVfxCount++] = mmi;
            }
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

        private void SlewMultipliers(float dt)
        {
            var idx = (int)CurrentTier;
            ShadowDistanceScale = MoveSmooth(ShadowDistanceScale, TierShadowScale[idx], dt, 0.08f);
            VfxParticleScale = MoveSmooth(VfxParticleScale, TierVfxScale[idx], dt, 0.08f);
            WeatherDensityScale = MoveSmooth(WeatherDensityScale, TierWeatherScale[idx], dt, 0.08f);
            FarCullDistanceM = MoveSmooth(FarCullDistanceM, TierFarCullM[idx], dt, 24f);
            VfxCullDistanceM = MathF.Min(MaxVfxCullDistanceM, MoveSmooth(VfxCullDistanceM, TierVfxCullM[idx], dt, 4f));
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
            if (cam == null || !GodotObject.IsInstanceValid(cam))
            {
                _cullSnapshot = VfxCullSnapshot.CreateFallback(camCtrl?.TargetXZ ?? Vector2.Zero, VfxCullDistanceM);
                return;
            }
            if (cam.IsInsideTree())
            {
                var sz = cam.GetViewport()?.GetVisibleRect().Size ?? Vector2.Zero;
                if (sz.Y > 1f) _cachedAspect = sz.X / sz.Y;
            }
            var xf = cam.GlobalTransform;
            var tanY = MathF.Tan(Mathf.DegToRad(Math.Clamp(cam.Fov, 20f, 120f) * 0.5f));
            _cullSnapshot = new VfxCullSnapshot(xf.Origin, -xf.Basis.Z, xf.Basis.X, xf.Basis.Y, VfxCullDistanceM, tanY, tanY * _cachedAspect, true);
        }

        private void ApplyToSceneNodes()
        {
            if (_sunLight != null && GodotObject.IsInstanceValid(_sunLight))
            {
                var targetShadow = Math.Clamp(_baseShadowDistance * ShadowDistanceScale, 90f, _baseShadowDistance);
                if (MathF.Abs(targetShadow - _lastAppliedShadowDist) >= 1.5f) { _sunLight.DirectionalShadowMaxDistance = targetShadow; _lastAppliedShadowDist = targetShadow; }
            }
            if (_stormRain != null && GodotObject.IsInstanceValid(_stormRain))
            {
                var targetRatio = Math.Clamp(WeatherDensityScale * VfxBudgetThrottle, 0.20f, 1.0f);
                if (MathF.Abs(targetRatio - _lastAppliedRainRatio) >= 0.02f) { _stormRain.AmountRatio = targetRatio; _lastAppliedRainRatio = targetRatio; }
            }
            if (MathF.Abs(VfxCullDistanceM - _lastAppliedVfxCull) < 1.0f) return;
            _lastAppliedVfxCull = VfxCullDistanceM;
            if (_stormRain != null && GodotObject.IsInstanceValid(_stormRain)) _stormRain.VisibilityRangeEnd = VfxCullDistanceM;
            for (var i = 0; i < _managedVfxCount; i++)
                if (_managedVfxNodes[i] != null && GodotObject.IsInstanceValid(_managedVfxNodes[i])) _managedVfxNodes[i].VisibilityRangeEnd = VfxCullDistanceM;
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
                            && gov.ShadowDistanceScale >= 0.99f && gov.VfxParticleScale >= 0.99f;

            var maxJump = 0f;
            for (var i = 0; i < 40; i++)
            {
                var prevShadow = gov.ShadowDistanceScale;
                gov.SampleFrame(0.025f);
                maxJump = MathF.Max(maxJump, MathF.Abs(gov.ShadowDistanceScale - prevShadow));
            }
            spikeP95 = gov.P95FrameMs;
            var degradedOk = gov.CurrentTier >= FrameBudgetTier.Performance && maxJump <= 0.085f
                             && gov.ShadowDistanceScale < 0.85f && gov.VfxParticleScale < 0.78f
                             && gov.WeatherDensityScale < 0.75f && gov.FarCullDistanceM < 450f;

            for (var i = 0; i < 160; i++) gov.SampleFrame(0.012f);
            var recoveredOk = gov.CurrentTier == FrameBudgetTier.Nominal && gov.ShadowDistanceScale > 0.85f;

            gov.BeginVfxBudgetFrame();
            var steadyGateOk = gov.TryConsumeVfxBudget(0.8f, false) && gov.TryConsumeVfxBudget(0.6f, false) && !gov.TryConsumeVfxBudget(0.2f, false);
            return nominalOk && degradedOk && recoveredOk && steadyGateOk;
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
