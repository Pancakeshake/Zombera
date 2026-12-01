// GodotInteriorDresser.Lighting.cs — Milestone R16/R18/R19: Invisible shadow-casting roof proxy
// (ShadowsOnly, inset slightly at window perimeter so natural daylight spills through shopfront
// windows while deep aisles stay shaded), 6 soft warm shadowless interior ceiling OmniLight3D
// fixtures (covering front aisles, rear stockroom, breakroom, back offices, AND right-hand alcove),
// street-facing concrete threshold landing + paved entrance apron/curb, and open-aisle NPC solver.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float CutawayRoofProxyHeightM = 3.05f;
        private const float CutawayCeilingLightHeightM = 2.18f;
        private const float CutawayWindowDaylightInsetM = 1.50f;

        private MeshInstance3D _roofShadowProxy, _entryApron, _entryLanding, _entryCurb;
        private readonly OmniLight3D[] _indoorLights = new OmniLight3D[6];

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
                ("CutawayAisleLightA", new Color(1.00f, 0.94f, 0.84f), 2.30f, 11.5f),
                ("CutawayAisleLightB", new Color(1.00f, 0.93f, 0.82f), 1.95f, 10.5f),
                ("CutawayRearStockLight", new Color(1.00f, 0.94f, 0.85f), 2.75f, 10.5f),
                ("CutawayRearCenterLight", new Color(1.00f, 0.93f, 0.82f), 2.85f, 10.5f),
                ("CutawayRearOfficeLight", new Color(1.00f, 0.92f, 0.80f), 2.95f, 11.0f),
                ("CutawayRightAlcoveLight", new Color(1.00f, 0.94f, 0.84f), 3.35f, 10.5f)
            };

            for (var i = 0; i < _indoorLights.Length; i++)
            {
                var spec = lightSpecs[i];
                var light = new OmniLight3D
                {
                    Name = spec.Name, LightColor = spec.Col, LightEnergy = spec.Energy,
                    OmniRange = spec.Range, OmniAttenuation = 1.25f,
                    ShadowEnabled = false, LightVolumetricFogEnergy = 0f, Visible = false
                };
                _interiorsRoot.AddChild(light);
                _indoorLights[i] = light;
            }

            _entryApron = CreateWalkwaySlab("CutawayConcreteApron", new Color(0.41f, 0.42f, 0.41f), 0.92f);
            _entryLanding = CreateWalkwaySlab("CutawayEntryLanding", new Color(0.47f, 0.47f, 0.45f), 0.88f);
            _entryCurb = CreateWalkwaySlab("CutawayConcreteCurb", new Color(0.33f, 0.34f, 0.33f), 0.94f);
        }

        private MeshInstance3D CreateWalkwaySlab(string name, Color col, float roughness)
        {
            var mi = new MeshInstance3D
            {
                Name = name, Mesh = new BoxMesh { Size = Vector3.One },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = col, Roughness = roughness, Metallic = 0f }
            };
            _interiorsRoot.AddChild(mi);
            return mi;
        }

        private void SyncCutawayLighting(Vector3 groundOrigin, float yawRad, float w, float d)
        {
            if (_roofShadowProxy == null) return;
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var proxyW = MathF.Max(3.2f, w - CutawayWindowDaylightInsetM);
            var proxyD = MathF.Max(3.2f, d - CutawayWindowDaylightInsetM);
            _roofShadowProxy.GlobalTransform = new Transform3D(
                bRot * Basis.FromScale(new Vector3(proxyW, 0.16f, proxyD)),
                groundOrigin + new Vector3(0f, _activeFloorDeckRelY + CutawayRoofProxyHeightM, 0f));
            _roofShadowProxy.Visible = true;

            var ceilY = _activeFloorDeckRelY + CutawayCeilingLightHeightM;
            var offsets = new[]
            {
                new Vector3(w * 0.18f, ceilY, d * 0.18f),
                new Vector3(-w * 0.16f, ceilY, d * 0.14f),
                new Vector3(-w * 0.30f, ceilY, -d * 0.14f),
                new Vector3(-w * 0.04f, ceilY, -d * 0.26f),
                new Vector3(w * 0.24f, ceilY, -d * 0.28f),
                new Vector3(w * 0.36f, ceilY, d * 0.34f)
            };
            for (var i = 0; i < _indoorLights.Length; i++)
            {
                if (_indoorLights[i] == null) continue;
                _indoorLights[i].GlobalPosition = groundOrigin + bRot * offsets[i];
                _indoorLights[i].Visible = true;
            }
            SyncCutawayEntranceWalkway(groundOrigin, bRot, w, d);
        }

        private void SyncCutawayEntranceWalkway(Vector3 groundOrigin, Basis bRot, float w, float d)
        {
            if (_entryApron == null || _scene == null) return;
            var roads = _scene.QueryPolylinesNear(groundOrigin.X, groundOrigin.Z, 42f);
            if (roads == null || roads.Count == 0) { HideWalkwaySlabs(); return; }

            var bestD2 = float.MaxValue; var bestPt = Vector2.Zero; var bestHalfW = 4.0f;
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ; if (pts == null || pts.Count < 2) continue;
                var hw = MathF.Max(2.5f, roads[i].widthMeters * 0.5f);
                for (var p = 0; p < pts.Count - 1; p++)
                {
                    var segPt = ClosestPointOnSegXZ(new Vector2(groundOrigin.X, groundOrigin.Z),
                        new Vector2(pts[p].x, pts[p].y), new Vector2(pts[p + 1].x, pts[p + 1].y));
                    var d2 = (segPt - new Vector2(groundOrigin.X, groundOrigin.Z)).LengthSquared();
                    if (d2 < bestD2) { bestD2 = d2; bestPt = segPt; bestHalfW = hw; }
                }
            }
            if (bestD2 > 40f * 40f) { HideWalkwaySlabs(); return; }

            var localRoad = bRot.Inverse() * new Vector3(bestPt.X - groundOrigin.X, 0f, bestPt.Y - groundOrigin.Z);
            var useZFace = MathF.Abs(localRoad.Z) / MathF.Max(1f, d) >= MathF.Abs(localRoad.X) / MathF.Max(1f, w);
            var sign = useZFace ? (localRoad.Z >= 0f ? 1f : -1f) : (localRoad.X >= 0f ? 1f : -1f);
            var wallHalf = (useZFace ? d : w) * 0.5f;
            var faceSpan = (useZFace ? w : d) + 2.4f;
            var distToAsphalt = MathF.Max(1.6f, (useZFace ? MathF.Abs(localRoad.Z) : MathF.Abs(localRoad.X)) - wallHalf - bestHalfW + 0.55f);
            var apronDepth = Math.Clamp(distToAsphalt, 1.8f, 6.2f);
            var apronOffset = wallHalf + apronDepth * 0.5f - 0.12f;

            PlaceWalkwaySlab(_entryApron, groundOrigin, bRot, useZFace, sign * apronOffset, faceSpan, apronDepth, 0.08f, 0.03f);
            PlaceWalkwaySlab(_entryLanding, groundOrigin, bRot, useZFace, sign * (wallHalf + 0.72f), 3.6f, 1.55f, 0.10f, 0.055f);
            PlaceWalkwaySlab(_entryCurb, groundOrigin, bRot, useZFace, sign * (wallHalf + apronDepth - 0.14f), faceSpan + 0.2f, 0.28f, 0.12f, 0.06f);
        }

        private void PlaceWalkwaySlab(
            MeshInstance3D slab, Vector3 groundOrigin, Basis bRot, bool useZFace,
            float normalOff, float span, float depth, float height, float liftY)
        {
            var localOff = useZFace ? new Vector3(0f, 0f, normalOff) : new Vector3(normalOff, 0f, 0f);
            var wPos = groundOrigin + bRot * localOff;
            var ty = SampleTerrain(wPos.X, wPos.Z);
            var scale = useZFace ? new Vector3(span, height, depth) : new Vector3(depth, height, span);
            slab.GlobalTransform = new Transform3D(bRot * Basis.FromScale(scale), new Vector3(wPos.X, ty + liftY, wPos.Z));
            slab.Visible = true;
        }

        private void HideWalkwaySlabs()
        {
            if (_entryApron != null) _entryApron.Visible = false;
            if (_entryLanding != null) _entryLanding.Visible = false;
            if (_entryCurb != null) _entryCurb.Visible = false;
        }

        private void ClearCutawayLighting()
        {
            if (_roofShadowProxy != null) _roofShadowProxy.Visible = false;
            HideWalkwaySlabs();
            for (var i = 0; i < _indoorLights.Length; i++)
                if (_indoorLights[i] != null) _indoorLights[i].Visible = false;
        }

        private static Vector2 ClosestPointOnSegXZ(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; var l2 = ab.LengthSquared();
            return l2 < 1e-4f ? a : a + ab * Math.Clamp((p - a).Dot(ab) / l2, 0f, 1f);
        }

        private Vector3 ResolveClearOccupantLocalXZ(Vector3 localPos, int propCount, float maxX, float maxZ)
        {
            var limX = MathF.Max(0.5f, maxX - 0.65f); var limZ = MathF.Max(0.5f, maxZ - 0.65f);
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
                    var cx = localPos.X + MathF.Cos(ang) * r; var cz = localPos.Z + MathF.Sin(ang) * r;
                    if (MathF.Abs(cx) > limX || MathF.Abs(cz) > limZ) continue;
                    var cand = new Vector2(cx, cz); var d2 = MinPropDistSq(cand, propCount);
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
                var dx = _placedPropLocalXZ[i].X - pt.X; var dz = _placedPropLocalXZ[i].Y - pt.Y;
                var d2 = dx * dx + dz * dz; if (d2 < best) best = d2;
            }
            return best;
        }

        private static Color PickCutawayOccupantColor(string sex) =>
            sex == "female" ? new Color(0.86f, 0.76f, 0.66f) : new Color(0.84f, 0.79f, 0.64f);
    }
}
