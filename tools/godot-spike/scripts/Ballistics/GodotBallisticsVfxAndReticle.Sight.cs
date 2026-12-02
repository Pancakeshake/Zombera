// GodotBallisticsVfxAndReticle.Sight.cs — W11-C3 (#212638): gun-tip tactical aim sight.
// A razor-thin translucent crimson-amber beam from the live MuzzleSocket 3D tip to the 3D aim
// point, a muzzle pip, and a minimalist target ring at the aim end. Hidden whenever the HUD is.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBallisticsVfxAndReticle
    {
        private static readonly Color ColSight = new(0.95f, 0.42f, 0.20f, 0.55f);
        private MeshInstance3D _sightBeam, _sightRing, _sightPip;

        public bool AimSightActive { get; private set; }
        public Vector3 AimSightOrigin { get; private set; }

        private void BuildAimSight()
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = ColSight, EmissionEnabled = true, Emission = ColSight, EmissionEnergyMultiplier = 2.0f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            };
            _sightBeam = new MeshInstance3D { Name = "BallisticsAimSightBeam", Visible = false, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = new BoxMesh { Size = new Vector3(0.008f, 0.008f, 1f) } };
            _sightRing = new MeshInstance3D { Name = "BallisticsAimSightRing", Visible = false, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = new TorusMesh { InnerRadius = 0.11f, OuterRadius = 0.14f, Rings = 20, RingSegments = 8 } };
            _sightPip = new MeshInstance3D { Name = "BallisticsAimSightPip", Visible = false, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = new SphereMesh { Radius = 0.02f, Height = 0.04f, RadialSegments = 6, Rings = 3 } };
            _vfxRoot.AddChild(_sightBeam); _vfxRoot.AddChild(_sightRing); _vfxRoot.AddChild(_sightPip);
        }

        public void UpdateAimSight(Vector3 muzzleTip, Vector3 aimPoint, bool show, bool bypassGateForSelfTest = false)
        {
            if (!show || (!bypassGateForSelfTest && (ReticleHardHidden(out var rts) || rts))) { HideAimSight(); return; }
            AimSightActive = true; AimSightOrigin = muzzleTip;
            if (_sightBeam == null) return; // headless/no-scene self-test: logical state only
            var delta = aimPoint - muzzleTip;
            var len = MathF.Max(0.1f, delta.Length());
            var basis = AlignZBasis(delta / len);
            _sightBeam.GlobalTransform = new Transform3D(basis * Basis.FromScale(new Vector3(1f, 1f, len)), (muzzleTip + aimPoint) * 0.5f);
            _sightRing.GlobalTransform = new Transform3D(basis, aimPoint);
            _sightPip.GlobalPosition = muzzleTip;
            _sightBeam.Visible = _sightRing.Visible = _sightPip.Visible = true;
        }

        public void HideAimSight()
        {
            AimSightActive = false;
            if (_sightBeam != null) _sightBeam.Visible = false;
            if (_sightRing != null) _sightRing.Visible = false;
            if (_sightPip != null) _sightPip.Visible = false;
        }

        // Shared with SyncReticleVisibility: the sight and crosshair hide under the same conditions.
        private bool ReticleHardHidden(out bool rts)
        {
            rts = false;
            if (_host == null) return false;
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            rts = _host.CameraController?.ControlMode == GodotCameraControlMode.RtsTactical;
            return _host.IsQaHudHidden || !_host.IsHudVisible || pt?.IsMenuActive == true
                || (pt?.CrimsonUi != null && pt.CrimsonUi.ActivePanelIndex >= 0)
                || pt?.DriveController?.IsActive == true;
        }
    }
}
