// GodotWildlifeAndFishingSystem.Visuals.cs — Lane A12 3D visual feedback for G43:
// (1) Pulsing carcass loot pickup markers (CastShadow=Off, .SrgbToLinear()) until butchered,
// (2) Visible 3D coastal fishing bobber + expanding water ripple ring + 8-droplet bite splash!

using System;
using Godot;

namespace Zombera.GodotSpike.Wildlife
{
    public sealed partial class GodotWildlifeAndFishingSystem
    {
        private const int MaxCarcassMarkers = 16;
        private const int SplashDropletCount = 8;

        private MultiMesh _carcassMarkerMm;
        private Node3D _fishingRoot;
        private Node3D _bobberPivot;
        private MeshInstance3D _rippleRing;
        private StandardMaterial3D _rippleMat;
        private MultiMesh _splashMm;

        private Vector3 _fishBobberPos;
        private float _visualClock;
        private float _ripplePhase;
        private float _splashTimer;
        private bool _wasBiteReady;

        public bool FishingBobberVisible => _fishingRoot != null && _fishingRoot.Visible;
        public int ActiveCarcassMarkerCount { get; private set; }

        private void BuildWildlifeFeedbackVisuals(Aabb worldAabb)
        {
            BuildCarcassMarkerPool(worldAabb);
            BuildCoastalFishingVisuals(worldAabb);
        }

        private void BuildCarcassMarkerPool(Aabb worldAabb)
        {
            _carcassMarkerMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxCarcassMarkers,
                VisibleInstanceCount = 0,
                Mesh = new PrismMesh { Size = new Vector3(0.32f, 0.44f, 0.32f) }
            };
            RenderingServer.MultimeshSetCustomAabb(_carcassMarkerMm.GetRid(), worldAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            };
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = "CarcassLootMarkers",
                Multimesh = _carcassMarkerMm,
                MaterialOverride = mat,
                CustomAabb = worldAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        private void BuildCoastalFishingVisuals(Aabb worldAabb)
        {
            _fishingRoot = new Node3D { Name = "CoastalFishingRig", Visible = false };
            _root.AddChild(_fishingRoot);

            _bobberPivot = new Node3D { Name = "FishingBobber" };
            _fishingRoot.AddChild(_bobberPivot);
            var redMat = new StandardMaterial3D { AlbedoColor = new Color(0.88f, 0.16f, 0.18f), Roughness = 0.35f };
            var whiteMat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.94f, 0.90f), Roughness = 0.40f };
            _bobberPivot.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.09f, Height = 0.16f, RadialSegments = 10, Rings = 6 },
                MaterialOverride = redMat,
                Position = new Vector3(0f, 0.06f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _bobberPivot.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.085f, Height = 0.14f, RadialSegments = 10, Rings = 6 },
                MaterialOverride = whiteMat,
                Position = new Vector3(0f, -0.02f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });

            _rippleMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.86f, 0.95f, 1.00f, 0.65f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            };
            _rippleRing = new MeshInstance3D
            {
                Name = "BobberRippleRing",
                Mesh = new TorusMesh { InnerRadius = 0.22f, OuterRadius = 0.28f, Rings = 6, RingSegments = 18 },
                MaterialOverride = _rippleMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _fishingRoot.AddChild(_rippleRing);

            _splashMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = SplashDropletCount,
                VisibleInstanceCount = 0,
                Mesh = new SphereMesh { Radius = 0.055f, Height = 0.11f, RadialSegments = 6, Rings = 4 }
            };
            RenderingServer.MultimeshSetCustomAabb(_splashMm.GetRid(), worldAabb);
            var splashMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            };
            _fishingRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "FishingBiteSplash",
                Multimesh = _splashMm,
                MaterialOverride = splashMat,
                CustomAabb = worldAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        private void UpdateCarcassMarkers()
        {
            if (_carcassMarkerMm == null) return;
            var idx = 0;
            var pulse = 0.5f + 0.5f * MathF.Sin(_visualClock * 4.5f);
            for (var i = 0; i < _agents.Count && idx < MaxCarcassMarkers; i++)
            {
                var a = _agents[i];
                if (!a.Dead || a.Butchered) continue;
                var rot = new Basis(Vector3.Up, _visualClock * 1.8f + i) * new Basis(Vector3.Right, MathF.PI);
                var pos = a.Pos + new Vector3(0f, 0.85f + pulse * 0.22f, 0f);
                _carcassMarkerMm.SetInstanceTransform(idx, new Transform3D(rot, pos));
                var col = new Color(0.95f, 0.58f + 0.22f * pulse, 0.16f, 0.78f + 0.20f * pulse);
                _carcassMarkerMm.SetInstanceColor(idx, col.SrgbToLinear());
                idx++;
            }
            _carcassMarkerMm.VisibleInstanceCount = idx;
            ActiveCarcassMarkerCount = idx;
        }

        private void UpdateCoastalFishingVisuals(float dt)
        {
            if (_fishingRoot == null) return;
            if (!_fishing)
            {
                if (_fishingRoot.Visible) _fishingRoot.Visible = false;
                _wasBiteReady = false;
                _splashTimer = 0f;
                return;
            }

            if (!_fishingRoot.Visible) _fishingRoot.Visible = true;
            _fishingRoot.Position = new Vector3(_fishBobberPos.X, _seaLevel + 0.02f, _fishBobberPos.Z);

            if (_biteReady && !_wasBiteReady) _splashTimer = 0.65f;
            _wasBiteReady = _biteReady;

            var bobY = _biteReady
                ? -0.11f + MathF.Sin(_visualClock * 24f) * 0.05f
                : MathF.Sin(_visualClock * 3.6f) * 0.028f;
            _bobberPivot.Position = new Vector3(0f, bobY, 0f);
            _bobberPivot.Rotation = new Vector3(_biteReady ? MathF.Sin(_visualClock * 20f) * 0.28f : 0f, 0f, 0f);

            _ripplePhase = (_ripplePhase + dt * (_biteReady ? 2.1f : 0.75f)) % 1f;
            var rScale = 0.75f + _ripplePhase * (_biteReady ? 3.8f : 2.1f);
            _rippleRing.Scale = new Vector3(rScale, 1f, rScale);
            if (_rippleMat != null)
                _rippleMat.AlbedoColor = new Color(0.86f, 0.95f, 1.00f, (1f - _ripplePhase) * (_biteReady ? 0.85f : 0.52f));

            UpdateBiteSplashDroplets(dt);
        }

        private void UpdateBiteSplashDroplets(float dt)
        {
            if (_splashMm == null) return;
            if (_splashTimer <= 0f) { _splashMm.VisibleInstanceCount = 0; return; }
            _splashTimer = MathF.Max(0f, _splashTimer - dt);
            var t = 1f - (_splashTimer / 0.65f);
            for (var i = 0; i < SplashDropletCount; i++)
            {
                var ang = i * (MathF.Tau / SplashDropletCount) + 0.3f;
                var rad = 0.14f + t * 0.62f;
                var h = MathF.Max(0f, 0.52f * t - 0.82f * t * t + 0.28f * t);
                var sc = MathF.Max(0.15f, 1f - t * 0.75f);
                var pos = new Vector3(MathF.Cos(ang) * rad, h, MathF.Sin(ang) * rad);
                _splashMm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(sc, sc, sc)), pos));
                var col = new Color(0.88f, 0.96f, 1.00f, MathF.Max(0.05f, 1f - t));
                _splashMm.SetInstanceColor(i, col.SrgbToLinear());
            }
            _splashMm.VisibleInstanceCount = SplashDropletCount;
        }
    }
}
