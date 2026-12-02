// GodotBarricadeBoardingSystem.Vfx.cs — Zero-GC MultiMesh rendering for layered wood/metal
// barricade boards, forged iron fasteners, and ballistic wood-splinter/metal-shard debris.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBarricadeBoardingSystem
    {
        private const float GravityMps2 = 15.6f;

        private struct SplinterPiece
        {
            public bool Active;
            public bool Settled;
            public Vector3 Pos;
            public Vector3 Vel;
            public Vector3 Rot;
            public Vector3 Spin;
            public Vector3 Scale;
            public Color Tint;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color WoodIntactA = new(0.54f, 0.39f, 0.24f);
        private static readonly Color WoodIntactB = new(0.47f, 0.33f, 0.19f);
        private static readonly Color WoodChipped = new(0.39f, 0.26f, 0.14f);
        private static readonly Color WoodSplintered = new(0.30f, 0.19f, 0.10f);
        private static readonly Color WoodRawInner = new(0.68f, 0.54f, 0.34f);
        private static readonly Color MetalIntact = new(0.48f, 0.52f, 0.56f);
        private static readonly Color MetalChipped = new(0.38f, 0.40f, 0.43f);
        private static readonly Color MetalSplintered = new(0.28f, 0.27f, 0.26f);
        private static readonly Color IronFastener = new(0.16f, 0.17f, 0.19f);

        private readonly SplinterPiece[] _splinters = new SplinterPiece[MaxSplinters];
        private MultiMesh _woodMm, _metalMm, _fastenerMm, _splinterMm;
        private MultiMeshInstance3D _woodNode, _metalNode, _fastenerNode, _splinterNode;
        private int _splinterCursor;

        private void InitializeVfxBatches()
        {
            (_woodNode, _woodMm) = CreateBatch("BarricadeWoodPlanksMM", MaxBarricades * MaxPlanksPerOpening,
                new BoxMesh { Size = Vector3.One }, roughness: 0.88f, metallic: 0.02f, castShadow: true);
            (_metalNode, _metalMm) = CreateBatch("BarricadeMetalPlatesMM", MaxBarricades * MaxPlanksPerOpening,
                new BoxMesh { Size = Vector3.One }, roughness: 0.44f, metallic: 0.64f, castShadow: true);
            (_fastenerNode, _fastenerMm) = CreateBatch("BarricadeFastenersMM", MaxBarricades * MaxPlanksPerOpening * 4,
                new BoxMesh { Size = new Vector3(0.055f, 0.055f, 0.045f) }, roughness: 0.50f, metallic: 0.72f, castShadow: false);
            (_splinterNode, _splinterMm) = CreateBatch("BarricadeSplinterDebrisMM", MaxSplinters,
                new BoxMesh { Size = Vector3.One }, roughness: 0.86f, metallic: 0.08f, castShadow: false);
        }

        private void ClearVfxState()
        {
            Array.Clear(_splinters, 0, _splinters.Length);
            ActiveSplinterCount = SettledSplinterCount = TotalSplintersSpawned = _splinterCursor = 0;
            _boardsDirty = _splintersDirty = false;
            if (_woodMm != null) _woodMm.VisibleInstanceCount = 0;
            if (_metalMm != null) _metalMm.VisibleInstanceCount = 0;
            if (_fastenerMm != null) _fastenerMm.VisibleInstanceCount = 0;
            if (_splinterMm != null) _splinterMm.VisibleInstanceCount = 0;
        }

        private void UploadBoards()
        {
            _boardsDirty = false;
            if (_woodMm == null || _metalMm == null || _fastenerMm == null) return;
            int wIdx = 0, mIdx = 0, fIdx = 0;

            for (var i = 0; i < MaxBarricades; i++)
            {
                ref var s = ref _slots[i];
                if (!s.Active) continue;
                var active = ComputeActivePlanks(in s);
                if (active <= 0) continue;
                EmitSlotBoards(in s, active, ComputeOuterPlankStage(in s, active), ref wIdx, ref mIdx, ref fIdx);
            }

            _woodMm.VisibleInstanceCount = wIdx;
            _metalMm.VisibleInstanceCount = mIdx;
            _fastenerMm.VisibleInstanceCount = fIdx;
        }

        private void EmitSlotBoards(
            in BarricadeSlot s, int activePlanks, BarricadeDamageStage outerStage,
            ref int wIdx, ref int mIdx, ref int fIdx)
        {
            var frameRot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
            var isMetal = s.Material == BarricadeMaterialKind.ReinforcedMetal;
            var boardLen = s.Width + 0.22f;
            var boardH = Math.Clamp(s.Height * 0.17f, 0.16f, 0.24f);
            var boardThick = isMetal ? 0.045f : 0.068f;

            for (var p = 0; p < activePlanks; p++)
            {
                var stage = p == activePlanks - 1 ? outerStage : BarricadeDamageStage.Intact;
                var yLocal = ComputePlankLocalY(s.Height, p);
                var zLayer = 0.04f + (p & 1) * 0.022f;
                var (dmgRoll, lenScale, hScale, xShift) = GetStageOffsets(stage, boardLen);
                var baseRoll = ComputeBasePlankRoll(p);

                var boardRot = frameRot * Basis.FromEuler(new Vector3(0f, 0f, baseRoll + dmgRoll));
                var worldPos = s.Center + frameRot * new Vector3(xShift, yLocal, zLayer);
                var xf = new Transform3D(boardRot * Basis.FromScale(new Vector3(boardLen * lenScale, boardH * hScale, boardThick)), worldPos);
                var col = ResolveBoardColor(s.Material, stage, p);

                WriteBoardMeshInstance(isMetal, xf, col, ref wIdx, ref mIdx);
                EmitBoardFasteners(in s, frameRot, yLocal, zLayer + boardThick * 0.55f, boardLen * 0.44f, stage, ref fIdx);
            }
        }

        private void WriteBoardMeshInstance(bool isMetal, Transform3D xf, Color col, ref int wIdx, ref int mIdx)
        {
            const int maxCap = MaxBarricades * MaxPlanksPerOpening;
            if (isMetal)
            {
                if (mIdx >= maxCap) return;
                _metalMm.SetInstanceTransform(mIdx, xf);
                _metalMm.SetInstanceColor(mIdx, col.SrgbToLinear());
                mIdx++;
                return;
            }
            if (wIdx >= maxCap) return;
            _woodMm.SetInstanceTransform(wIdx, xf);
            _woodMm.SetInstanceColor(wIdx, col.SrgbToLinear());
            wIdx++;
        }

        private static float ComputeBasePlankRoll(int p)
        {
            var alt = (p & 1) == 0 ? 0.032f : -0.028f;
            return p == 3 ? alt + 0.075f : alt;
        }

        private static (float DmgRoll, float LenScale, float HScale, float XShift) GetStageOffsets(BarricadeDamageStage stage, float boardLen) => stage switch
        {
            BarricadeDamageStage.Splintered => (-0.17f, 0.72f, 0.76f, -boardLen * 0.10f),
            BarricadeDamageStage.Chipped => (0.075f, 0.90f, 1.00f, 0f),
            _ => (0f, 1.00f, 1.00f, 0f)
        };

        private void EmitBoardFasteners(
            in BarricadeSlot s, Basis frameRot, float yLocal, float zFront, float halfSpan,
            BarricadeDamageStage stage, ref int fIdx)
        {
            var cap = MaxBarricades * MaxPlanksPerOpening * 4;
            var rightIntact = stage != BarricadeDamageStage.Splintered;
            for (var side = -1; side <= 1; side += 2)
            {
                if (side > 0 && !rightIntact) continue;
                for (var n = -1; n <= 1; n += 2)
                {
                    if (fIdx >= cap) return;
                    var pos = s.Center + frameRot * new Vector3(side * halfSpan, yLocal + n * 0.045f, zFront);
                    _fastenerMm.SetInstanceTransform(fIdx, new Transform3D(frameRot, pos));
                    _fastenerMm.SetInstanceColor(fIdx, IronFastener.SrgbToLinear());
                    fIdx++;
                }
            }
        }

        private void SpawnSplinterBurst(in BarricadeSlot s, int plankIdx, int count, bool boardSnapped)
        {
            var frameRot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
            var yLocal = ComputePlankLocalY(s.Height, Math.Clamp(plankIdx, 0, MaxPlanksPerOpening - 1));
            var origin = s.Center + frameRot * new Vector3(0f, yLocal, 0.14f);
            var outward = frameRot * Vector3.Back;
            var right = frameRot * Vector3.Right;
            var isMetal = s.Material == BarricadeMaterialKind.ReinforcedMetal;

            var baseOut = boardSnapped ? 2.8f : 1.6f;
            var baseSide = boardSnapped ? 2.1f : 1.3f;
            var baseUp = boardSnapped ? 2.5f : 1.5f;

            for (var i = 0; i < count; i++)
            {
                var slot = _splinterCursor++ % MaxSplinters;
                var ang = slot * 2.39996f + i * 0.53f;
                var lateral = ((i % 7) - 3) * (s.Width * 0.12f);
                var vel = outward * (baseOut + (i % 4) * 0.72f)
                    + right * (MathF.Cos(ang) * baseSide)
                    + Vector3.Up * (baseUp + (i % 3) * 0.65f);
                var (scale, tint) = BuildSplinterStyle(isMetal, boardSnapped, i);

                _splinters[slot] = new SplinterPiece
                {
                    Active = true, Settled = false,
                    Pos = origin + right * lateral, Vel = vel,
                    Rot = new Vector3(i * 0.45f, s.YawRad + ang * 0.3f, i * 0.35f),
                    Spin = new Vector3(6.5f + (i % 3) * 2.1f, 4.2f - (i % 2) * 8.4f, 5.4f),
                    Scale = scale, Tint = tint
                };
                TotalSplintersSpawned++;
            }
            _splintersDirty = true;
        }

        private static (Vector3 Scale, Color Tint) BuildSplinterStyle(bool isMetal, bool boardSnapped, int i)
        {
            var len = boardSnapped ? (0.34f + (i % 4) * 0.14f) : (0.14f + (i % 3) * 0.08f);
            if (isMetal)
                return (new Vector3(len, 0.06f + (i % 2) * 0.04f, 0.022f), (i & 1) == 0 ? MetalIntact : MetalChipped);
            var woodTint = (i % 3) == 0 ? WoodRawInner : ((i & 1) == 0 ? WoodIntactA : WoodChipped);
            return (new Vector3(len, 0.045f + (i % 3) * 0.022f, 0.028f), woodTint);
        }

        private void StepSplinters(float dt)
        {
            var anyMoved = false;
            for (var i = 0; i < _splinters.Length; i++)
            {
                if (!_splinters[i].Active || _splinters[i].Settled) continue;
                anyMoved = true;
                ref var p = ref _splinters[i];
                p.Vel.Y -= GravityMps2 * dt;
                p.Pos += p.Vel * dt;
                p.Rot += p.Spin * dt;

                var gy = (_sampleGroundY != null ? _sampleGroundY(p.Pos.X, p.Pos.Z) : 0f) + p.Scale.Y * 0.5f;
                if (p.Pos.Y <= gy)
                {
                    p.Pos.Y = gy;
                    p.Vel = new Vector3(p.Vel.X * 0.34f, MathF.Abs(p.Vel.Y) * 0.24f, p.Vel.Z * 0.34f);
                    p.Spin *= 0.38f;
                    if (p.Vel.Y < 0.38f && (p.Vel.X * p.Vel.X + p.Vel.Z * p.Vel.Z) < 0.14f)
                    {
                        p.Vel = Vector3.Zero; p.Spin = Vector3.Zero;
                        p.Rot = new Vector3(0f, p.Rot.Y, 0f);
                        p.Settled = true;
                    }
                }
            }
            if (anyMoved) _splintersDirty = true;
        }

        private void UploadSplinters()
        {
            _splintersDirty = false;
            if (_splinterMm == null) return;
            int n = 0, settled = 0;
            for (var i = 0; i < _splinters.Length; i++)
            {
                if (!_splinters[i].Active) continue;
                ref var p = ref _splinters[i];
                if (p.Settled) settled++;
                _splinterMm.SetInstanceTransform(n, new Transform3D(Basis.FromEuler(p.Rot) * Basis.FromScale(p.Scale), p.Pos));
                _splinterMm.SetInstanceColor(n, p.Tint.SrgbToLinear());
                n++;
            }
            ActiveSplinterCount = n;
            SettledSplinterCount = settled;
            _splinterMm.VisibleInstanceCount = n;
        }

        private static float ComputePlankLocalY(float openingHeight, int plankIdx) =>
            -openingHeight * 0.36f + plankIdx * (openingHeight * 0.24f);

        private static Color ResolveBoardColor(BarricadeMaterialKind mat, BarricadeDamageStage stage, int plankIdx)
        {
            if (mat == BarricadeMaterialKind.ReinforcedMetal)
                return stage switch { BarricadeDamageStage.Splintered => MetalSplintered, BarricadeDamageStage.Chipped => MetalChipped, _ => MetalIntact };
            return stage switch
            {
                BarricadeDamageStage.Splintered => WoodSplintered,
                BarricadeDamageStage.Chipped => WoodChipped,
                _ => (plankIdx & 1) == 0 ? WoodIntactA : WoodIntactB
            };
        }

        private (MultiMeshInstance3D, MultiMesh) CreateBatch(
            string name, int capacity, Mesh mesh, float roughness, float metallic, bool castShadow)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mmi = new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic }
            };
            _root.AddChild(mmi);
            return (mmi, mm);
        }

        private static bool IsOff(MultiMeshInstance3D node) =>
            node == null || node.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
    }
}
