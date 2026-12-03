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
        private static readonly Color SmokeDarkSoot = new(0.25f, 0.22f, 0.20f, 0.54f);
        private static readonly Color SmokeLightGray = new(0.46f, 0.45f, 0.44f, 0.14f);
        private static readonly Color SmokeRainSteam = new(0.72f, 0.77f, 0.82f, 0.36f);
        private static readonly Color EmberWhiteHot = new(1.00f, 0.94f, 0.60f, 0.98f);
        private static readonly Color EmberBright = new(1.00f, 0.62f, 0.14f, 0.96f);
        private static readonly Color EmberDim = new(0.92f, 0.22f, 0.05f, 0.36f);
        private static readonly Color CharSoot = new(0.06f, 0.05f, 0.05f, 0.78f);
        private static readonly Color CharGlowEmber = new(0.86f, 0.26f, 0.05f, 0.58f);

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
        private float _flamePivotHeight;
        private GodotFireContactVfx _contactEvents;
        internal GodotFireContactVfx ContactEvents => _root?.IsInsideTree() == true
            ? _contactEvents ??= new GodotFireContactVfx(_root, _flamesNode.MaterialOverride as ShaderMaterial) : null;

        public int ActiveFlameInstances => _flamesMm?.VisibleInstanceCount ?? 0;
        public int ActiveSmokeInstances => _smokeMm?.VisibleInstanceCount ?? 0;
        public int ActiveEmberInstances => _embersMm?.VisibleInstanceCount ?? 0;
        public int ActiveCharInstances => _charMm?.VisibleInstanceCount ?? 0;
        public float LastWindSmokeDriftMeters { get; private set; }
        public float LastEmberFlickerSpan { get; private set; }
        public int LastRainSteamInstances { get; private set; }
        public float MaxScorchAlphaSeen { get; private set; }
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
            VefectsFlipbookBound = false;
            _flamePivotHeight = 0.54f;
            _root = new Node3D { Name = "FireVfxBatchRoot" };
            parent?.AddChild(_root);

            var flameMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            var smokeMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, Roughness = 0.96f };
            var emberMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled };
            var charMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/fire_scorch.gdshader") };

            (_flamesNode, _flamesMm) = CreateBatch("FireFlamesBatch", MaxFlames, new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.36f, Height = 1.25f, RadialSegments = 6, Rings = 1 }, flameMat, customData: true);
            (_smokeNode, _smokeMm) = CreateBatch("FireSmokeBatch", MaxSmoke, new SphereMesh { Radius = 0.45f, Height = 0.90f, RadialSegments = 8, Rings = 5 }, smokeMat, customData: true);
            (_embersNode, _embersMm) = CreateBatch("FireEmbersBatch", MaxEmbers, new BoxMesh { Size = new Vector3(0.06f, 0.09f, 0.06f) }, emberMat);
            (_charNode, _charMm) = CreateBatch("FireCharDecalsBatch", MaxCharDecals, new PlaneMesh { Size = Vector2.One }, charMat);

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
                fireMat.SetShaderParameter("tint_color", Colors.White);
                fireMat.SetShaderParameter("emission_boost", 1.85f);
                fireMat.SetShaderParameter("fps", 6.5f);
                fireMat.SetShaderParameter("soft_fade_dist", 0.22f);
                _flamesMm.Mesh = new QuadMesh { Size = new Vector2(1.95f, 2.10f), CenterOffset = new Vector3(0f, 1.05f, 0f) };
                _flamesNode.MaterialOverride = fireMat;
                _flamePivotHeight = 0f;
                boundAny = true;
            }
            if (smokeMat?.Shader != null)
            {
                smokeMat.SetShaderParameter("tint_color", Colors.White);
                smokeMat.SetShaderParameter("soft_fade_dist", 0.65f);
                _smokeMm.Mesh = new QuadMesh { Size = new Vector2(2.50f, 2.50f) };
                _smokeNode.MaterialOverride = smokeMat;
                boundAny = true;
            }
            VefectsFlipbookBound = boundAny;
        }

        public void Sync(
            float clockSec, IReadOnlyList<FireCell> cells, CharDecalRecord[] charRing, int charCount,
            ActiveMolotov[] molotovs, in SuppressionStreamState suppression, Vector2 windDir, Vector2 cameraXZ,
            float rain01 = 0f, float windStrength = 1.0f)
        {
            if (_root == null) return;
            var dt = _lastSyncClockSec > 0f ? Math.Clamp(clockSec - _lastSyncClockSec, 0f, 0.35f) : 0.016f;
            _lastSyncClockSec = clockSec;
            SyncFlamesSmokeEmbers(clockSec, cells, charRing, charCount, windDir, rain01, windStrength);
            SyncCharDecals(clockSec, charRing, charCount);
            SyncPooledLights(clockSec, cells, cameraXZ, rain01);
            SyncMolotovsAndSuppression(clockSec, molotovs, in suppression);
            _throwFoamVfx.Sync(dt, clockSec, molotovs, in suppression);
            _contactEvents?.Tick(dt, clockSec);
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
            _contactEvents?.Clear();
            _lastSyncClockSec = 0f;
            LastWindSmokeDriftMeters = 0f;
            LastEmberFlickerSpan = 0f;
            LastRainSteamInstances = 0;
            MaxScorchAlphaSeen = 0f;
        }

        public void Dispose() { _contactEvents = null; _throwFoamVfx.Dispose(); if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree(); _root = null; }

        private (MultiMeshInstance3D, MultiMesh) CreateBatch(string name, int maxCount, Mesh mesh, Material mat, bool customData = false)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = customData, InstanceCount = maxCount, VisibleInstanceCount = 0, Mesh = mesh };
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

        private void SyncFlamesSmokeEmbers(
            float clockSec, IReadOnlyList<FireCell> cells, CharDecalRecord[] charRing, int charCount,
            Vector2 windDir, float rain01, float windStrength)
        {
            int flameIdx = 0, smokeIdx = 0, emberIdx = 0, steamCount = 0;
            float maxDrift = 0f, emberMin = 10f, emberMax = 0f;
            var wStr = Math.Clamp(windStrength, 0.35f, 2.4f);

            for (var c = 0; c < cells.Count; c++)
                EmitCellVisuals(cells[c], clockSec, windDir, rain01, wStr,
                    ref flameIdx, ref smokeIdx, ref emberIdx, ref steamCount, ref maxDrift, ref emberMin, ref emberMax);

            EmitSmolderingCharWisps(clockSec, charRing, charCount, windDir, rain01, wStr, ref smokeIdx, ref steamCount, ref maxDrift);

            LastWindSmokeDriftMeters = maxDrift;
            LastEmberFlickerSpan = emberIdx > 1 ? MathF.Max(0f, emberMax - emberMin) : 0f;
            LastRainSteamInstances = steamCount;
            _flamesMm.VisibleInstanceCount = flameIdx;
            _smokeMm.VisibleInstanceCount = smokeIdx;
            _embersMm.VisibleInstanceCount = emberIdx;
        }

        private void EmitCellVisuals(
            FireCell cell, float clockSec, Vector2 windDir, float rain01, float wStr,
            ref int flameIdx, ref int smokeIdx, ref int emberIdx, ref int steamCount,
            ref float maxDrift, ref float emberMin, ref float emberMax)
        {
            float growth = cell.VisibleGrowth(clockSec);
            var inten = cell.EffectiveIntensity * growth;
            if (inten < 0.03f) return;

            var cellRainDamp = cell.Tuning.Sheltered ? 0f : Math.Clamp(MathF.Max(rain01, cell.State.RainExposure01), 0f, 1f);
            var tongueCount = inten > 0.65f ? 3 : 2;
            for (var t = 0; t < tongueCount && flameIdx < MaxFlames; t++)
                WriteFlameInstance(flameIdx++, cell, t, inten, clockSec, windDir, cellRainDamp, wStr, growth);

            var smokeCount = (inten > 0.50f || cellRainDamp > 0.35f) ? 3 : 2;
            for (var s = 0; s < smokeCount && smokeIdx < MaxSmoke; s++)
            {
                var drift = WriteSmokeInstance(smokeIdx++, cell, s, inten, clockSec, windDir, cellRainDamp, wStr, ref steamCount);
                if (drift > maxDrift) maxDrift = drift;
            }

            var emberCount = cellRainDamp > 0.70f ? 1 : (inten > 0.45f ? 3 : 2);
            for (var e = 0; e < emberCount && emberIdx < MaxEmbers; e++)
            {
                var fl = WriteEmberInstance(emberIdx++, cell, e, inten, clockSec, windDir, wStr);
                if (fl < emberMin) emberMin = fl;
                if (fl > emberMax) emberMax = fl;
            }
        }

        private void WriteFlameInstance(
            int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir, float rainDamp, float windStrength, float growth)
        {
            var p = cell.SeedPhase + sub * 2.13f;
            var flicker = 0.89f + 0.09f * MathF.Sin(clockSec * 6.8f + p * 3.1f) + 0.05f * MathF.Sin(clockSec * 12.4f + p * 1.7f);
            var crouch = 1f - 0.50f * rainDamp;
            var tongueShape = MathF.Sin(p * 3.71f);
            var hScale = (0.55f + 1.35f * inten) * flicker * crouch * (sub == 0 ? 0.93f : 0.67f) * (1f + 0.32f * tongueShape);
            var wScale = (0.76f + 0.71f * inten) * (1f - 0.18f * tongueShape);
            hScale *= growth; wScale *= MathF.Sqrt(growth);
            var ox = MathF.Cos(p) * (sub == 0 ? 0.32f : 0.79f) * growth;
            var oz = MathF.Sin(p) * (sub == 0 ? 0.32f : 0.79f) * growth;
            var lean = (0.22f + 0.09f * MathF.Sin(clockSec * 4.4f + p)) * windStrength;
            var basis = new Basis(Vector3.Right * wScale, new Vector3(windDir.X * lean, 1f, windDir.Y * lean) * hScale, Vector3.Back * wScale);
            var pos = new Vector3(cell.WorldX + ox, cell.WorldY + 0.025f + _flamePivotHeight * hScale, cell.WorldZ + oz);
            _flamesMm.SetInstanceTransform(idx, new Transform3D(basis, pos));
            _flamesMm.SetInstanceCustomData(idx, new Color(Mathf.PosMod(p / Mathf.Tau, 1f), 0f, 0f));

            var grad = sub == 0 ? FlameCoreYellow.Lerp(FlameMidOrange, 0.32f + 0.35f * rainDamp) : FlameMidOrange.Lerp(FlameOuterCrimson, 0.52f + 0.25f * rainDamp);
            grad.A = Math.Clamp(grad.A * (0.45f + 0.55f * inten) * (1f - 0.30f * rainDamp), 0.12f, 0.96f);
            _flamesMm.SetInstanceColor(idx, grad.SrgbToLinear());
        }

        private float WriteSmokeInstance(
            int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir,
            float rainDamp, float windStrength, ref int steamCount)
        {
            var cycle = (clockSec * 0.26f + cell.SeedPhase * 0.17f + sub * 0.333f) % 1f;
            var rise = 0.90f + cycle * (5.8f - 1.2f * rainDamp);
            var drift = cycle * (2.6f + 3.2f * windStrength) * (0.45f + 0.55f * cycle);
            var curl = MathF.Sin(clockSec * 1.9f + cell.SeedPhase + sub * 2.1f) * (0.28f + 0.65f * cycle);
            var crossX = -windDir.Y * curl;
            var crossZ = windDir.X * curl;
            var sc = (0.85f + cycle * 1.75f) * (0.75f + 0.55f * MathF.Max(inten, rainDamp * 0.7f));
            var pos = new Vector3(cell.WorldX + windDir.X * drift + crossX, cell.WorldY + rise, cell.WorldZ + windDir.Y * drift + crossZ);
            _smokeMm.SetInstanceTransform(idx, new Transform3D(Basis.Identity.Scaled(new Vector3(sc, sc * 0.86f, sc)), pos));
            _smokeMm.SetInstanceCustomData(idx, new Color(Mathf.PosMod(cell.SeedPhase / Mathf.Tau + sub * 0.382f, 1f), cycle, 0f));

            var sootCol = SmokeDarkSoot.Lerp(SmokeLightGray, cycle);
            var col = rainDamp > 0.20f ? sootCol.Lerp(SmokeRainSteam, Math.Clamp(rainDamp * 0.92f, 0f, 0.92f)) : sootCol;
            if (rainDamp > 0.35f) steamCount++;
            col.A = Mathf.SmoothStep(0f, 0.12f, cycle) * (1f - Mathf.SmoothStep(0.48f, 1f, cycle)) * (0.78f * inten + 0.34f * rainDamp);
            _smokeMm.SetInstanceColor(idx, col.SrgbToLinear());
            return drift;
        }

        private void EmitSmolderingCharWisps(
            float clockSec, CharDecalRecord[] charRing, int charCount, Vector2 windDir,
            float rain01, float windStrength, ref int smokeIdx, ref int steamCount, ref float maxDrift)
        {
            var vis = Math.Min(charCount, MaxCharDecals);
            for (var i = 0; i < vis && smokeIdx < MaxSmoke; i++)
            {
                var d = charRing[i];
                if (!d.Active || d.SmolderSec <= 0.05f) continue;
                var smolderAlpha = Math.Clamp(d.SmolderSec / 4.0f, 0f, 1f);
                var cycle = (clockSec * 0.38f + i * 0.29f) % 1f;
                var drift = cycle * (1.8f + 2.4f * windStrength);
                if (drift > maxDrift) maxDrift = drift;
                var pos = new Vector3(d.X + windDir.X * drift, d.Y + 0.35f + cycle * 3.1f, d.Z + windDir.Y * drift);
                var sc = (0.42f + cycle * 1.35f) * (0.65f + 0.35f * smolderAlpha);
                _smokeMm.SetInstanceTransform(smokeIdx, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.80f, sc)), pos));
                _smokeMm.SetInstanceCustomData(smokeIdx, new Color(d.YawRad / Mathf.Tau, cycle, 0f));
                var col = rain01 > 0.30f ? SmokeRainSteam : SmokeLightGray;
                if (rain01 > 0.30f) steamCount++;
                col.A = Mathf.SmoothStep(0f, 0.14f, cycle) * (1f - cycle) * smolderAlpha * 0.46f;
                _smokeMm.SetInstanceColor(smokeIdx, col.SrgbToLinear());
                smokeIdx++;
            }
        }

        private float WriteEmberInstance(int idx, FireCell cell, int sub, float inten, float clockSec, Vector2 windDir, float windStrength)
        {
            var cycle = (clockSec * 0.68f + cell.SeedPhase * 0.31f + sub * 0.37f) % 1f;
            var swirl = clockSec * 5.2f + cell.SeedPhase + sub * 2.1f;
            var radius = 0.22f + cycle * 1.35f;
            var flicker = Math.Clamp(
                0.56f + 0.28f * MathF.Sin(clockSec * 17.3f + cell.SeedPhase + sub * 3.7f)
                + 0.18f * MathF.Sin(clockSec * 31.7f + cell.SeedPhase * 2.3f + sub * 1.9f), 0.18f, 1.15f);
            var drift = cycle * (2.2f + 1.8f * windStrength);
            var pos = new Vector3(
                cell.WorldX + MathF.Cos(swirl) * radius + windDir.X * drift,
                cell.WorldY + 0.55f + cycle * 5.6f,
                cell.WorldZ + MathF.Sin(swirl) * radius + windDir.Y * drift);
            var sc = (0.55f + (1f - cycle) * 0.85f) * (0.65f + 0.45f * flicker);
            var stretchY = sc * (1.45f + 0.45f * flicker);
            var tilt = Basis.Identity.Rotated(Vector3.Up, swirl).Rotated(Vector3.Right, 0.16f * windStrength);
            _embersMm.SetInstanceTransform(idx, new Transform3D(tilt * Basis.FromScale(new Vector3(sc, stretchY, sc)), pos));

            var col = flicker > 0.82f
                ? EmberWhiteHot.Lerp(EmberBright, cycle * 0.65f)
                : EmberBright.Lerp(EmberDim, cycle);
            col.A = Math.Clamp((1f - cycle) * inten * flicker, 0.10f, 0.98f);
            _embersMm.SetInstanceColor(idx, col.SrgbToLinear());
            return flicker;
        }

        private void SyncCharDecals(float clockSec, CharDecalRecord[] charRing, int charCount)
        {
            var vis = Math.Min(charCount, MaxCharDecals);
            var written = 0;
            for (var i = 0; i < vis && written < MaxCharDecals; i++)
            {
                var d = charRing[i];
                if (!d.Active) continue;
                var basis = Basis.Identity.Rotated(Vector3.Up, d.YawRad).Scaled(new Vector3(d.Radius * 2f, 1f, d.Radius * 2f));
                _charMm.SetInstanceTransform(written, new Transform3D(basis, new Vector3(d.X, d.Y + 0.03f, d.Z)));
                var col = new Color(CharSoot.R, CharSoot.G, CharSoot.B, d.Alpha01);
                if (d.Alpha01 > MaxScorchAlphaSeen) MaxScorchAlphaSeen = d.Alpha01;
                _charMm.SetInstanceColor(written, col.SrgbToLinear());
                written++;

                if (d.CoreGlow01 > 0.06f && written < MaxCharDecals)
                {
                    var glowPulse = 0.78f + 0.22f * MathF.Sin(clockSec * 6.5f + i * 1.7f);
                    var gRad = d.Radius * 0.92f;
                    var gBasis = Basis.Identity.Rotated(Vector3.Up, d.YawRad + 0.7f).Scaled(new Vector3(gRad, 1f, gRad));
                    _charMm.SetInstanceTransform(written, new Transform3D(gBasis, new Vector3(d.X, d.Y + 0.045f, d.Z)));
                    var gCol = new Color(CharGlowEmber.R, CharGlowEmber.G, CharGlowEmber.B, Math.Clamp(d.CoreGlow01 * glowPulse * 0.72f, 0.05f, 0.76f));
                    _charMm.SetInstanceColor(written, gCol.SrgbToLinear());
                    written++;
                }
            }
            _charMm.VisibleInstanceCount = written;
        }

        private void SyncPooledLights(float clockSec, IReadOnlyList<FireCell> cells, Vector2 cameraXZ, float rain01)
        {
            for (var k = 0; k < MaxFireLights; k++) { _topLightIdx[k] = -1; _topLightScore[k] = -1f; }

            for (var i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var inten = c.EffectiveIntensity * c.VisibleGrowth(clockSec);
                if (inten < 0.08f) continue;
                var dx = c.WorldX - cameraXZ.X; var dz = c.WorldZ - cameraXZ.Y;
                var score = inten / (1f + (dx * dx + dz * dz) * 0.0025f);
                InsertTopLight(i, score);
            }

            var rainDim = 1f - 0.38f * Math.Clamp(rain01, 0f, 1f);
            for (var k = 0; k < MaxFireLights; k++)
            {
                var light = _lights[k];
                if (light == null) continue;
                var idx = _topLightIdx[k];
                if (idx < 0) { light.Visible = false; continue; }
                var c = cells[idx];
                var pulse = 0.78f + 0.16f * MathF.Sin(clockSec * 13.8f + c.SeedPhase) + 0.10f * MathF.Sin(clockSec * 27.4f + c.SeedPhase * 1.9f);
                light.Visible = true;
                light.Position = new Vector3(c.WorldX, c.WorldY + 1.45f, c.WorldZ);
                light.LightColor = new Color(1.0f, Math.Clamp(0.42f + 0.18f * pulse * c.EffectiveIntensity, 0.32f, 0.68f), 0.14f);
                light.LightEnergy = (1.6f + 2.4f * c.EffectiveIntensity) * pulse * rainDim * c.VisibleGrowth(clockSec);
                light.OmniRange = (7.5f + 5.5f * c.EffectiveIntensity) * (0.85f + 0.15f * rainDim);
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
