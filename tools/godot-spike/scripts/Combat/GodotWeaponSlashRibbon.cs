// GodotWeaponSlashRibbon.cs — Pre-allocated zero-GC 3D swept blade-arc slash ribbon renderer.
// Connects [baseWorld -> tipWorld] across the last 6-10 Orch swing-trace samples strictly during
// active melee release windows (releaseStart..releaseEnd), rendering a semi-transparent metallic
// steel-white to crimson-edged ribbon that fades smoothly to zero alpha at tail and hides at idle.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotWeaponSlashRibbon
    {
        public const int MaxRibbonSamples = 10;
        private const float FadeOutDurationSec = 0.12f;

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
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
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
            if (clip == null)
            {
                FadeOrClear(dt);
                return false;
            }

            if (normalizedT < _lastSampleT - 0.15f)
                Clear();
            _lastSampleT = normalizedT;

            if (!clip.IsInReleaseWindow(normalizedT))
            {
                if (normalizedT < clip.ReleaseStart) Clear();
                else FadeOrClear(dt);
                return false;
            }

            clip.SampleAt(normalizedT, out var baseLocal, out var tipLocal);
            var sinY = MathF.Sin(actorYawRad);
            var cosY = MathF.Cos(actorYawRad);
            var baseWorld = GodotSwingTraceLibrary.LocalToWorld(baseLocal, actorWorldPos, sinY, cosY);
            var tipWorld = GodotSwingTraceLibrary.LocalToWorld(tipLocal, actorWorldPos, sinY, cosY);

            PushSegment(baseWorld, tipWorld, isHeavyOrFinisher);
            return true;
        }

        public void PushSegment(Vector3 baseWorld, Vector3 tipWorld, bool isHeavyOrFinisher)
        {
            _bases[_head] = baseWorld;
            _tips[_head] = tipWorld;
            _head = (_head + 1) % MaxRibbonSamples;
            if (_count < MaxRibbonSamples) _count++;

            _fadeAlpha = 1f;
            _isHeavyOrFinisher = isHeavyOrFinisher;
            RebuildMesh();
        }

        public void FadeOrClear(float dt)
        {
            if (_count == 0) return;
            _fadeAlpha -= MathF.Max(0f, dt) / FadeOutDurationSec;
            if (_fadeAlpha <= 0.01f)
            {
                Clear();
                return;
            }
            RebuildMesh();
        }

        public bool VerifyAllocFree(GodotSwingTraceLibrary library, string clipId)
        {
            if (library == null || !library.TryGetClip(clipId, out var clip)) return false;

            var actorPos = new Vector3(12f, 0f, 8f);
            var defenderPos = new Vector3(12f, 0f, 9.25f);
            RunSweepCycle(library, clip, clipId, actorPos, defenderPos, out _, out _);

            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            RunSweepCycle(library, clip, clipId, actorPos, defenderPos, out var visibleInRelease, out var sweptHit);
            var afterBytes = GC.GetAllocatedBytesForCurrentThread();
            Clear();

            var idleClean = _count == 0 && !IsVisible;
            var allocDelta = afterBytes - beforeBytes;
            return visibleInRelease && sweptHit && idleClean && allocDelta == 0;
        }

        private void RunSweepCycle(
            GodotSwingTraceLibrary library,
            SwingTraceClip clip,
            string clipId,
            Vector3 actorPos,
            Vector3 defenderPos,
            out bool visibleInRelease,
            out bool anyHit)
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
                var hit = library.EvaluateSweptHit(clipId, prevT, t, actorPos, 0f, defenderPos, 0.55f);
                if (hit.Hit) anyHit = true;
                prevT = t;
            }
        }

        private void RebuildMesh()
        {
            if (_mesh == null) return;
            if (_hasGeometry)
            {
                _mesh.ClearSurfaces();
                _hasGeometry = false;
            }
            if (_count < 2 || _fadeAlpha <= 0.01f)
            {
                if (_meshNode != null) _meshNode.Visible = false;
                return;
            }

            _mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            var start = (_head - _count + MaxRibbonSamples) % MaxRibbonSamples;
            var denom = MathF.Max(1f, _count - 1);
            var maxTipAlpha = (_isHeavyOrFinisher ? 0.68f : 0.56f) * _fadeAlpha;
            var maxBaseAlpha = (_isHeavyOrFinisher ? 0.16f : 0.10f) * _fadeAlpha;

            for (var i = 0; i < _count; i++)
            {
                var u = i / denom;
                var tailFade = u * u;
                var idx = (start + i) % MaxRibbonSamples;
                var basePt = _bases[idx];
                var tipPt = _tips[idx];
                var hot = MathF.Max(0f, (u - 0.58f) / 0.42f);

                var baseColor = ResolveBaseColor(tailFade * maxBaseAlpha, _isHeavyOrFinisher);
                var tipColor = ResolveTipColor(hot, tailFade * maxTipAlpha, _isHeavyOrFinisher);

                _mesh.SurfaceSetColor(baseColor);
                _mesh.SurfaceAddVertex(basePt);
                _mesh.SurfaceSetColor(tipColor);
                _mesh.SurfaceAddVertex(tipPt);
            }

            _mesh.SurfaceEnd();
            _hasGeometry = true;
            if (_meshNode != null) _meshNode.Visible = true;
        }

        private static Color ResolveBaseColor(float alpha, bool isHeavyOrFinisher)
        {
            return isHeavyOrFinisher
                ? new Color(0.88f, 0.16f, 0.18f, alpha)
                : new Color(0.76f, 0.22f, 0.24f, alpha);
        }

        private static Color ResolveTipColor(float hot01, float alpha, bool isHeavyOrFinisher)
        {
            var r = Mathf.Lerp(0.92f, 1.00f, hot01);
            var g = isHeavyOrFinisher ? Mathf.Lerp(0.84f, 0.34f, hot01) : Mathf.Lerp(0.95f, 0.56f, hot01);
            var b = isHeavyOrFinisher ? Mathf.Lerp(0.88f, 0.20f, hot01) : Mathf.Lerp(1.00f, 0.44f, hot01);
            return new Color(r, g, b, alpha);
        }
    }
}
