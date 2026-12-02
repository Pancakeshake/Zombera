// GodotVfxDecalAndFlipbookPool.cs — Zero-allocation pooled MultiMesh bullet-hole & flipbook decals
// governed by GodotFrameBudgetGovernor (<= 1.5 ms steady / <= 2.5 ms spike, <= 70 m + frustum cull,
// CastShadow = Off, .SrgbToLinear() on all instance colors, Visible = false when idle).

using System;
using System.Diagnostics;
using Godot;

namespace Zombera.GodotSpike.ShadersVfx
{
    public sealed class GodotVfxDecalAndFlipbookPool : IDisposable
    {
        public const int MaxBulletHoleDecals = 64;
        public const int MaxFlipbookDecals = 48;
        private const float BulletHoleBudgetCostMs = 0.025f;
        private const float FlipbookBudgetCostMs = 0.045f;

        private struct BulletHoleSlot
        {
            public Vector3 Pos;
            public Basis Orientation;
            public Color Tint;
            public float Radius;
            public bool Active;
        }

        private struct FlipbookSlot
        {
            public Vector3 Pos;
            public Color Tint;
            public float Scale;
            public float Age;
            public float Life;
            public bool Active;
        }

        private readonly BulletHoleSlot[] _holes = new BulletHoleSlot[MaxBulletHoleDecals];
        private readonly FlipbookSlot[] _flips = new FlipbookSlot[MaxFlipbookDecals];

        private Node3D _root;
        private MultiMesh _holeMm;
        private MultiMesh _flipMm;
        private MultiMeshInstance3D _holeNode;
        private MultiMeshInstance3D _flipNode;

        private int _holeCursor;
        private int _flipCursor;
        private int _activeHoleCount;
        private int _activeFlipCount;
        private int _lastHoleCap = MaxBulletHoleDecals;
        private float _lastCullDistM = GodotFrameBudgetGovernor.MaxVfxCullDistanceM;
        private Vector3 _lastCullCamPos = new(float.NaN, 0f, 0f);
        private Vector3 _lastCullCamFwd = Vector3.Forward;
        private bool _holesDirty;

        public int VisibleBulletHoles => _holeMm?.VisibleInstanceCount ?? 0;
        public int VisibleFlipbooks => _flipMm?.VisibleInstanceCount ?? 0;
        public int ActiveBulletHoleSlots => _activeHoleCount;
        public int ActiveFlipbookSlots => _activeFlipCount;
        public bool IsAttached => _root != null && GodotObject.IsInstanceValid(_root);

        public void Initialize(Node3D parent, StandardMaterial3D bulletHoleMat, ShaderMaterial flipbookMat)
        {
            if (IsAttached || parent == null) return;
            _root = new Node3D { Name = "G48PooledDecalVfx" };
            parent.AddChild(_root);

            var holeMat = bulletHoleMat ?? CreateFallbackHoleMaterial();
            holeMat.VertexColorUseAsAlbedo = true;
            _holeMm = BuildPoolMultiMesh(MaxBulletHoleDecals, new QuadMesh { Size = new Vector2(0.18f, 0.18f) });
            _holeNode = BuildPoolNode("PooledBulletHoleDecals", _holeMm, holeMat);
            _root.AddChild(_holeNode);

            Material flipMat = flipbookMat != null ? flipbookMat : CreateFallbackFlipbookMaterial();
            _flipMm = BuildPoolMultiMesh(MaxFlipbookDecals, new QuadMesh { Size = new Vector2(1.0f, 1.0f) });
            _flipNode = BuildPoolNode("PooledFlipbookDecals", _flipMm, flipMat);
            _root.AddChild(_flipNode);
        }

        public bool SpawnBulletHole(
            Vector3 pos, Vector3 normal, float scale, Color tint,
            GodotFrameBudgetGovernor governor, bool isBurstSpike = false)
        {
            var radius = Math.Clamp(scale, 0.25f, 2.5f) * 0.25f;
            if (governor != null && !governor.IsPointVisible(pos, radius)) return false;
            if (governor != null && !governor.TryConsumeVfxBudget(BulletHoleBudgetCostMs, isBurstSpike)) return false;

            var idx = _holeCursor;
            _holeCursor = (_holeCursor + 1) % MaxBulletHoleDecals;
            if (!_holes[idx].Active) _activeHoleCount++;

            var n = normal.LengthSquared() > 1e-4f ? normal.Normalized() : Vector3.Up;
            var up = MathF.Abs(n.Y) > 0.92f ? Vector3.Forward : Vector3.Up;
            var right = up.Cross(n).Normalized();
            var orthoUp = n.Cross(right).Normalized();
            var clampedScale = Math.Clamp(scale, 0.25f, 2.5f);
            var basis = new Basis(right * clampedScale, orthoUp * clampedScale, n);

            _holes[idx] = new BulletHoleSlot
            {
                Pos = pos + n * 0.015f,
                Orientation = basis,
                Tint = tint,
                Radius = radius,
                Active = true
            };
            _holesDirty = true;
            return true;
        }

        public bool SpawnFlipbook(
            Vector3 pos, float scale, float lifeSec, Color tint,
            GodotFrameBudgetGovernor governor, bool isBurstSpike = false)
        {
            var clampedScale = Math.Clamp(scale, 0.2f, 4.0f);
            if (governor != null && !governor.IsPointVisible(pos, clampedScale * 0.6f)) return false;
            if (governor != null && !governor.TryConsumeVfxBudget(FlipbookBudgetCostMs, isBurstSpike)) return false;

            var idx = _flipCursor;
            _flipCursor = (_flipCursor + 1) % MaxFlipbookDecals;
            if (!_flips[idx].Active) _activeFlipCount++;

            _flips[idx] = new FlipbookSlot
            {
                Pos = pos,
                Tint = tint,
                Scale = clampedScale,
                Age = 0f,
                Life = Math.Clamp(lifeSec, 0.1f, 6.0f),
                Active = true
            };
            return true;
        }

        public void Tick(float dt, GodotFrameBudgetGovernor governor)
        {
            if (_activeHoleCount == 0 && _activeFlipCount == 0 && !_holesDirty)
            {
                HideIfVisible(_holeNode, _holeMm);
                HideIfVisible(_flipNode, _flipMm);
                return;
            }

            var t0 = Stopwatch.GetTimestamp();
            SyncCullRange(governor);
            var holeCap = governor != null ? governor.ScalePoolCap(MaxBulletHoleDecals, 8, isWeather: false) : MaxBulletHoleDecals;
            var flipCap = governor != null ? governor.ScalePoolCap(MaxFlipbookDecals, 4, isWeather: false) : MaxFlipbookDecals;

            if (ShouldRefreshHoles(governor, holeCap))
                RenderBulletHoles(governor, holeCap);

            if (_activeFlipCount > 0)
                RenderFlipbooks(dt, governor, flipCap);
            else
                HideIfVisible(_flipNode, _flipMm);

            governor?.RecordVfxWorkMs(GodotFrameBudgetGovernor.ElapsedMsSince(t0));
        }

        public void Clear()
        {
            Array.Clear(_holes, 0, _holes.Length);
            Array.Clear(_flips, 0, _flips.Length);
            _activeHoleCount = 0;
            _activeFlipCount = 0;
            _holeCursor = 0;
            _flipCursor = 0;
            _holesDirty = false;
            HideIfVisible(_holeNode, _holeMm);
            HideIfVisible(_flipNode, _flipMm);
        }

        public void Dispose()
        {
            Clear();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null;
            _holeNode = null;
            _flipNode = null;
            _holeMm = null;
            _flipMm = null;
        }

        private bool ShouldRefreshHoles(GodotFrameBudgetGovernor governor, int holeCap)
        {
            if (_holesDirty || holeCap != _lastHoleCap) return true;
            if (_activeHoleCount == 0) return false;
            if (governor == null) return false;
            var snap = governor.CullSnapshot;
            if (float.IsNaN(_lastCullCamPos.X)) return true;
            return snap.CamPos.DistanceSquaredTo(_lastCullCamPos) > 1.0f || snap.CamForward.Dot(_lastCullCamFwd) < 0.996f;
        }

        private void RenderBulletHoles(GodotFrameBudgetGovernor governor, int cap)
        {
            _holesDirty = false;
            _lastHoleCap = cap;
            if (governor != null)
            {
                _lastCullCamPos = governor.CullSnapshot.CamPos;
                _lastCullCamFwd = governor.CullSnapshot.CamForward;
            }
            if (_holeMm == null || _holeNode == null) return;

            var visible = 0;
            for (var i = 0; i < MaxBulletHoleDecals && visible < cap; i++)
            {
                if (!_holes[i].Active) continue;
                ref readonly var h = ref _holes[i];
                if (governor != null && !governor.IsPointVisible(h.Pos, h.Radius)) continue;
                _holeMm.SetInstanceTransform(visible, new Transform3D(h.Orientation, h.Pos));
                _holeMm.SetInstanceColor(visible, h.Tint.SrgbToLinear());
                visible++;
            }

            _holeMm.VisibleInstanceCount = visible;
            _holeNode.Visible = visible > 0;
        }

        private void RenderFlipbooks(float dt, GodotFrameBudgetGovernor governor, int cap)
        {
            var clampedDt = Math.Clamp(dt, 0f, 0.2f);
            var visible = 0;
            for (var i = 0; i < MaxFlipbookDecals; i++)
            {
                if (!_flips[i].Active) continue;
                _flips[i].Age += clampedDt;
                if (_flips[i].Age >= _flips[i].Life)
                {
                    _flips[i].Active = false;
                    _activeFlipCount = Math.Max(0, _activeFlipCount - 1);
                    continue;
                }
                if (_flipMm == null || visible >= cap) continue;

                ref readonly var f = ref _flips[i];
                if (governor != null && !governor.IsPointVisible(f.Pos, f.Scale * 0.6f)) continue;
                var t = f.Age / f.Life;
                var s = f.Scale * (0.85f + t * 0.45f);
                var col = new Color(f.Tint.R, f.Tint.G, f.Tint.B, f.Tint.A * (1f - t));
                _flipMm.SetInstanceTransform(visible, new Transform3D(Basis.Identity.Scaled(new Vector3(s, s, s)), f.Pos));
                _flipMm.SetInstanceColor(visible, col.SrgbToLinear());
                visible++;
            }

            if (_flipMm != null) _flipMm.VisibleInstanceCount = visible;
            if (_flipNode != null) _flipNode.Visible = visible > 0;
        }

        private void SyncCullRange(GodotFrameBudgetGovernor governor)
        {
            if (governor == null) return;
            var dist = MathF.Min(GodotFrameBudgetGovernor.MaxVfxCullDistanceM, governor.VfxCullDistanceM);
            if (MathF.Abs(dist - _lastCullDistM) < 1.0f) return;
            _lastCullDistM = dist;
            if (_holeNode != null && GodotObject.IsInstanceValid(_holeNode)) _holeNode.VisibilityRangeEnd = dist;
            if (_flipNode != null && GodotObject.IsInstanceValid(_flipNode)) _flipNode.VisibilityRangeEnd = dist;
        }

        private static void HideIfVisible(MultiMeshInstance3D node, MultiMesh mm)
        {
            if (mm != null && mm.VisibleInstanceCount != 0) mm.VisibleInstanceCount = 0;
            if (node != null && GodotObject.IsInstanceValid(node) && node.Visible) node.Visible = false;
        }

        private static MultiMesh BuildPoolMultiMesh(int cap, Mesh mesh) =>
            new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };

        private static MultiMeshInstance3D BuildPoolNode(string name, MultiMesh mm, Material mat) =>
            new()
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = GodotFrameBudgetGovernor.MaxVfxCullDistanceM,
                Visible = false
            };

        private static StandardMaterial3D CreateFallbackHoleMaterial() =>
            new()
            {
                VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                Roughness = 0.86f
            };

        private static StandardMaterial3D CreateFallbackFlipbookMaterial() =>
            new()
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };

        public static bool RunPoolSelfTest()
        {
            var gov = new GodotFrameBudgetGovernor();
            var pool = new GodotVfxDecalAndFlipbookPool();
            try
            {
                var snap = VfxCullSnapshot.CreateSynthetic(Vector3.Zero, Vector3.Forward, Vector3.Up, 60f, 16f / 9f, GodotFrameBudgetGovernor.MaxVfxCullDistanceM);
                gov.SetCullSnapshot(in snap);
                gov.BeginVfxBudgetFrame();

                var frontHole = pool.SpawnBulletHole(new Vector3(0f, 0f, -20f), Vector3.Up, 1f, Colors.White, gov);
                var farHoleCulled = !pool.SpawnBulletHole(new Vector3(0f, 0f, -75f), Vector3.Up, 1f, Colors.White, gov);
                var backHoleCulled = !pool.SpawnBulletHole(new Vector3(0f, 0f, 10f), Vector3.Up, 1f, Colors.White, gov);
                var frontFlip = pool.SpawnFlipbook(new Vector3(0f, 0f, -25f), 1f, 1.0f, Colors.White, gov);
                var sideFlipCulled = !pool.SpawnFlipbook(new Vector3(45f, 0f, -10f), 1f, 1.0f, Colors.White, gov);

                gov.RecordVfxWorkMs(1.48f);
                var steadyCapEnforced = !pool.SpawnFlipbook(new Vector3(0f, 0f, -18f), 1f, 1.0f, Colors.White, gov, isBurstSpike: false);
                var spikeAllowed = pool.SpawnFlipbook(new Vector3(0f, 0f, -18f), 1f, 1.0f, Colors.White, gov, isBurstSpike: true);
                gov.RecordVfxWorkMs(1.0f);
                var spikeCapEnforced = !pool.SpawnFlipbook(new Vector3(0f, 0f, -18f), 1f, 1.0f, Colors.White, gov, isBurstSpike: true);

                pool.Tick(0.016f, gov);
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 30; i++) pool.Tick(0.016f, gov);
                var allocZero = GC.GetAllocatedBytesForCurrentThread() - before == 0;

                return frontHole && farHoleCulled && backHoleCulled && frontFlip && sideFlipCulled
                       && steadyCapEnforced && spikeAllowed && spikeCapEnforced && allocZero;
            }
            finally
            {
                pool.Dispose();
                gov.Free();
            }
        }
    }
}
