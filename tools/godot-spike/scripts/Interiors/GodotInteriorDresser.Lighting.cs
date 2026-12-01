// GodotInteriorDresser.Lighting.cs — Milestone R16: Invisible shadow-casting roof proxy
// (ShadowsOnly, inset slightly at window perimeter so natural daylight spills through shopfront
// windows while deep aisles stay shaded) + 3 soft warm shadowless interior ceiling OmniLight3D
// fixtures active strictly during cutaway mode (zero GPU cost when cutaway is closed).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float CutawayRoofProxyHeightM = 3.05f;
        private const float CutawayCeilingLightHeightM = 2.52f;
        private const float CutawayWindowDaylightInsetM = 1.50f;

        private MeshInstance3D _roofShadowProxy;
        private readonly OmniLight3D[] _indoorLights = new OmniLight3D[3];

        private void BuildCutawayLightingNodes()
        {
            _roofShadowProxy = new MeshInstance3D
            {
                Name = "CutawayRoofShadowProxy",
                Mesh = new BoxMesh { Size = Vector3.One },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.2f, 0.2f), Roughness = 1.0f },
                Visible = false
            };
            _interiorsRoot.AddChild(_roofShadowProxy);

            var lightSpecs = new (string Name, Color Col, float Energy, float Range)[]
            {
                ("CutawayAisleLightA", new Color(1.00f, 0.94f, 0.84f), 2.15f, 11.5f),
                ("CutawayAisleLightB", new Color(1.00f, 0.93f, 0.82f), 1.85f, 10.5f),
                ("CutawayBackRoomLight", new Color(1.00f, 0.90f, 0.78f), 1.65f, 10.0f)
            };

            for (var i = 0; i < _indoorLights.Length; i++)
            {
                var spec = lightSpecs[i];
                var light = new OmniLight3D
                {
                    Name = spec.Name,
                    LightColor = spec.Col,
                    LightEnergy = spec.Energy,
                    OmniRange = spec.Range,
                    OmniAttenuation = 1.25f,
                    ShadowEnabled = false,
                    LightVolumetricFogEnergy = 0f,
                    Visible = false
                };
                _interiorsRoot.AddChild(light);
                _indoorLights[i] = light;
            }
        }

        private void SyncCutawayLighting(Vector3 groundOrigin, float yawRad, float w, float d)
        {
            if (_roofShadowProxy == null) return;
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var proxyW = MathF.Max(3.2f, w - CutawayWindowDaylightInsetM);
            var proxyD = MathF.Max(3.2f, d - CutawayWindowDaylightInsetM);
            var roofY = _activeFloorDeckRelY + CutawayRoofProxyHeightM;
            _roofShadowProxy.GlobalTransform = new Transform3D(
                bRot * Basis.FromScale(new Vector3(proxyW, 0.16f, proxyD)),
                groundOrigin + new Vector3(0f, roofY, 0f));
            _roofShadowProxy.Visible = true;

            var ceilY = _activeFloorDeckRelY + CutawayCeilingLightHeightM;
            var offsets = new[]
            {
                new Vector3(w * 0.16f, ceilY, d * 0.16f),
                new Vector3(-w * 0.15f, ceilY, d * 0.12f),
                new Vector3(-w * 0.10f, ceilY, -d * 0.24f)
            };
            for (var i = 0; i < _indoorLights.Length; i++)
            {
                if (_indoorLights[i] == null) continue;
                _indoorLights[i].GlobalPosition = groundOrigin + bRot * offsets[i];
                _indoorLights[i].Visible = true;
            }
        }

        private void ClearCutawayLighting()
        {
            if (_roofShadowProxy != null) _roofShadowProxy.Visible = false;
            for (var i = 0; i < _indoorLights.Length; i++)
                if (_indoorLights[i] != null) _indoorLights[i].Visible = false;
        }
    }
}
