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

        private MeshInstance3D _roofShadowProxy, _entryApron, _entryLanding, _entryCurb, _entrySideWalk, _salesFloorTileMesh;
        private StandardMaterial3D _salesFloorTileMat;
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

            _entryApron = CreateWalkwaySlab("CutawayConcreteApron", new Color(0.55f, 0.55f, 0.52f), 0.90f);
            _entryLanding = CreateWalkwaySlab("CutawayEntryLanding", new Color(0.60f, 0.59f, 0.56f), 0.86f);
            _entryCurb = CreateWalkwaySlab("CutawayConcreteCurb", new Color(0.45f, 0.45f, 0.43f), 0.92f);
            _entrySideWalk = CreateWalkwaySlab("CutawaySideApproachWalk", new Color(0.57f, 0.57f, 0.54f), 0.90f);
            BuildSalesFloorTiledOverlayNode();
        }

        private void BuildSalesFloorTiledOverlayNode()
        {
            _salesFloorTileMat = CreateCeramicRetailTileMaterial();
            _salesFloorTileMesh = new MeshInstance3D
            {
                Name = "SalesFloorCeramicTileOverlay",
                Mesh = new PlaneMesh { Size = Vector2.One },
                MaterialOverride = _salesFloorTileMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            _interiorsRoot.AddChild(_salesFloorTileMesh);
        }

        private static StandardMaterial3D CreateCeramicRetailTileMaterial()
        {
            const int dim = 256;
            const int cells = 4; // 4x4 tiles per texture repeat => 2.20m / 4 = 0.55m real retail tiles
            const int cellPx = dim / cells;
            var img = Image.CreateEmpty(dim, dim, false, Image.Format.Rgb8);
            var rng = new Random(2104);
            var cellShade = new float[cells * cells];
            for (var i = 0; i < cellShade.Length; i++) cellShade[i] = (float)(rng.NextDouble() * 0.044 - 0.022);

            for (var y = 0; y < dim; y++)
            {
                var cy = y / cellPx; var ly = y % cellPx;
                for (var x = 0; x < dim; x++)
                {
                    var cx = x / cellPx; var lx = x % cellPx;
                    var isGrout = lx <= 2 || ly <= 2 || lx == cellPx - 1 || ly == cellPx - 1;
                    var isBevel = !isGrout && (lx == 3 || ly == 3 || lx == cellPx - 2 || ly == cellPx - 2);
                    if (isGrout) { img.SetPixel(x, y, new Color(0.30f, 0.30f, 0.28f)); continue; }
                    var checker = ((cx + cy) & 1) == 0 ? 0.042f : -0.042f;
                    var speck = (((x * 37 + y * 91) ^ (x * 13 - y * 29)) & 15) * (0.022f / 15f) - 0.011f;
                    var delta = cellShade[cy * cells + cx] + checker + speck + (isBevel ? -0.045f : 0f);
                    img.SetPixel(x, y, new Color(
                        Math.Clamp(0.75f + delta, 0.56f, 0.88f),
                        Math.Clamp(0.74f + delta, 0.55f, 0.87f),
                        Math.Clamp(0.70f + delta, 0.52f, 0.83f)));
                }
            }
            img.GenerateMipmaps();
            return new StandardMaterial3D
            {
                AlbedoTexture = ImageTexture.CreateFromImage(img),
                Roughness = 0.65f, Metallic = 0.02f,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
                TextureRepeat = true
            };
        }

        private void PlaceSalesFloorTiledOverlay(Basis bRot, Vector3 origin, Vector3 localCenter, float widthM, float depthM)
        {
            if (_salesFloorTileMesh == null || _salesFloorTileMat == null) return;
            if (_salesFloorTileMesh.Visible && _salesFloorTileMesh.Scale.X * _salesFloorTileMesh.Scale.Z > widthM * depthM) return;
            _salesFloorTileMat.Uv1Scale = new Vector3(MathF.Max(1f, widthM / 2.20f), MathF.Max(1f, depthM / 2.20f), 1f);
            _salesFloorTileMesh.GlobalTransform = new Transform3D(
                bRot * Basis.FromScale(new Vector3(widthM, 1f, depthM)),
                origin + bRot * localCenter);
            _salesFloorTileMesh.Visible = true;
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
            var faceLen = useZFace ? w : d;
            var faceSpan = faceLen + 4.4f;
            var distToAsphalt = MathF.Max(2.4f, (useZFace ? MathF.Abs(localRoad.Z) : MathF.Abs(localRoad.X)) - wallHalf - bestHalfW + 1.55f);
            var apronDepth = Math.Clamp(distToAsphalt, 2.4f, 11.2f);
            var apronOffset = wallHalf + apronDepth * 0.5f - 0.02f;

            PlaceWalkwaySlab(_entryApron, groundOrigin, bRot, useZFace, 0f, sign * apronOffset, faceSpan, apronDepth, 0.42f, 0.055f);
            PlaceWalkwaySlab(_entryLanding, groundOrigin, bRot, useZFace, 0f, sign * (wallHalf + 0.84f), 3.8f, 1.56f, 0.44f, 0.072f);
            PlaceWalkwaySlab(_entryCurb, groundOrigin, bRot, useZFace, 0f, sign * (wallHalf + apronDepth - 0.16f), faceSpan + 0.2f, 0.30f, 0.46f, 0.070f);
            // Place side-approach concrete path ONLY along an open side alley (never clipping an adjacent building).
            var sideWallHalf = (useZFace ? w : d) * 0.5f;
            var openSide = PickOpenSideAlleySign(groundOrigin, bRot, useZFace, sideWallHalf, sign * (wallHalf + 1.2f));
            if (openSide != 0f)
            {
                var sideDepth = 2.6f;
                var sideSpan = apronDepth + 3.8f;
                var sideAlong = sign * (wallHalf + apronDepth * 0.5f - 1.9f);
                PlaceWalkwaySlab(_entrySideWalk, groundOrigin, bRot, !useZFace, sideAlong, openSide * (sideWallHalf + sideDepth * 0.5f - 0.02f), sideSpan, sideDepth, 0.42f, 0.058f);
            }
            else if (_entrySideWalk != null) _entrySideWalk.Visible = false;
        }

        private float PickOpenSideAlleySign(Vector3 groundOrigin, Basis bRot, bool useZFace, float sideWallHalf, float roadSideOff)
        {
            var clearNeg = IsSideClearOfBuildings(groundOrigin, bRot, useZFace, -(sideWallHalf + 2.2f), roadSideOff);
            var clearPos = IsSideClearOfBuildings(groundOrigin, bRot, useZFace, sideWallHalf + 2.2f, roadSideOff);
            if (clearNeg && !clearPos) return -1f;
            if (clearPos && !clearNeg) return 1f;
            return clearNeg ? -1f : 0f;
        }

        private bool IsSideClearOfBuildings(Vector3 groundOrigin, Basis bRot, bool useZFace, float sideOff, float roadOff)
        {
            if (_scene?.Buildings == null) return false;
            var probe = groundOrigin + bRot * (useZFace ? new Vector3(sideOff, 0f, roadOff) : new Vector3(roadOff, 0f, sideOff));
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                if (i == ActiveCutawayBuildingIndex) continue;
                var b = _scene.Buildings[i];
                var r = MathF.Max(b.Width, b.Depth) * 0.5f + 1.8f;
                var dx = b.X - probe.X; var dz = b.Z - probe.Z;
                if (dx * dx + dz * dz < r * r) return false;
            }
            return true;
        }

        private void PlaceWalkwaySlab(
            MeshInstance3D slab, Vector3 groundOrigin, Basis bRot, bool useZFace,
            float alongOff, float normalOff, float span, float depth, float height, float liftY)
        {
            if (slab == null) return;
            var localOff = useZFace ? new Vector3(alongOff, 0f, normalOff) : new Vector3(normalOff, 0f, alongOff);
            var wPos = groundOrigin + bRot * localOff;
            var halfS = span * 0.42f; var halfD = depth * 0.42f;
            var pA = groundOrigin + bRot * (localOff + (useZFace ? new Vector3(-halfS, 0f, -halfD) : new Vector3(-halfD, 0f, -halfS)));
            var pB = groundOrigin + bRot * (localOff + (useZFace ? new Vector3(halfS, 0f, halfD) : new Vector3(halfD, 0f, halfS)));
            var pC = groundOrigin + bRot * (localOff + (useZFace ? new Vector3(-halfS, 0f, halfD) : new Vector3(halfD, 0f, -halfS)));
            var pD = groundOrigin + bRot * (localOff + (useZFace ? new Vector3(halfS, 0f, -halfD) : new Vector3(-halfD, 0f, halfS)));
            var maxTy = MathF.Max(SampleTerrain(wPos.X, wPos.Z),
                MathF.Max(MathF.Max(SampleTerrain(pA.X, pA.Z), SampleTerrain(pB.X, pB.Z)),
                          MathF.Max(SampleTerrain(pC.X, pC.Z), SampleTerrain(pD.X, pD.Z))));
            var topY = maxTy + liftY;
            var scale = useZFace ? new Vector3(span, height, depth) : new Vector3(depth, height, span);
            slab.GlobalTransform = new Transform3D(bRot * Basis.FromScale(scale), new Vector3(wPos.X, topY - height * 0.5f, wPos.Z));
            slab.Visible = true;
        }

        private void HideWalkwaySlabs()
        {
            if (_entryApron != null) _entryApron.Visible = false;
            if (_entryLanding != null) _entryLanding.Visible = false;
            if (_entryCurb != null) _entryCurb.Visible = false;
            if (_entrySideWalk != null) _entrySideWalk.Visible = false;
        }

        private void ClearCutawayLighting()
        {
            if (_roofShadowProxy != null) _roofShadowProxy.Visible = false;
            if (_salesFloorTileMesh != null) _salesFloorTileMesh.Visible = false;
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
