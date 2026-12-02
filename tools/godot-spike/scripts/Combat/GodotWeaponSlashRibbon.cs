// GodotWeaponSlashRibbon.cs — Pre-allocated zero-GC 3D swept blade-arc slash ribbon renderer.
// Connects [baseWorld -> tipWorld] across the last 6-10 Orch swing-trace samples strictly during
// active melee release windows (releaseStart..releaseEnd), rendering a vivid daylight-legible
// brushed-steel leading edge + deep crimson trailing fade that clears cleanly to invisible at idle.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotWeaponSlashRibbon
    {
        public const int MaxRibbonSamples = 10;
        private const float FadeOutDurationSec = 0.15f;
        private const float MinArcWidthM = 0.15f;
        private const float MaxArcWidthM = 0.22f;
        private const float ActiveSweepEnd01 = 0.80f;

        private readonly Vector3[] _bases = new Vector3[MaxRibbonSamples];
        private readonly Vector3[] _tips = new Vector3[MaxRibbonSamples];

        private ImmediateMesh _mesh;
        private MeshInstance3D _meshNode;
        private int _head;
        private int _count;
        private float _fadeAlpha;
        private bool _isHeavyOrFinisher;
        private bool _hasGeometry;
        private float _lastSampleT = -1f;

        public int ActiveSampleCount => _count;
        public bool IsVisible => _meshNode != null && _meshNode.Visible && _hasGeometry;
        public float FadeAlpha => _fadeAlpha;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _mesh != null) return;
            _mesh = new ImmediateMesh();
            _meshNode = new MeshInstance3D
            {
                Name = "CombatSwingTraceSlashRibbon",
                Mesh = _mesh,
                Visible = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Colors.White,
                    VertexColorUseAsAlbedo = true,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    DisableFog = true
                }
            };
            parent.AddChild(_meshNode);
        }

        public void Clear()
        {
            _count = 0;
            _head = 0;
            _fadeAlpha = 0f;
            _lastSampleT = -1f;
            if (_meshNode != null) _meshNode.Visible = false;
            if (_mesh != null && _hasGeometry)
            {
                _mesh.ClearSurfaces();
                _hasGeometry = false;
            }
        }

        public void SeedReleaseOnset(SwingTraceClip clip, Vector3 actorWorldPos, float actorYawRad, bool isHeavyOrFinisher)
        {
            Clear();
            if (clip == null || clip.ReleaseEnd <= clip.ReleaseStart) return;
            var sinY = MathF.Sin(actorYawRad);
            var cosY = MathF.Cos(actorYawRad);
            var span = clip.ReleaseEnd - clip.ReleaseStart;
            for (var i = 0; i < 3; i++)
            {
                var normT = clip.ReleaseStart + span * (i * 0.035f);
                SampleWorldSegment(clip, normT, actorWorldPos, sinY, cosY, out var bW, out var tW);
                AppendSampleRaw(bW, tW);
            }
            _fadeAlpha = 1f;
            _isHeavyOrFinisher = isHeavyOrFinisher;
            _lastSampleT = clip.ReleaseStart + span * 0.07f;
            RebuildMesh();
        }

        public bool StepActiveSweep(
            SwingTraceClip clip,
            float prevSweep01,
            float curSweep01,
            Vector3 actorWorldPos,
            float actorYawRad,
            bool isHeavyOrFinisher,
            float dt)
        {
            if (clip == null || clip.ReleaseEnd <= clip.ReleaseStart)
            {
                FadeOrClear(dt);
                return false;
            }
            if (curSweep01 >= 1f)
            {
                Clear();
                return false;
            }
            if (curSweep01 > ActiveSweepEnd01)
            {
                _fadeAlpha = Math.Clamp((1f - curSweep01) / (1f - ActiveSweepEnd01), 0f, 1f);
                if (_fadeAlpha <= 0.01f) { Clear(); return false; }
                RebuildMesh();
                return false;
            }

            var span = clip.ReleaseEnd - clip.ReleaseStart;
            var start01 = Math.Clamp(prevSweep01 / ActiveSweepEnd01, 0f, 1f);
            var end01 = Math.Clamp(curSweep01 / ActiveSweepEnd01, 0f, 1f);
            var prevT = clip.ReleaseStart + span * MathF.Max(0.07f, start01);
            var curT = clip.ReleaseStart + span * MathF.Max(0.07f, end01);
            var subSteps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(end01 - start01) * 9f), 1, 4);
            var sinY = MathF.Sin(actorYawRad);
            var cosY = MathF.Cos(actorYawRad);

            for (var s = 1; s <= subSteps; s++)
            {
                var normT = Mathf.Lerp(prevT, curT, s / (float)subSteps);
                SampleWorldSegment(clip, normT, actorWorldPos, sinY, cosY, out var bW, out var tW);
                AppendSampleRaw(bW, tW);
            }

            _fadeAlpha = 1f;
            _isHeavyOrFinisher = isHeavyOrFinisher;
            _lastSampleT = curT;
            RebuildMesh();
            return true;
        }

        public bool StepFromTrace(
            GodotSwingTraceLibrary library,
            string clipId,
            float normalizedT,
            Vector3 actorWorldPos,
            float actorYawRad,
            bool isHeavyOrFinisher,
            float dt)
        {
            if (library == null || !library.TryGetClip(clipId, out var clip))
            {
                FadeOrClear(dt);
                return false;
            }
            return StepFromClip(clip, normalizedT, actorWorldPos, actorYawRad, isHeavyOrFinisher, dt);
        }

        public bool StepFromClip(
            SwingTraceClip clip,
            float normalizedT,
            Vector3 actorWorldPos,
            float actorYawRad,
            bool isHeavyOrFinisher,
            float dt)
        {
            if (clip == null) { FadeOrClear(dt); return false; }
            if (normalizedT < _lastSampleT - 0.15f) Clear();
            _lastSampleT = normalizedT;

            if (!clip.IsInReleaseWindow(normalizedT))
            {
                if (normalizedT < clip.ReleaseStart) Clear();
                else FadeOrClear(dt);
                return false;
            }

            var sinY = MathF.Sin(actorYawRad);
            var cosY = MathF.Cos(actorYawRad);
            SampleWorldSegment(clip, normalizedT, actorWorldPos, sinY, cosY, out var baseWorld, out var tipWorld);
            PushSegment(baseWorld, tipWorld, isHeavyOrFinisher);
            return true;
        }

        public void PushSegment(Vector3 baseWorld, Vector3 tipWorld, bool isHeavyOrFinisher)
        {
            AppendSampleRaw(baseWorld, tipWorld);
            _fadeAlpha = 1f;
            _isHeavyOrFinisher = isHeavyOrFinisher;
            RebuildMesh();
        }

        public void FadeOrClear(float dt)
        {
            if (_count == 0) return;
            _fadeAlpha -= MathF.Max(0f, dt) / FadeOutDurationSec;
            if (_fadeAlpha <= 0.01f) { Clear(); return; }
            RebuildMesh();
        }

        public bool VerifyAllocFree(GodotSwingTraceLibrary library, string clipId)
        {
            if (library == null || !library.TryGetClip(clipId, out var clip)) return false;

            var actorPos = new Vector3(12f, 0f, 8f);
            var defenderPos = new Vector3(12f, 0f, 9.25f);
            RunSweepCycle(library, clip, clipId, actorPos, defenderPos, out _, out _, out _);

            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            RunSweepCycle(library, clip, clipId, actorPos, defenderPos, out var visibleInRelease, out var sweptHit, out var liveSweepOk);
            var afterBytes = GC.GetAllocatedBytesForCurrentThread();
            Clear();

            var idleClean = _count == 0 && !IsVisible;
            return visibleInRelease && sweptHit && liveSweepOk && idleClean && (afterBytes - beforeBytes) == 0;
        }

        private void RunSweepCycle(
            GodotSwingTraceLibrary library, SwingTraceClip clip, string clipId,
            Vector3 actorPos, Vector3 defenderPos,
            out bool visibleInRelease, out bool anyHit, out bool liveSweepOk)
        {
            Clear();
            visibleInRelease = false;
            anyHit = false;
            const int steps = 28;
            var prevT = 0f;
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (float)steps;
                var active = StepFromClip(clip, t, actorPos, 0f, isHeavyOrFinisher: false, dt: 1f / 60f);
                if (active && _count >= 2 && IsVisible) visibleInRelease = true;
                if (library.EvaluateSweptHit(clipId, prevT, t, actorPos, 0f, defenderPos, 0.55f).Hit) anyHit = true;
                prevT = t;
            }

            SeedReleaseOnset(clip, actorPos, 0f, isHeavyOrFinisher: true);
            liveSweepOk = _count >= 2 && IsVisible;
            var prev01 = 0f;
            for (var i = 1; i <= 12; i++)
            {
                var cur01 = i / 12f;
                StepActiveSweep(clip, prev01, cur01, actorPos, 0f, isHeavyOrFinisher: true, dt: 0.55f / 12f);
                prev01 = cur01;
            }
            liveSweepOk = liveSweepOk && _count == 0 && !IsVisible;
        }

        private static void SampleWorldSegment(
            SwingTraceClip clip, float normT, Vector3 actorPos, float sinY, float cosY,
            out Vector3 baseWorld, out Vector3 tipWorld)
        {
            clip.SampleAt(normT, out var baseL, out var tipL);
            if (tipL.Y < 0.28f) tipL.Y = 0.28f;
            if (baseL.Y < 0.32f) baseL.Y = 0.32f;
            var blade = tipL - baseL;
            var len = blade.Length();
            if (len > 1e-4f)
            {
                var w = Math.Clamp(len, MinArcWidthM, MaxArcWidthM);
                tipL = baseL + blade * (w / len);
            }

            baseWorld = GodotSwingTraceLibrary.LocalToWorld(baseL, actorPos, sinY, cosY);
            tipWorld = GodotSwingTraceLibrary.LocalToWorld(tipL, actorPos, sinY, cosY);
        }

        private void AppendSampleRaw(Vector3 baseWorld, Vector3 tipWorld)
        {
            // Teleport/stage-jump guard: a >2.2 m single-frame tip jump resets history so no straight beam stretches.
            if (_count > 0 && tipWorld.DistanceSquaredTo(_tips[(_head - 1 + MaxRibbonSamples) % MaxRibbonSamples]) > 4.84f)
                Clear();
            _bases[_head] = baseWorld;
            _tips[_head] = tipWorld;
            _head = (_head + 1) % MaxRibbonSamples;
            if (_count < MaxRibbonSamples) _count++;
        }

        private void RebuildMesh()
        {
            if (_mesh == null) return;
            if (_hasGeometry) { _mesh.ClearSurfaces(); _hasGeometry = false; }
            if (_count < 2 || _fadeAlpha <= 0.01f)
            {
                if (_meshNode != null) _meshNode.Visible = false;
                return;
            }

            EmitBladeBodySurface();
            EmitSteelEdgeSurface();
            _hasGeometry = true;
            if (_meshNode != null) _meshNode.Visible = true;
        }

        private void EmitBladeBodySurface()
        {
            _mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            var start = (_head - _count + MaxRibbonSamples) % MaxRibbonSamples;
            var denom = MathF.Max(1f, _count - 1);
            var maxTipAlpha = (_isHeavyOrFinisher ? 0.28f : 0.24f) * _fadeAlpha;
            var maxBaseAlpha = (_isHeavyOrFinisher ? 0.22f : 0.18f) * _fadeAlpha;

            for (var i = 0; i < _count; i++)
            {
                var u = i / denom;
                var tailFade = MathF.Pow(u, 1.25f);
                var idx = (start + i) % MaxRibbonSamples;
                var hot = MathF.Max(0f, (u - 0.52f) / 0.48f);

                _mesh.SurfaceSetColor(ResolveBaseColor(tailFade * maxBaseAlpha, _isHeavyOrFinisher));
                _mesh.SurfaceAddVertex(_bases[idx]);
                _mesh.SurfaceSetColor(ResolveTipColor(hot, tailFade * maxTipAlpha, _isHeavyOrFinisher));
                _mesh.SurfaceAddVertex(_tips[idx]);
            }
            _mesh.SurfaceEnd();
        }

        private void EmitSteelEdgeSurface()
        {
            _mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            var start = (_head - _count + MaxRibbonSamples) % MaxRibbonSamples;
            var denom = MathF.Max(1f, _count - 1);
            var edgeAlpha = (_isHeavyOrFinisher ? 0.28f : 0.24f) * _fadeAlpha;

            for (var i = 0; i < _count; i++)
            {
                var u = i / denom;
                var leadFade = MathF.Pow(u, 1.45f);
                var idx = (start + i) % MaxRibbonSamples;
                var tipPt = _tips[idx];
                var innerRim = tipPt.Lerp(_bases[idx], 0.24f);

                _mesh.SurfaceSetColor(new Color(1.08f, 0.22f, 0.20f, 0.44f * leadFade * _fadeAlpha));
                _mesh.SurfaceAddVertex(innerRim);
                _mesh.SurfaceSetColor(new Color(1.92f, 1.96f, 2.04f, edgeAlpha * leadFade));
                _mesh.SurfaceAddVertex(tipPt);
            }
            _mesh.SurfaceEnd();
        }

        private static Color ResolveBaseColor(float alpha, bool isHeavyOrFinisher) =>
            isHeavyOrFinisher
                ? new Color(0.92f, 0.10f, 0.14f, alpha)
                : new Color(0.84f, 0.16f, 0.18f, alpha);

        private static Color ResolveTipColor(float hot01, float alpha, bool isHeavyOrFinisher)
        {
            var r = Mathf.Lerp(1.36f, 1.82f, hot01);
            var g = isHeavyOrFinisher ? Mathf.Lerp(1.24f, 1.72f, hot01) : Mathf.Lerp(1.38f, 1.80f, hot01);
            var b = isHeavyOrFinisher ? Mathf.Lerp(1.28f, 1.80f, hot01) : Mathf.Lerp(1.48f, 1.92f, hot01);
            return new Color(r, g, b, alpha);
        }
    }
}
