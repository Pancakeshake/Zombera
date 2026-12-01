// GodotFireVfxPool.cs — Milestone G33: Zero-GC batched 3D Fire/Smoke/Ember/Char VFX pool
// (<= 4 MultiMesh draw calls, CastShadow = Off, .SrgbToLinear() on all instance colors)
// plus <= 3 pooled warm OmniLight3D nodes nearest camera (ShadowEnabled = false, <= 0.4 ms GPU).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.ShadersVfx;

namespace Zombera.GodotSpike.Fire
{
    public sealed class GodotFireVfxPool
    {
        public const int MaxFlames = 256;
        public const int MaxSmoke = 192;
        public const int MaxEmbers = 160;
        public const int MaxCharDecals = 128;
        public const int MaxFireLights = 3;
        private const int MaxBottleVisuals = 6;

        private static readonly Color FlameCoreYellow = new(1.00f, 0.88f, 0.34f, 0.92f);
        private static readonly Color FlameMidOrange = new(0.98f, 0.44f, 0.10f, 0.86f);
        private static readonly Color FlameOuterCrimson = new(0.84f, 0.14f, 0.06f, 0.72f);
        private static readonly Color SmokeDarkSoot = new(0.11f, 0.10f, 0.10f, 0.52f);
        private static readonly Color SmokeLightGray = new(0.24f, 0.22f, 0.21f, 0.14f);
        private static readonly Color EmberBright = new(1.00f, 0.64f, 0.16f, 0.96f);
        private static readonly Color EmberDim = new(0.92f, 0.24f, 0.06f, 0.40f);
        private static readonly Color CharSoot = new(0.06f, 0.05f, 0.05f, 0.78f);

        private Node3D _root;
        private MultiMesh _flamesMm, _smokeMm, _embersMm, _charMm;
        private MultiMeshInstance3D _flamesNode, _smokeNode, _embersNode, _charNode;
        private readonly OmniLight3D[] _lights = new OmniLight3D[MaxFireLights];
        private readonly MeshInstance3D[] _bottleNodes = new MeshInstance3D[MaxBottleVisuals];
        private MeshInstance3D _foamConeNode;

        private readonly int[] _topLightIdx = new int[MaxFireLights];
        private readonly float[] _topLightScore = new float[MaxFireLights];
        private readonly GodotFireThrowAndFoamVfx _throwFoamVfx = new();
        private float _lastSyncClockSec;

        public int ActiveFlameInstances => _flamesMm?.VisibleInstanceCount ?? 0;
        public int ActiveSmokeInstances => _smokeMm?.VisibleInstanceCount ?? 0;
        public int ActiveEmberInstances => _embersMm?.VisibleInstanceCount ?? 0;
        public int ActiveCharInstances => _charMm?.VisibleInstanceCount ?? 0;
        public bool VefectsFlipbookBound { get; private set; }
        public GodotFireThrowAndFoamVfx ThrowAndFoamVfx => _throwFoamVfx;

        public bool AllFireLightsShadowless()
        {
            for (var i = 0; i < MaxFireLights; i++)
                if (_lights[i] != null && GodotObject.IsInstanceValid(_lights[i]) && _lights[i].ShadowEnabled)
                    return false;
            return true;
        }

        public void NotifyMolotovImpact(Vector3 center, float impactRadius) =>
            _throwFoamVfx.TriggerMolotovImpactBurst(center, impactRadius);

        public void Initialize(Node3D parent)
        {
            _root = new Node3D { Name = "FireVfxBatchRoot" };
            parent?.AddChild(_root);

            var flameMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            var smokeMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, Roughness = 0.96f };
            var emberMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled };
            var charMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.98f, Metallic = 0f };

            (_flamesNode, _flamesMm) = CreateBatch("FireFlamesBatch", MaxFlames, new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.36f, Height = 1.25f, RadialSegments = 6, Rings = 1 }, flameMat);
            (_smokeNode, _smokeMm) = CreateBatch("FireSmokeBatch", MaxSmoke, new SphereMesh { Radius = 0.45f, Height = 0.90f, RadialSegments = 8, Rings = 5 }, smokeMat);
            (_embersNode, _embersMm) = CreateBatch("FireEmbersBatch", MaxEmbers, new BoxMesh { Size = new Vector3(0.06f, 0.09f, 0.06f) }, emberMat);
            (_charNode, _charMm) = CreateBatch("FireCharDecalsBatch", MaxCharDecals, new CylinderMesh { TopRadius = 0.50f, BottomRadius = 0.50f, Height = 0.03f, RadialSegments = 10, Rings = 1 }, charMat);

            InitLightsAndProps();
            _throwFoamVfx.Initialize(_root);
        }

        public void BindShaderVfxSuite(GodotShaderVfxSuite suite)
        {
            if (VefectsFlipbookBound || suite == null || _flamesNode == null || _smokeNode == null) return;
            var fireMat = suite.CreateVefectsFlipbookMaterial("fire");
            var smokeMat = suite.CreateVefectsFlipbookMaterial("smoke");
            var boundAny = false;
            if (fireMat?.Shader != null)
            {
                fireMat.SetShaderParameter("tint_color", new Color(1.0f, 0.66f, 0.24f, 1.0f));
                fireMat.SetShaderParameter("emission_boost", 2.65f);
                fireMat.SetShaderParameter("soft_fade_dist", 0.55f);
                _flamesMm.Mesh = new QuadMesh { Size = new Vector2(1.15f, 1.45f) };
                _flamesNode.MaterialOverride = fireMat;
                boundAny = true;
            }
            if (smokeMat?.Shader != null)
            {
                smokeMat.SetShaderParameter("tint_color", new Color(0.46f, 0.44f, 0.42f, 0.62f));
                smokeMat.SetShaderParameter("emission_boost", 0.58f);
                smokeMat.SetShaderParameter("soft_fade_dist", 1.05f);
                _smokeMm.Mesh = new QuadMesh { Size = new Vector2(1.40f, 1.40f) };
                _smokeNode.MaterialOverride = smokeMat;
                boundAny = true;
            }
            VefectsFlipbookBound = boundAny;
        }

        public void Sync(float clockSec, IReadOnlyList<FireCell> cells, CharDecalRecord[] charRing, int charCount, ActiveMolotov[] molotovs, in SuppressionStreamState suppression, Vector2 windDir, Vector2 cameraXZ)
        {
            if (_root == null) return;
            var dt = _lastSyncClockSec > 0f ? Math.Clamp(clockSec - _lastSyncClockSec, 0f, 0.35f) : 0.016f;
            _lastSyncClockSec = clockSec;
            SyncFlamesSmokeEmbers(clockSec, cells, windDir);
            SyncCharDecals(charRing, charCount);
            SyncPooledLights(clockSec, cells, cameraXZ);
            SyncMolotovsAndSuppression(clockSec, molotovs, in suppression);
            _throwFoamVfx.Sync(dt, clockSec, molotovs, in suppression);
        }

        public void Clear()
        {
            if (_flamesMm != null) _flamesMm.VisibleInstanceCount = 0;
            if (_smokeMm != null) _smokeMm.VisibleInstanceCount = 0;
            if (_embersMm != null) _embersMm.VisibleInstanceCount = 0;
            if (_charMm != null) _charMm.VisibleInstanceCount = 0;
            for (var i = 0; i < MaxFireLights; i++) if (_lights[i] != null) _lights[i].Visible = false;
            for (var i = 0; i < MaxBottleVisuals; i++) if (_bottleNodes[i] != null) _bottleNodes[i].Visible = false;
            if (_foamConeNode != null) _foamConeNode.Visible = false;
            _throwFoamVfx.Clear();
            _lastSyncClockSec = 0f;
        }

        public void Dispose() { _throwFoamVfx.Dispose(); if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree(); _root = null; }

        private (MultiMeshInstance3D, MultiMesh) CreateBatch(string name, int maxCount, Mesh mesh, Material mat)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = maxCount, VisibleInstanceCount = 0, Mesh = mesh };
            var mmi = new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _root.AddChild(mmi);
            return (mmi, mm);
        }

        private void InitLightsAndProps()
        {
            for (var i = 0; i < MaxFireLights; i++)
            {
                _lights[i] = new OmniLight3D { Name = $"FirePoolLight_{i}", LightColor = new Color(1.0f, 0.48f, 0.16f), LightEnergy = 0f, OmniRange = 11f, OmniAttenuation = 1.6f, ShadowEnabled = false, LightVolumetricFogEnergy = 0f, Visible = false };
                _root.AddChild(_lights[i]);
            }

            var bottleMat = new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.42f, 0.12f), EmissionEnabled = true, Emission = new Color(1.0f, 0.36f, 0.08f), EmissionEnergyMultiplier = 3.2f };
            var bottleMesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.09f, Height = 0.30f, RadialSegments = 8 };
            for (var i = 0; i < MaxBottleVisuals; i++)
            {
                _bottleNodes[i] = new MeshInstance3D { Name = $"MolotovVisual_{i}", Mesh = bottleMesh, MaterialOverride = bottleMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                _root.AddChild(_bottleNodes[i]);
            }

            var foamMat = new StandardMaterial3D { AlbedoColor = new Color(0.88f, 0.94f, 0.98f, 0.38f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _foamConeNode = new MeshInstance3D { Name = "ExtinguisherFoamCone", Mesh = new CylinderMesh { TopRadius = 0.10f, BottomRadius = 1.35f, Height = 5.4f, RadialSegments = 10 }, MaterialOverride = foamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            _root.AddChild(_foamConeNode);
        }

        private void SyncFlamesSmokeEmbers(float clockSec, IReadOnlyList<FireCell> cells, Vector2 windDir)
        {
            int flameIdx = 0, smokeIdx = 0, emberIdx = 0;
            for (var c = 0; c < cells.Count; c++)
            {
                var cell = cells[c];
                var inten = cell.EffectiveIntensity;
                if (inten < 0.03f) continue;

                var tongueCount = inten > 0.65f ? 3 : 2;
                for (var t = 0; t < tongueCount && flameIdx < MaxFlames; t++)
                    WriteFlameInstance(flameIdx++, cell, t, inten, clockSec, windDir);

                var smokeCount = inten > 0.50f ? 2 : 1;
                for (var s = 0; s < smokeCount && smokeIdx < MaxSmoke; s++)
                    WriteSmokeInstance(smokeIdx++, cell, s, inten, clockSec, windDir);

                var emberCount = inten > 0.45f ? 2 : 1;
                for (var e = 0; e < emberCount && emberIdx < MaxEmbers; e++)
                    WriteEmberInstance(emberIdx++, cell, e, inten, clockSec, windDir);
            }

            _flamesMm.VisibleInstanceCount = flameIdx;
            _smokeMm.VisibleInstanceCount = smokeIdx;
            _embersMm.VisibleInstanceCount = emberIdx;
        }

        private void WriteFlameInstance(int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir)
        {
            var p = cell.SeedPhase + sub * 2.13f;
            var flicker = 0.78f + 0.34f * MathF.Sin(clockSec * 12.5f + p * 3.1f);
            var hScale = (0.55f + 1.35f * inten) * flicker * (sub == 0 ? 1.15f : 0.85f);
            var wScale = (0.65f + 0.60f * inten) * (sub == 0 ? 1.0f : 0.78f);
            var ox = sub == 0 ? 0f : MathF.Cos(p) * 0.55f;
            var oz = sub == 0 ? 0f : MathF.Sin(p) * 0.55f;
            var sway = MathF.Sin(clockSec * 8.4f + p) * 0.12f;

            var basis = Basis.Identity.Rotated(Vector3.Up, p).Rotated(Vector3.Right, sway + windDir.Y * 0.14f).Scaled(new Vector3(wScale, hScale, wScale));
            var pos = new Vector3(cell.WorldX + ox + windDir.X * 0.12f, cell.WorldY + 0.56f * hScale, cell.WorldZ + oz + windDir.Y * 0.12f);
            _flamesMm.SetInstanceTransform(idx, new Transform3D(basis, pos));

            var grad = sub == 0 ? FlameCoreYellow.Lerp(FlameMidOrange, 0.35f) : FlameMidOrange.Lerp(FlameOuterCrimson, 0.55f);
            grad.A = Math.Clamp(grad.A * (0.45f + 0.55f * inten), 0.15f, 0.96f);
            _flamesMm.SetInstanceColor(idx, grad.SrgbToLinear());
        }

        private void WriteSmokeInstance(int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir)
        {
            var cycle = (clockSec * 0.24f + cell.SeedPhase * 0.17f + sub * 0.5f) % 1f;
            var rise = 1.1f + cycle * 6.8f;
            var drift = cycle * 3.2f;
            var sc = (0.65f + cycle * 2.15f) * (0.65f + 0.55f * inten);
            var pos = new Vector3(cell.WorldX + windDir.X * drift, cell.WorldY + rise, cell.WorldZ + windDir.Y * drift);
            _smokeMm.SetInstanceTransform(idx, new Transform3D(Basis.Identity.Scaled(new Vector3(sc, sc * 0.88f, sc)), pos));

            var col = SmokeDarkSoot.Lerp(SmokeLightGray, cycle);
            col.A = Math.Clamp((1f - cycle) * 0.52f * inten, 0.04f, 0.56f);
            _smokeMm.SetInstanceColor(idx, col.SrgbToLinear());
        }

        private void WriteEmberInstance(int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir)
        {
            var cycle = (clockSec * 0.62f + cell.SeedPhase * 0.31f + sub * 0.47f) % 1f;
            var swirl = clockSec * 4.5f + cell.SeedPhase + sub * 1.9f;
            var radius = 0.25f + cycle * 1.25f;
            var pos = new Vector3(
                cell.WorldX + MathF.Cos(swirl) * radius + windDir.X * cycle * 2.4f,
                cell.WorldY + 0.6f + cycle * 5.2f,
                cell.WorldZ + MathF.Sin(swirl) * radius + windDir.Y * cycle * 2.4f);
            var sc = 0.65f + (1f - cycle) * 0.75f;
            _embersMm.SetInstanceTransform(idx, new Transform3D(Basis.Identity.Scaled(new Vector3(sc, sc, sc)), pos));

            var col = EmberBright.Lerp(EmberDim, cycle);
            col.A = Math.Clamp((1f - cycle) * inten, 0.08f, 0.98f);
            _embersMm.SetInstanceColor(idx, col.SrgbToLinear());
        }

        private void SyncCharDecals(CharDecalRecord[] charRing, int charCount)
        {
            var vis = Math.Min(charCount, MaxCharDecals);
            var written = 0;
            for (var i = 0; i < vis; i++)
            {
                var d = charRing[i];
                if (!d.Active) continue;
                var basis = Basis.Identity.Rotated(Vector3.Up, d.YawRad).Scaled(new Vector3(d.Radius * 2f, 1f, d.Radius * 2f));
                _charMm.SetInstanceTransform(written, new Transform3D(basis, new Vector3(d.X, d.Y + 0.03f, d.Z)));
                var col = new Color(CharSoot.R, CharSoot.G, CharSoot.B, d.Alpha01);
                _charMm.SetInstanceColor(written, col.SrgbToLinear());
                written++;
            }
            _charMm.VisibleInstanceCount = written;
        }

        private void SyncPooledLights(float clockSec, IReadOnlyList<FireCell> cells, Vector2 cameraXZ)
        {
            for (var k = 0; k < MaxFireLights; k++) { _topLightIdx[k] = -1; _topLightScore[k] = -1f; }

            for (var i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var inten = c.EffectiveIntensity;
                if (inten < 0.08f) continue;
                var dx = c.WorldX - cameraXZ.X; var dz = c.WorldZ - cameraXZ.Y;
                var score = inten / (1f + (dx * dx + dz * dz) * 0.0025f);
                InsertTopLight(i, score);
            }

            for (var k = 0; k < MaxFireLights; k++)
            {
                var light = _lights[k];
                if (light == null) continue;
                var idx = _topLightIdx[k];
                if (idx < 0) { light.Visible = false; continue; }
                var c = cells[idx];
                var pulse = 0.85f + 0.25f * MathF.Sin(clockSec * 14f + c.SeedPhase);
                light.Visible = true;
                light.Position = new Vector3(c.WorldX, c.WorldY + 1.45f, c.WorldZ);
                light.LightEnergy = (1.6f + 2.4f * c.EffectiveIntensity) * pulse;
                light.OmniRange = 7.5f + 5.5f * c.EffectiveIntensity;
            }
        }

        private void InsertTopLight(int cellIdx, float score)
        {
            for (var k = 0; k < MaxFireLights; k++)
            {
                if (score <= _topLightScore[k]) continue;
                for (var j = MaxFireLights - 1; j > k; j--)
                {
                    _topLightScore[j] = _topLightScore[j - 1];
                    _topLightIdx[j] = _topLightIdx[j - 1];
                }
                _topLightScore[k] = score;
                _topLightIdx[k] = cellIdx;
                return;
            }
        }

        private void SyncMolotovsAndSuppression(float clockSec, ActiveMolotov[] molotovs, in SuppressionStreamState suppression)
        {
            for (var i = 0; i < MaxBottleVisuals; i++)
            {
                var node = _bottleNodes[i];
                if (node == null) continue;
                var m = i < molotovs.Length ? molotovs[i] : null;
                node.Visible = m != null && m.Active;
                if (!node.Visible) continue;
                node.Position = m.Position;
                node.Rotation = new Vector3(clockSec * 9f, m.Id * 0.8f, clockSec * 6f);
            }

            if (_foamConeNode == null) return;
            _foamConeNode.Visible = suppression.Active && suppression.RemainingSec > 0f;
            if (!_foamConeNode.Visible) return;
            var dir = suppression.Forward.LengthSquared() > 1e-4f ? suppression.Forward.Normalized() : Vector3.Forward;
            var mid = suppression.Origin + dir * (suppression.RangeMeters * 0.45f);
            _foamConeNode.Position = mid;
            _foamConeNode.LookAt(suppression.Origin + dir * suppression.RangeMeters, Vector3.Up);
            _foamConeNode.RotateObjectLocal(Vector3.Right, Mathf.Pi * 0.5f);
        }
    }
}
