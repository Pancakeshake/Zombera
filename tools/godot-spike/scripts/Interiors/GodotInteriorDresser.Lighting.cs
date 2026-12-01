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
        private const float CutawayCeilingLightHeightM = 2.18f;
        private const float CutawayWindowDaylightInsetM = 1.50f;

        private MeshInstance3D _roofShadowProxy;
        private readonly OmniLight3D[] _indoorLights = new OmniLight3D[5];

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
                ("CutawayAisleLightB", new Color(1.00f, 0.93f, 0.82f), 1.90f, 10.5f),
                ("CutawayRearStockLight", new Color(1.00f, 0.94f, 0.85f), 2.70f, 10.5f),
                ("CutawayRearCenterLight", new Color(1.00f, 0.93f, 0.82f), 2.85f, 10.5f),
                ("CutawayRearOfficeLight", new Color(1.00f, 0.92f, 0.80f), 2.95f, 11.0f)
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
                new Vector3(w * 0.18f, ceilY, d * 0.18f),
                new Vector3(-w * 0.16f, ceilY, d * 0.14f),
                new Vector3(-w * 0.30f, ceilY, -d * 0.14f),
                new Vector3(-w * 0.04f, ceilY, -d * 0.26f),
                new Vector3(w * 0.24f, ceilY, -d * 0.28f)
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

        private Vector3 ResolveClearOccupantLocalXZ(Vector3 localPos, int propCount, float maxX, float maxZ)
        {
            var limX = MathF.Max(0.5f, maxX - 0.65f);
            var limZ = MathF.Max(0.5f, maxZ - 0.65f);
            var best = new Vector2(Math.Clamp(localPos.X, -limX, limX), Math.Clamp(localPos.Z, -limZ, limZ));
            var bestScore = MinPropDistSq(best, propCount);
            if (bestScore >= 1.15f * 1.15f) return new Vector3(best.X, localPos.Y, best.Y);

            ReadOnlySpan<float> radii = stackalloc float[] { 0.80f, 1.15f, 1.50f, 1.85f };
            for (var rIdx = 0; rIdx < radii.Length; rIdx++)
            {
                var r = radii[rIdx];
                for (var step = 0; step < 12; step++)
                {
                    var ang = step * (MathF.Tau / 12f);
                    var cx = localPos.X + MathF.Cos(ang) * r;
                    var cz = localPos.Z + MathF.Sin(ang) * r;
                    if (MathF.Abs(cx) > limX || MathF.Abs(cz) > limZ) continue;
                    var cand = new Vector2(cx, cz);
                    var d2 = MinPropDistSq(cand, propCount);
                    if (d2 > bestScore) { bestScore = d2; best = cand; }
                }
                if (bestScore >= 1.10f * 1.10f) break;
            }
            return new Vector3(best.X, localPos.Y, best.Y);
        }

        private float MinPropDistSq(Vector2 pt, int propCount)
        {
            var best = 999f;
            for (var i = 0; i < propCount; i++)
            {
                var dx = _placedPropLocalXZ[i].X - pt.X;
                var dz = _placedPropLocalXZ[i].Y - pt.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < best) best = d2;
            }
            return best;
        }

        private static Color PickCutawayOccupantColor(string sex) =>
            sex == "female" ? new Color(0.86f, 0.76f, 0.66f) : new Color(0.84f, 0.79f, 0.64f);
    }
}
