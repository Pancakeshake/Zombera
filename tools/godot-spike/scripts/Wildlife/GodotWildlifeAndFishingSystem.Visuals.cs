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
        private MultiMesh _bobberCrest;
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

            _bobberCrest = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                Mesh = new PlaneMesh { Size = Vector2.One, SubdivideWidth = 12, SubdivideDepth = 12 },
                InstanceCount = 1,
                CustomAabb = new Aabb(new Vector3(-0.7f, -0.4f, -0.7f), new Vector3(1.4f, 0.8f, 1.4f))
            };
            _fishingRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "BobberRippleRing",
                Multimesh = _bobberCrest,
                MaterialOverride = GD.Load<Material>("res://assets/vfx/foot_contact_ripple.tres"),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });

            _splashMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = SplashDropletCount,
                VisibleInstanceCount = 0,
                Mesh = new SphereMesh { Radius = 0.012f, Height = 0.040f, RadialSegments = 8, Rings = 3 }
            };
            RenderingServer.MultimeshSetCustomAabb(_splashMm.GetRid(), worldAabb);
            var splashMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foot_contact_drop.gdshader"), RenderPriority = 3 };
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
            _fishingRoot.Position = _fishBobberPos + Vector3.Up * 0.02f;

            if (_biteReady && !_wasBiteReady)
            {
                _splashTimer = 0.42f;
                _ripplePhase = 0f;
            }
            _wasBiteReady = _biteReady;

            var bobY = _biteReady
                ? -0.11f + MathF.Sin(_visualClock * 24f) * 0.05f
                : MathF.Sin(_visualClock * 3.6f) * 0.028f;
            _bobberPivot.Position = new Vector3(0f, bobY, 0f);
            _bobberPivot.Rotation = new Vector3(_biteReady ? MathF.Sin(_visualClock * 20f) * 0.28f : 0f, 0f, 0f);

            _ripplePhase = (_ripplePhase + dt * (_biteReady ? 2.1f : 0.75f)) % 1f;
            var width = _biteReady ? 0.88f : 0.46f;
            var scale = new Vector3(width, 1f, width * 0.94f);
            _bobberCrest.SetInstanceTransform(0, new Transform3D(Basis.FromScale(scale), Vector3.Zero));
            _bobberCrest.SetInstanceCustomData(0, new Color(0.37f, _ripplePhase, _biteReady ? 0.48f : 0.14f, _castInland ? 1f : 0f));

            UpdateBiteSplashDroplets(dt);
        }

        private void UpdateBiteSplashDroplets(float dt)
        {
            if (_splashMm == null) return;
            if (_splashTimer <= 0f) { _splashMm.VisibleInstanceCount = 0; return; }
            _splashTimer = MathF.Max(0f, _splashTimer - dt);
            var age = 0.42f - _splashTimer;
            var visible = 0;
            for (var i = 0; i < SplashDropletCount; i++)
            {
                float seed = Mathf.PosMod(i * 0.618f + 0.21f, 1f);
                float ang = i * 2.40f + seed * 0.44f;
                float rad = 0.035f + age * (0.27f + 0.65f * seed);
                float h = 0.025f + age * (1.05f + seed * 0.81f) - 4.905f * age * age;
                if (h < 0f) continue;
                var pos = new Vector3(MathF.Cos(ang) * rad, h, MathF.Sin(ang) * rad);
                var size = 0.55f + seed * 0.82f;
                var tilt = new Vector3(MathF.Sin(ang) * 0.47f, 0f, -MathF.Cos(ang) * 0.47f);
                _splashMm.SetInstanceTransform(visible, new Transform3D(Basis.FromEuler(tilt).ScaledLocal(Vector3.One * size), pos));
                _splashMm.SetInstanceColor(visible++, new Color(0.70f, 0.84f, 0.90f, 0.82f).SrgbToLinear());
            }
            _splashMm.VisibleInstanceCount = visible;
        }
    }
}
