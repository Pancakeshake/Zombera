// GodotBallisticsVfxAndReticle.cs — Milestone G35: Zero-GC pooled 3D ballistic VFX
// (50ms muzzle flash OmniLight3D, golden MultiMesh tracers, brass shell casings, impact sparks,
// wall bullet-hole decals with CastShadow=Off & .SrgbToLinear()) + minimal Crimson HUD aim reticle.

using System;
using Godot;
using Zombera.Combat.Firearms;
using Zombera.GodotSpike.ShadersVfx;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed class GodotBallisticsVfxAndReticle
    {
        public const int PoolCapacity = 128;
        private const float MuzzleFlashDurationSec = 0.07f;

        private static readonly Color ColTracer = new(1.00f, 0.86f, 0.44f, 1.0f);
        private static readonly Color ColCasing = new(0.84f, 0.67f, 0.25f, 1.0f);
        private static readonly Color ColSpark = new(1.00f, 0.56f, 0.18f, 1.0f);
        private static readonly Color ColDecalWood = new(0.14f, 0.10f, 0.07f, 0.94f);
        private static readonly Color ColDecalMetal = new(0.18f, 0.20f, 0.23f, 0.96f);
        private static readonly Color ColDecalConcrete = new(0.14f, 0.14f, 0.16f, 0.94f);
        private static readonly Color ColDecalGeneric = new(0.12f, 0.12f, 0.13f, 0.94f);
        private static readonly string[] DecalSurfaceKeys = { "concrete", "metal", "wood", "generic" };
        private const int DecalSurfaceCount = 4;
        private const int PerSurfaceDecalCap = 64;

        private readonly TracerSegment[] _tracers = new TracerSegment[PoolCapacity];
        private readonly ShellCasingParticle[] _casings = new ShellCasingParticle[PoolCapacity];
        private readonly ImpactSparkParticle[] _sparks = new ImpactSparkParticle[PoolCapacity];
        private readonly BulletDecalEntry[] _decals = new BulletDecalEntry[PoolCapacity];
        private readonly MultiMesh[] _decalPools = new MultiMesh[DecalSurfaceCount];
        private readonly MultiMeshInstance3D[] _decalPoolNodes = new MultiMeshInstance3D[DecalSurfaceCount];
        private readonly bool[] _decalPoolTextured = new bool[DecalSurfaceCount];
        private readonly int[] _decalVisScratch = new int[DecalSurfaceCount];
        private readonly GodotBallisticsPenetrationVfx _penVfx = new();

        private ZomberaMain _host;
        private Node3D _vfxRoot;
        private OmniLight3D _muzzleLight;
        private MeshInstance3D _muzzleQuad;
        private MultiMesh _tracerMm, _casingMm, _sparkMm;
        private BallisticsReticleOverlay _reticle;
        private int _tracerCursor, _casingCursor, _sparkCursor, _decalCursor;
        private float _muzzleFlashTimer;
        private bool _decalsDirty;

        public int ActiveTracerCount { get; private set; }
        public int ActiveCasingCount { get; private set; }
        public int ActiveSparkCount { get; private set; }
        public int ActiveDecalCount { get; private set; }
        public bool ReticleReady => _reticle != null;
        public bool IsReloadIndicatorActive => _reticle != null && _reticle.Visible && _reticle.IsReloading;
        public GodotBallisticsPenetrationVfx PenetrationVfx => _penVfx;
        public void SpawnHitmarker() { if (_reticle != null) _reticle.FlashHit(); }
        public bool WarFxBound { get; private set; }

        public void Initialize(ZomberaMain host)
        {
            _host = host; _vfxRoot = new Node3D { Name = "ZomberaBallisticsVfx" }; host.AddChild(_vfxRoot);
            BuildMuzzleFlash();
            _tracerMm = BuildPoolMultiMesh("BallisticsTracers", new BoxMesh { Size = new Vector3(0.014f, 0.014f, 1.0f) }, true, 2.4f);
            _casingMm = BuildPoolMultiMesh("BallisticsCasings", new CylinderMesh { TopRadius = 0.008f, BottomRadius = 0.008f, Height = 0.030f, RadialSegments = 6, Rings = 1 }, false, 0f);
            _sparkMm = BuildPoolMultiMesh("BallisticsSparks", new BoxMesh { Size = new Vector3(0.028f, 0.028f, 0.20f) }, true, 2.2f);
            BuildBulletHolePools();
            _penVfx.Initialize(_vfxRoot);
            if (host?.ShadersVfx != null) BindShaderVfxSuite(host.ShadersVfx);
            MountReticle(host);
        }

        public void BindShaderVfxSuite(GodotShaderVfxSuite suite)
        {
            if (WarFxBound || suite == null || _vfxRoot == null) return;
            var muzzleMat = suite.CreateVefectsFlipbookMaterial("muzzleflash");
            if (_muzzleQuad != null && muzzleMat?.Shader != null)
            {
                _muzzleQuad.Mesh = new QuadMesh { Size = new Vector2(0.58f, 0.58f) };
                _muzzleQuad.MaterialOverride = muzzleMat;
            }
            for (var s = 0; s < DecalSurfaceCount; s++)
            {
                if (_decalPoolNodes[s] == null) continue;
                var holeMat = suite.CreateBulletHoleMaterial(DecalSurfaceKeys[s]);
                if (holeMat == null) continue;
                holeMat.VertexColorUseAsAlbedo = true;
                _decalPoolNodes[s].MaterialOverride = holeMat;
                _decalPoolTextured[s] = holeMat.AlbedoTexture != null;
            }
            WarFxBound = true;
            _decalsDirty = true;
        }

        public void TriggerMuzzleFlash(Vector3 muzzlePos, bool suppressed)
        {
            if (_muzzleLight == null || _muzzleQuad == null) return;
            _muzzleFlashTimer = suppressed ? MuzzleFlashDurationSec * 0.45f : MuzzleFlashDurationSec;
            _muzzleLight.GlobalPosition = muzzlePos; _muzzleLight.LightEnergy = suppressed ? 0.65f : 2.2f; _muzzleLight.Visible = true;
            // Show only the authored WarFX/Vefects flipbook card; the default sphere "orb" stays hidden so the
            // compact pooled MultiMesh starburst (SpawnShotJuice) is the single muzzle flash at the live barrel.
            if (WarFxBound)
            {
                _muzzleQuad.GlobalPosition = muzzlePos; _muzzleQuad.Scale = Vector3.One * (suppressed ? 0.06f : 0.12f); _muzzleQuad.Visible = true;
            }
            else _muzzleQuad.Visible = false;
        }

        public void SpawnTracer(Vector3 start, Vector3 end, bool suppressed)
        {
            var idx = _tracerCursor; _tracerCursor = (_tracerCursor + 1) % PoolCapacity;
            _tracers[idx] = new TracerSegment { Active = true, Start = start, End = end, MaxAgeSec = suppressed ? 0.09f : 0.14f, Color = suppressed ? new Color(0.88f, 0.84f, 0.66f, 0.85f) : ColTracer };
        }

        public void SpawnShellCasing(Vector3 muzzlePos, Vector3 ejectDir, CasingCaliber caliber, float groundY)
        {
            var idx = _casingCursor; _casingCursor = (_casingCursor + 1) % PoolCapacity;
            _casings[idx] = new ShellCasingParticle { Active = true, Pos = muzzlePos, Vel = ejectDir * 2.6f + new Vector3(0f, 1.8f, 0f), YawRad = idx * 0.73f, GroundY = groundY + 0.015f, MaxAgeSec = 3.5f, Caliber = caliber };
        }

        public void SpawnImpactBurst(Vector3 hitPos, Vector3 normal, CoverMaterialKind material)
        {
            var n = normal.LengthSquared() > 1e-4f ? normal.Normalized() : Vector3.Up;
            for (var s = 0; s < 3; s++)
            {
                var idx = _sparkCursor; _sparkCursor = (_sparkCursor + 1) % PoolCapacity;
                var spread = new Vector3(((idx % 5) - 2) * 0.7f, 1.2f + (s * 0.55f), (((idx + s) % 5) - 2) * 0.7f);
                _sparks[idx] = new ImpactSparkParticle { Active = true, Pos = hitPos + n * 0.03f, Vel = n * 3.4f + spread, MaxAgeSec = 0.22f, Color = material == CoverMaterialKind.None ? CT.CrimsonBright : ColSpark };
            }
            if (material == CoverMaterialKind.None) return;
            var dIdx = _decalCursor; _decalCursor = (_decalCursor + 1) % PoolCapacity;
            _decals[dIdx] = new BulletDecalEntry { Active = true, Pos = hitPos + n * 0.018f, Normal = n, Scale = material == CoverMaterialKind.ConcreteWall ? 1.15f : 0.90f, Material = material };
            _decalsDirty = true;
        }

        public void SpawnCoverPenetrationBurst(Vector3 hitPos, Vector3 normal, Vector3 bulletDir, CoverMaterialKind material, bool penetrated) =>
            _penVfx.SpawnCoverBurst(hitPos, normal, bulletDir, material, penetrated);

        public void Update(
            float dt, float coneDeg, string weaponTag, int magRounds, int magCapacity,
            int reserve, bool isReloading, float reloadProgress01, bool isJammed, bool dryFlash)
        {
            if (!WarFxBound && _host?.ShadersVfx != null) BindShaderVfxSuite(_host.ShadersVfx);
            TickMuzzleFlash(dt); TickTracers(dt); TickCasings(dt); TickSparks(dt);
            _penVfx.Tick(dt);
            if (_decalsDirty) FlushDecals();
            if (_reticle == null) return;
            _reticle.UpdateState(coneDeg, weaponTag, magRounds, magCapacity, reserve, isReloading, reloadProgress01, isJammed, dryFlash);
            SyncReticleVisibility();
        }

        public void ClearTransientPools()
        {
            Array.Clear(_tracers, 0, PoolCapacity); Array.Clear(_casings, 0, PoolCapacity);
            Array.Clear(_sparks, 0, PoolCapacity); Array.Clear(_decals, 0, PoolCapacity);
            _penVfx.Clear();
            _decalsDirty = true; _muzzleFlashTimer = 0f;
            ActiveTracerCount = ActiveCasingCount = ActiveSparkCount = ActiveDecalCount = 0;
            if (_tracerMm != null) _tracerMm.VisibleInstanceCount = 0;
            if (_casingMm != null) _casingMm.VisibleInstanceCount = 0;
            if (_sparkMm != null) _sparkMm.VisibleInstanceCount = 0;
            for (var s = 0; s < DecalSurfaceCount; s++) if (_decalPools[s] != null) _decalPools[s].VisibleInstanceCount = 0;
            if (_muzzleLight != null) _muzzleLight.Visible = false;
            if (_muzzleQuad != null) _muzzleQuad.Visible = false;
        }

        public void Dispose()
        {
            _penVfx.Dispose();
            if (_vfxRoot != null && GodotObject.IsInstanceValid(_vfxRoot)) _vfxRoot.QueueFree();
            if (_reticle != null && GodotObject.IsInstanceValid(_reticle)) _reticle.QueueFree();
            _vfxRoot = null; _reticle = null;
        }

        private void BuildMuzzleFlash()
        {
            _muzzleLight = new OmniLight3D
            {
                Name = "BallisticsMuzzleFlashLight", Visible = false, LightEnergy = 0f,
                LightColor = new Color(1.0f, 0.82f, 0.45f, 1.0f), OmniRange = 6.5f, ShadowEnabled = false
            };
            _vfxRoot.AddChild(_muzzleLight);
            var flashMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.90f, 0.55f, 1.0f), EmissionEnabled = true,
                Emission = new Color(1.0f, 0.78f, 0.32f, 1.0f), EmissionEnergyMultiplier = 3.0f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
            _muzzleQuad = new MeshInstance3D
            {
                Name = "BallisticsMuzzleFlashMesh", Visible = false, MaterialOverride = flashMat,
                Mesh = new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 8, Rings = 4 },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _vfxRoot.AddChild(_muzzleQuad);
        }

        private MultiMesh BuildPoolMultiMesh(string name, Mesh mesh, bool unshaded, float emission)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, InstanceCount = PoolCapacity, VisibleInstanceCount = 0, Mesh = mesh
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Roughness = unshaded ? 1.0f : 0.45f, Metallic = unshaded ? 0f : 0.35f,
                ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel
            };
            if (emission > 0f) { mat.EmissionEnabled = true; mat.Emission = ColTracer; mat.EmissionEnergyMultiplier = emission; }
            _vfxRoot.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private void MountReticle(ZomberaMain host)
        {
            _reticle = new BallisticsReticleOverlay();
            var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(_reticle);
            else { var fb = new CanvasLayer { Name = "BallisticsReticleLayer", Layer = 4 }; host.AddChild(fb); fb.AddChild(_reticle); }
            SyncReticleVisibility();
        }

        private void SyncReticleVisibility()
        {
            if (_host == null || _reticle == null) return;
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var rts = _host.CameraController?.ControlMode == GodotCameraControlMode.RtsTactical;
            var hardHidden = _host.IsQaHudHidden || !_host.IsHudVisible || pt?.IsMenuActive == true
                || (pt?.CrimsonUi != null && pt.CrimsonUi.ActivePanelIndex >= 0)
                || pt?.DriveController?.IsActive == true;
            // RTS only hides the crosshair + ammo tag; the lower-center reload bar must still render
            // (Probe 07 unlocks the close-up camera with Mode='rts', which used to hide the whole reticle).
            _reticle.HideCrosshair = rts;
            _reticle.Visible = !hardHidden && (!rts || _reticle.IsReloading);
        }

        private void TickMuzzleFlash(float dt)
        {
            if (_muzzleFlashTimer <= 0f) return;
            _muzzleFlashTimer -= dt;
            if (_muzzleFlashTimer > 0f) { if (_muzzleLight != null) _muzzleLight.LightEnergy = 2.8f * (_muzzleFlashTimer / MuzzleFlashDurationSec); return; }
            _muzzleFlashTimer = 0f;
            if (_muzzleLight != null) { _muzzleLight.Visible = false; _muzzleLight.LightEnergy = 0f; }
            if (_muzzleQuad != null) _muzzleQuad.Visible = false;
        }

        private void TickTracers(float dt)
        {
            var vis = 0;
            for (var i = 0; i < PoolCapacity; i++)
            {
                if (!_tracers[i].Active) continue;
                _tracers[i].AgeSec += dt;
                if (_tracers[i].AgeSec >= _tracers[i].MaxAgeSec) { _tracers[i].Active = false; continue; }
                var delta = _tracers[i].End - _tracers[i].Start;
                var len = MathF.Max(0.15f, delta.Length());
                var fade = 1f - (_tracers[i].AgeSec / _tracers[i].MaxAgeSec);
                var c = new Color(_tracers[i].Color.R * fade, _tracers[i].Color.G * fade, _tracers[i].Color.B * fade, 1f);
                _tracerMm.SetInstanceTransform(vis, new Transform3D(AlignZBasis(delta / len) * Basis.FromScale(new Vector3(1f, 1f, len)), (_tracers[i].Start + _tracers[i].End) * 0.5f));
                _tracerMm.SetInstanceColor(vis, c.SrgbToLinear());
                vis++;
            }
            ActiveTracerCount = vis; _tracerMm.VisibleInstanceCount = vis;
        }

        private void TickCasings(float dt)
        {
            var vis = 0;
            for (var i = 0; i < PoolCapacity; i++)
            {
                if (!_casings[i].Active) continue;
                _casings[i].AgeSec += dt;
                if (_casings[i].AgeSec >= _casings[i].MaxAgeSec) { _casings[i].Active = false; continue; }
                StepCasingPhysics(ref _casings[i], dt);
                var sc = Math.Clamp(CasingSpec.Dimensions(_casings[i].Caliber).LengthMeters / 0.030f, 0.7f, 2.2f);
                _casingMm.SetInstanceTransform(vis, new Transform3D(new Basis(Vector3.Up, _casings[i].YawRad).Scaled(Vector3.One * sc), _casings[i].Pos));
                _casingMm.SetInstanceColor(vis, ColCasing.SrgbToLinear());
                vis++;
            }
            ActiveCasingCount = vis; _casingMm.VisibleInstanceCount = vis;
        }

        private static void StepCasingPhysics(ref ShellCasingParticle c, float dt)
        {
            if (c.Pos.Y <= c.GroundY && c.Vel.Y <= 0f) return;
            c.Vel.Y -= 9.81f * dt; c.Pos += c.Vel * dt; c.YawRad += 11f * dt;
            if (c.Pos.Y >= c.GroundY) return;
            c.Pos.Y = c.GroundY;
            c.Vel = new Vector3(c.Vel.X * 0.35f, MathF.Abs(c.Vel.Y) * 0.25f, c.Vel.Z * 0.35f);
            if (c.Vel.Y < 0.25f) c.Vel = Vector3.Zero;
        }

        private void TickSparks(float dt)
        {
            var vis = 0;
            for (var i = 0; i < PoolCapacity; i++)
            {
                if (!_sparks[i].Active) continue;
                _sparks[i].AgeSec += dt;
                if (_sparks[i].AgeSec >= _sparks[i].MaxAgeSec) { _sparks[i].Active = false; continue; }
                _sparks[i].Vel.Y -= 9.81f * dt; _sparks[i].Pos += _sparks[i].Vel * dt;
                var dir = _sparks[i].Vel.LengthSquared() > 1e-3f ? _sparks[i].Vel.Normalized() : Vector3.Up;
                _sparkMm.SetInstanceTransform(vis, new Transform3D(AlignZBasis(dir), _sparks[i].Pos));
                _sparkMm.SetInstanceColor(vis, _sparks[i].Color.SrgbToLinear());
                vis++;
            }
            ActiveSparkCount = vis; _sparkMm.VisibleInstanceCount = vis;
        }

        private void BuildBulletHolePools()
        {
            var quad = new QuadMesh { Size = new Vector2(0.16f, 0.16f) };
            for (var s = 0; s < DecalSurfaceCount; s++)
            {
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true, InstanceCount = PerSurfaceDecalCap, VisibleInstanceCount = 0, Mesh = quad
                };
                var mat = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = s == 1 ? 0.42f : 0.86f
                };
                var mmi = new MultiMeshInstance3D
                {
                    Name = $"BallisticsBulletHoles_{DecalSurfaceKeys[s]}", Multimesh = mm,
                    MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                _vfxRoot.AddChild(mmi);
                _decalPools[s] = mm; _decalPoolNodes[s] = mmi; _decalPoolTextured[s] = false;
            }
        }

        private void FlushDecals()
        {
            _decalsDirty = false;
            Array.Clear(_decalVisScratch, 0, DecalSurfaceCount);
            var totalVis = 0;
            for (var i = 0; i < PoolCapacity; i++)
            {
                if (!_decals[i].Active) continue;
                var slot = ResolveDecalSurfaceSlot(_decals[i].Material);
                var mm = _decalPools[slot];
                var vis = _decalVisScratch[slot];
                if (mm == null || vis >= PerSurfaceDecalCap) continue;
                var col = _decalPoolTextured[slot] ? Colors.White : ResolveFallbackDecalColor(_decals[i].Material);
                mm.SetInstanceTransform(vis, new Transform3D(AlignZBasis(_decals[i].Normal).Scaled(Vector3.One * _decals[i].Scale), _decals[i].Pos));
                mm.SetInstanceColor(vis, col.SrgbToLinear());
                _decalVisScratch[slot] = vis + 1;
                totalVis++;
            }
            for (var s = 0; s < DecalSurfaceCount; s++)
                if (_decalPools[s] != null) _decalPools[s].VisibleInstanceCount = _decalVisScratch[s];
            ActiveDecalCount = totalVis;
        }

        private static int ResolveDecalSurfaceSlot(CoverMaterialKind mat) => mat switch
        {
            CoverMaterialKind.ConcreteWall => 0,
            CoverMaterialKind.SheetMetal => 1,
            CoverMaterialKind.WoodFence => 2,
            _ => 3
        };

        private static Color ResolveFallbackDecalColor(CoverMaterialKind mat) => mat switch
        {
            CoverMaterialKind.ConcreteWall => ColDecalConcrete,
            CoverMaterialKind.SheetMetal => ColDecalMetal,
            CoverMaterialKind.WoodFence => ColDecalWood,
            _ => ColDecalGeneric
        };

        private static Basis AlignZBasis(Vector3 forward)
        {
            var z = forward.LengthSquared() > 1e-6f ? forward.Normalized() : Vector3.Forward;
            var x = (MathF.Abs(z.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(z).Normalized();
            return new Basis(x, z.Cross(x).Normalized(), z);
        }
    }

    internal sealed partial class BallisticsReticleOverlay : Control
    {
        private float _coneDeg = 2.0f, _reloadProgress01, _hitFlash;
        private const float HitFlashSec = 0.18f;
        private string _weaponTag = "9MM";
        private int _magRounds = 15, _magCap = 15, _reserve = 60;
        private bool _isReloading, _isJammed, _dryFlash;

        public bool IsReloading => _isReloading;
        public float ReloadProgress01 => _reloadProgress01;
        public bool HideCrosshair { get; set; }

        public BallisticsReticleOverlay() { Name = "BallisticsAimReticle"; MouseFilter = MouseFilterEnum.Ignore; SetAnchorsPreset(LayoutPreset.FullRect); }

        public void UpdateState(
            float coneDeg, string weaponTag, int magRounds, int magCap, int reserve,
            bool isReloading, float reloadProgress01, bool isJammed, bool dryFlash)
        {
            _coneDeg = coneDeg; _weaponTag = weaponTag ?? ""; _magRounds = magRounds; _magCap = magCap; _reserve = reserve;
            _isReloading = isReloading; _reloadProgress01 = reloadProgress01; _isJammed = isJammed; _dryFlash = dryFlash;
            if (Visible) QueueRedraw();
        }

        public void FlashHit() => _hitFlash = 1f;
        public override void _Process(double delta)
        {
            if (_hitFlash <= 0f) return;
            _hitFlash = MathF.Max(0f, _hitFlash - (float)delta / HitFlashSec);
            if (Visible) QueueRedraw();
        }

        public override void _Draw()
        {
            var c = GetViewportRect().Size * 0.5f;
            var isMeleeMode = _magCap <= 0 || _magRounds < 0 || string.Equals(_weaponTag, "MELEE", StringComparison.OrdinalIgnoreCase);
            var gap = isMeleeMode ? 7f : Math.Clamp(6f + _coneDeg * 4.8f, 6f, 54f);
            // RTS/close-up: suppress crosshair + ammo tag, but still render the crimson reload arc + bar.
            if (HideCrosshair)
            {
                if (!isMeleeMode && _isReloading) DrawCrimsonReloadArcAndBar(c, gap);
                return;
            }
            var arm = isMeleeMode ? 6f : 9f;
            var stroke = !isMeleeMode && (_isJammed || _dryFlash) ? CT.CrimsonBright : CT.Bone;
            DrawLine(c + new Vector2(-gap - arm, 0f), c + new Vector2(-gap, 0f), stroke, 1.8f, true);
            DrawLine(c + new Vector2(gap, 0f), c + new Vector2(gap + arm, 0f), stroke, 1.8f, true);
            DrawLine(c + new Vector2(0f, -gap - arm), c + new Vector2(0f, -gap), stroke, 1.8f, true);
            DrawLine(c + new Vector2(0f, gap), c + new Vector2(0f, gap + arm), stroke, 1.8f, true);
            DrawCircle(c, 1.8f, CT.CrimsonBright);
            if (!isMeleeMode && _isReloading) DrawCrimsonReloadArcAndBar(c, gap);
            if (_hitFlash > 0f)
            {
                var hc = new Color(CT.CrimsonBright, _hitFlash);
                var d = 7f + (1f - _hitFlash) * 4f;
                DrawLine(c + new Vector2(-d, -d), c + new Vector2(-d * 0.42f, -d * 0.42f), hc, 2f, true);
                DrawLine(c + new Vector2(d, -d), c + new Vector2(d * 0.42f, -d * 0.42f), hc, 2f, true);
                DrawLine(c + new Vector2(-d, d), c + new Vector2(-d * 0.42f, d * 0.42f), hc, 2f, true);
                DrawLine(c + new Vector2(d, d), c + new Vector2(d * 0.42f, d * 0.42f), hc, 2f, true);
            }
            if (ThemeDB.FallbackFont == null) return;
            if (isMeleeMode)
            {
                if (!string.IsNullOrEmpty(_weaponTag))
                    DrawString(ThemeDB.FallbackFont, c + new Vector2(gap + 12f, 5f), _weaponTag, HorizontalAlignment.Left, -1f, 11, CT.Bone);
                return;
            }
            var status = _isJammed ? "JAM [R]" : _magRounds == 0 ? "EMPTY [R]" : $"{_magRounds}/{_reserve}";
            DrawString(ThemeDB.FallbackFont, c + new Vector2(gap + 14f, 5f), $"{_weaponTag} {status}", HorizontalAlignment.Left, -1f, 12, stroke);
        }

        private void DrawCrimsonReloadArcAndBar(Vector2 c, float gap)
        {
            var prog = Math.Clamp(_reloadProgress01, 0f, 1f);
            var ringR = gap + 7f;
            var startA = -Mathf.Pi * 0.5f;
            var endA = startA + Mathf.Tau * prog;
            DrawArc(c, ringR, 0f, Mathf.Tau, 28, new Color(CT.Obsidian.R, CT.Obsidian.G, CT.Obsidian.B, 0.78f), 3.6f, true);
            DrawArc(c, ringR, startA, endA, 24, CT.CrimsonBright, 2.4f, true);
            DrawCircle(c + new Vector2(MathF.Cos(endA) * ringR, MathF.Sin(endA) * ringR), 2.1f, CT.Bone);

            // Compact Crimson reload progress bar neatly below the reticle tag
            const float barW = 156f;
            const float barH = 24f;
            var bx = c.X - barW * 0.5f;
            var by = c.Y * 1.68f;
            DrawRect(new Rect2(bx, by, barW, barH), CT.PanelDeep, true);
            DrawRect(new Rect2(bx, by, barW * prog, barH), CT.CrimsonBright, true);
            DrawRect(new Rect2(bx, by, barW, barH), CT.Hairline, false, 1.5f);
            if (ThemeDB.FallbackFont != null) DrawString(ThemeDB.FallbackFont, new Vector2(bx, by + 17f), $"RELOAD {(int)(prog * 100f)}%", HorizontalAlignment.Center, barW, 13, Colors.White);
        }
    }
}
