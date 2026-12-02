// GodotInteriorDresser.Lighting.cs — Milestone R16/R18/R19: Invisible shadow-casting roof proxy
// (ShadowsOnly, inset slightly at window perimeter so natural daylight spills through shopfront
// windows while deep aisles stay shaded), 6 soft warm shadowless interior ceiling OmniLight3D
// fixtures (covering front aisles, rear stockroom, breakroom, back offices, AND right-hand alcove),
// street-facing concrete threshold landing + paved entrance apron/curb, and open-aisle NPC solver.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float CutawayRoofProxyHeightM = 3.05f;
        private const float CutawayCeilingLightHeightM = 2.18f;
        private const float CutawayWindowDaylightInsetM = 1.50f;
        private const int MaxTiledFloorRooms = 4;
        private static readonly Color WorktableWarmOak = new(0.62f, 0.54f, 0.44f);
        private static readonly Color WorktableEspressoRim = new(0.24f, 0.21f, 0.18f);

        private MeshInstance3D _roofShadowProxy, _entryApron, _entryLanding, _entryCurb, _entrySideWalk;
        private readonly MeshInstance3D[] _salesFloorTileMeshes = new MeshInstance3D[MaxTiledFloorRooms];
        private readonly StandardMaterial3D[] _salesFloorTileMats = new StandardMaterial3D[MaxTiledFloorRooms];
        private readonly HashSet<ulong> _workSurfaceTunedIds = new();
        private int _salesFloorTileCount;
        private DirectionalLight3D _cachedSunLight;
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

            // 6 shadowless warm indirect-daylight bounce lights: 0..2 hover at y=1.60m (above counters/partitions)
            // directly over the neighbor-shadowed camera-near front row (04 #7) so floor-to-wall junctions read
            // clearly without harsh hotspots, 3..4 fill shaded interior rooms, and 5 keeps the already-sunlit
            // top-left room at whisper 0.15 fill so sunlit tiles never blow out white.
            var lightSpecs = new (string Name, Color Col, float Energy, float Range, float Atten)[]
            {
                ("CutawayShadowBounceMid",    new Color(1.00f, 0.96f, 0.90f), 2.45f, 7.4f, 0.85f),
                ("CutawayShadowBounceFront",  new Color(1.00f, 0.96f, 0.90f), 3.05f, 7.6f, 0.85f),
                ("CutawayShadowBounceCorner", new Color(1.00f, 0.96f, 0.90f), 3.20f, 7.8f, 0.85f),
                ("CutawayRearOfficeBounce",   new Color(1.00f, 0.95f, 0.88f), 1.30f, 6.6f, 1.25f),
                ("CutawayRetailAisleBounce",  new Color(1.00f, 0.95f, 0.88f), 1.35f, 6.8f, 1.20f),
                ("CutawaySunlitSoftFill",     new Color(1.00f, 0.95f, 0.88f), 0.15f, 4.8f, 1.60f)
            };

            for (var i = 0; i < _indoorLights.Length; i++)
            {
                var spec = lightSpecs[i];
                var light = new OmniLight3D
                {
                    Name = spec.Name, LightColor = spec.Col, LightEnergy = spec.Energy,
                    OmniRange = spec.Range, OmniAttenuation = spec.Atten,
                    ShadowEnabled = false, LightVolumetricFogEnergy = 0f, Visible = false
                };
                _interiorsRoot.AddChild(light);
                _indoorLights[i] = light;
            }

            _entryApron = CreateWalkwaySlab("CutawayConcreteApron", new Color(0.42f, 0.41f, 0.39f), 0.92f);
            _entryLanding = CreateWalkwaySlab("CutawayEntryLanding", new Color(0.44f, 0.43f, 0.41f), 0.90f);
            _entryCurb = CreateWalkwaySlab("CutawayConcreteCurb", new Color(0.38f, 0.38f, 0.36f), 0.92f);
            _entrySideWalk = CreateWalkwaySlab("CutawaySideApproachWalk", new Color(0.43f, 0.42f, 0.40f), 0.92f);
            BuildSalesFloorTiledOverlayNode();
        }

        private void BuildSalesFloorTiledOverlayNode()
        {
            var sharedTex = CreateCeramicRetailTileTexture();
            for (var i = 0; i < MaxTiledFloorRooms; i++)
            {
                var mat = new StandardMaterial3D
                {
                    AlbedoTexture = sharedTex,
                    Roughness = 0.90f, Metallic = 0.01f,
                    TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
                    TextureRepeat = true
                };
                var mi = new MeshInstance3D
                {
                    Name = i == 0 ? "SalesFloorCeramicTileOverlay" : $"SalesFloorCeramicTileOverlay_{i}",
                    Mesh = new PlaneMesh { Size = Vector2.One },
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false
                };
                _interiorsRoot.AddChild(mi);
                _salesFloorTileMats[i] = mat;
                _salesFloorTileMeshes[i] = mi;
            }
        }

        private static ImageTexture CreateCeramicRetailTileTexture()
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
                    // Crisp dark charcoal-stone grout joint (~1.7 cm at 0.55 m tile pitch) on warm mid-stone so noon sun & white furniture pop sharply!
                    var isGrout = lx == 0 || ly == 0 || lx == cellPx - 1 || ly == cellPx - 1;
                    var isBevel = !isGrout && (lx == 1 || ly == 1 || lx == cellPx - 2 || ly == cellPx - 2);
                    if (isGrout) { img.SetPixel(x, y, new Color(0.26f, 0.25f, 0.24f)); continue; }
                    var checker = ((cx + cy) & 1) == 0 ? 0.020f : -0.020f;
                    var speck = (((x * 37 + y * 91) ^ (x * 13 - y * 29)) & 15) * (0.018f / 15f) - 0.009f;
                    var delta = cellShade[cy * cells + cx] * 0.60f + checker + speck + (isBevel ? -0.028f : 0f);
                    img.SetPixel(x, y, new Color(
                        Math.Clamp(0.44f + delta, 0.36f, 0.48f),
                        Math.Clamp(0.43f + delta, 0.35f, 0.47f),
                        Math.Clamp(0.40f + delta, 0.32f, 0.44f)));
                }
            }
            img.GenerateMipmaps();
            return ImageTexture.CreateFromImage(img);
        }

        private void HideSalesFloorTiledOverlays()
        {
            _salesFloorTileCount = 0;
            for (var i = 0; i < MaxTiledFloorRooms; i++)
                if (_salesFloorTileMeshes[i] != null) _salesFloorTileMeshes[i].Visible = false;
        }

        private void PlaceSalesFloorTiledOverlay(Basis bRot, Vector3 origin, Vector3 localCenter, float widthM, float depthM)
        {
            if (_salesFloorTileCount >= MaxTiledFloorRooms) return;
            var slot = _salesFloorTileCount++;
            var mi = _salesFloorTileMeshes[slot]; var mat = _salesFloorTileMats[slot];
            if (mi == null || mat == null) return;
            mat.Uv1Scale = new Vector3(MathF.Max(1f, widthM / 2.20f), MathF.Max(1f, depthM / 2.20f), 1f);
            mi.GlobalTransform = new Transform3D(bRot * Basis.FromScale(new Vector3(widthM, 1f, depthM)), origin + bRot * localCenter);
            mi.Visible = true;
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
            var bounceY = _activeFloorDeckRelY + 1.60f;
            // Align bounce lights to the true up-sun (+sun.Basis.Z) AND camera-near front row (04 #7):
            // +alongLocal points toward the active camera so lights 0..2 cover the neighbor-shadowed bottom-left
            // rooms directly inside the real kit footprint, while light 5 keeps the sunlit top-left room at 0.15 fill.
            var upSunLocal = ResolveUpSunLocalXZ(bRot);
            var camLocal = ResolveToCameraLocalXZ(bRot, groundOrigin);
            var alongLocal = new Vector3(-upSunLocal.Z, 0f, upSunLocal.X);
            if (alongLocal.Dot(camLocal) < 0f) alongLocal = -alongLocal;

            var minX = _hasKitBounds ? _kitMinX : -w * 0.5f;
            var maxX = _hasKitBounds ? _kitMaxX : w * 0.5f;
            var minZ = _hasKitBounds ? _kitMinZ : -d * 0.5f;
            var maxZ = _hasKitBounds ? _kitMaxZ : d * 0.5f;
            var midX = (minX + maxX) * 0.5f; var midZ = (minZ + maxZ) * 0.5f;
            var inX = MathF.Max(1.0f, (maxX - minX) * 0.5f - 0.90f);
            var inZ = MathF.Max(1.0f, (maxZ - minZ) * 0.5f - 0.90f);
            var extU = MathF.Abs(upSunLocal.X) * inX + MathF.Abs(upSunLocal.Z) * inZ;
            var extV = MathF.Abs(alongLocal.X) * inX + MathF.Abs(alongLocal.Z) * inZ;
            Vector3 PlaceLight(float u, float v, float y)
            {
                var p = upSunLocal * (u * extU) + alongLocal * (v * extV);
                return new Vector3(
                    midX + Math.Clamp(p.X, -inX, inX),
                    y,
                    midZ + Math.Clamp(p.Z, -inZ, inZ));
            }

            var offsets = new[]
            {
                PlaceLight( 0.92f,  0.02f, bounceY),
                PlaceLight( 0.96f,  0.46f, bounceY),
                PlaceLight( 0.96f,  0.92f, bounceY),
                PlaceLight(-0.36f, -0.32f, ceilY),
                PlaceLight(-0.24f,  0.46f, ceilY),
                PlaceLight( 0.52f, -0.74f, ceilY)
            };
            for (var i = 0; i < _indoorLights.Length; i++)
            {
                if (_indoorLights[i] == null) continue;
                _indoorLights[i].GlobalPosition = groundOrigin + bRot * offsets[i];
                _indoorLights[i].Visible = true;
            }
            SetCutawayFloorBounceEmission(true);
            SyncCutawayEntranceWalkway(groundOrigin, bRot, w, d);
            CalibrateOverbrightWorkSurfaceProps();
        }

        private Vector3 ResolveToCameraLocalXZ(Basis bRot, Vector3 groundOrigin)
        {
            var cam = _interiorsRoot != null && _interiorsRoot.IsInsideTree() ? _interiorsRoot.GetViewport()?.GetCamera3D() : null;
            var delta = cam != null ? (cam.GlobalPosition - groundOrigin) : new Vector3(0.707f, 0f, 0.707f);
            var horiz = new Vector3(delta.X, 0f, delta.Z);
            if (horiz.LengthSquared() < 1e-4f) horiz = new Vector3(0.707f, 0f, 0.707f);
            var loc = bRot.Inverse() * horiz.Normalized();
            loc.Y = 0f;
            return loc.LengthSquared() > 1e-4f ? loc.Normalized() : new Vector3(0.707f, 0f, 0.707f);
        }

        private void SetCutawayFloorBounceEmission(bool enabled)
        {
            var bounceCol = new Color(0.11f, 0.105f, 0.095f);
            var energy = enabled ? 0.32f : 0f;
            for (var i = 0; i < MaxTiledFloorRooms; i++)
            {
                var mat = _salesFloorTileMats[i];
                if (mat == null) continue;
                mat.EmissionEnabled = enabled;
                mat.Emission = bounceCol;
                mat.EmissionEnergyMultiplier = energy;
            }
            if (_interiorsRoot?.GetNodeOrNull<MultiMeshInstance3D>("InteriorRoomFloorsAndWalls")?.MaterialOverride is StandardMaterial3D slabMat)
            {
                slabMat.EmissionEnabled = enabled;
                slabMat.Emission = bounceCol;
                slabMat.EmissionEnergyMultiplier = energy;
            }
        }

        private Vector3 ResolveUpSunLocalXZ(Basis bRot)
        {
            if (_cachedSunLight == null || !GodotObject.IsInstanceValid(_cachedSunLight))
                _cachedSunLight = FindSceneSunLight(_interiorsRoot?.GetParent());
            var sunW = _cachedSunLight != null ? _cachedSunLight.GlobalTransform.Basis.Z : new Vector3(-0.707f, 0f, 0.707f);
            var horiz = new Vector3(sunW.X, 0f, sunW.Z);
            if (horiz.LengthSquared() < 1e-4f) horiz = new Vector3(-0.707f, 0f, 0.707f);
            var loc = bRot.Inverse() * horiz.Normalized();
            loc.Y = 0f;
            return loc.LengthSquared() > 1e-4f ? loc.Normalized() : new Vector3(0f, 0f, 1f);
        }

        private static DirectionalLight3D FindSceneSunLight(Node root)
        {
            if (root == null) return null;
            if (root is DirectionalLight3D dl && dl.Visible) return dl;
            for (var i = 0; i < root.GetChildCount(); i++) { var f = FindSceneSunLight(root.GetChild(i)); if (f != null) return f; }
            return null;
        }

        // Tones any pure-white / glare-prone GLB worktables, carts, appliances & stools in InteriorRealProps
        // down to warm oak/birch with espresso trim so tabletops read crisply against lit stone floor tiles (04 #9).
        private void CalibrateOverbrightWorkSurfaceProps()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;
            for (var i = 0; i < container.GetChildCount(); i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh) continue;
                if (!_workSurfaceTunedIds.Add(mmi.GetInstanceId())) continue;
                for (var s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                    var lum = sm.AlbedoColor.Luminance;
                    if (sm.AlbedoTexture == null)
                    {
                        if (lum <= 0.56f) continue;
                        sm.AlbedoColor = (s & 1) == 0 ? WorktableWarmOak : WorktableEspressoRim;
                        sm.Roughness = Math.Clamp(sm.Roughness, 0.74f, 0.90f);
                        sm.Metallic = MathF.Min(sm.Metallic, 0.14f);
                        sm.EmissionEnabled = false;
                        continue;
                    }
                    if (lum > 0.68f)
                    {
                        sm.AlbedoColor = new Color(
                            sm.AlbedoColor.R * WorktableWarmOak.R,
                            sm.AlbedoColor.G * WorktableWarmOak.G,
                            sm.AlbedoColor.B * WorktableWarmOak.B,
                            sm.AlbedoColor.A);
                        sm.Roughness = Math.Clamp(sm.Roughness, 0.72f, 0.88f);
                        sm.Metallic = MathF.Min(sm.Metallic, 0.15f);
                    }
                }
            }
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
            var faceMin = _hasKitBounds ? (useZFace ? _kitMinX : _kitMinZ) : -(useZFace ? w : d) * 0.5f;
            var faceMax = _hasKitBounds ? (useZFace ? _kitMaxX : _kitMaxZ) : (useZFace ? w : d) * 0.5f;
            var wallEdge = _hasKitBounds
                ? (useZFace ? (sign >= 0f ? _kitMaxZ : _kitMinZ) : (sign >= 0f ? _kitMaxX : _kitMinX))
                : sign * ((useZFace ? d : w) * 0.5f);
            var faceCenter = (faceMin + faceMax) * 0.5f;
            var faceSpan = MathF.Max(3.6f, (faceMax - faceMin) - 0.12f);
            var roadDistFromWall = (useZFace ? MathF.Abs(localRoad.Z) : MathF.Abs(localRoad.X)) - MathF.Abs(wallEdge);
            // Clamp entry apron strictly to the inner edge of the street sidewalk (~2.65m outside road half-width)
            // so it meets the sidewalk cleanly and never protrudes under the sidewalk onto the green verge/asphalt (04 #9).
            var apronDepth = Math.Clamp(roadDistFromWall - bestHalfW - 2.65f, 1.15f, 3.8f);
            var apronNormal = wallEdge + sign * (apronDepth * 0.5f - 0.04f);
            var outerNormal = wallEdge + sign * apronDepth;
            var outerEdgeY = MathF.Max(
                SampleLocalY(groundOrigin, bRot, useZFace, faceCenter, outerNormal),
                MathF.Max(
                    SampleLocalY(groundOrigin, bRot, useZFace, faceCenter - faceSpan * 0.45f, outerNormal),
                    SampleLocalY(groundOrigin, bRot, useZFace, faceCenter + faceSpan * 0.45f, outerNormal)));

            // On uphill boulevard-embankment lots (outerEdgeY > floor + 0.35m), NEVER hoist a wide cream apron up to the road:
            // hide _entryApron and show only a compact ground-level stone entry step (2.4m x 1.1m) flush at floor level (kills 04 #9!).
            if (outerEdgeY > groundOrigin.Y + 0.35f)
            {
                _entryApron.Visible = false;
                PlaceGroundedEntryLanding(_entryLanding, groundOrigin, bRot, useZFace, faceCenter, wallEdge + sign * 0.52f, MathF.Min(2.4f, faceSpan * 0.40f), 1.10f);
            }
            else
            {
                PlaceSlopedWalkwaySlab(_entryApron, groundOrigin, bRot, useZFace, sign, faceCenter, apronNormal, faceSpan, apronDepth, 0.32f, 0.04f);
                PlaceSlopedWalkwaySlab(_entryLanding, groundOrigin, bRot, useZFace, sign, faceCenter, wallEdge + sign * MathF.Min(0.58f, apronDepth * 0.45f), MathF.Min(2.8f, faceSpan * 0.40f), MathF.Min(1.12f, apronDepth * 0.85f), 0.34f, 0.06f);
            }
            if (_entryCurb != null) _entryCurb.Visible = false;
            if (_entrySideWalk != null) _entrySideWalk.Visible = false;
        }

        private void PlaceGroundedEntryLanding(
            MeshInstance3D slab, Vector3 groundOrigin, Basis bRot, bool useZFace, float alongOff, float normalOff, float span, float depth)
        {
            if (slab == null) return;
            var wPos = groundOrigin + bRot * (useZFace ? new Vector3(alongOff, 0f, normalOff) : new Vector3(normalOff, 0f, alongOff));
            var topY = groundOrigin.Y + MathF.Max(0.03f, _activeFloorDeckRelY * 0.25f);
            const float h = 0.22f;
            var scale = useZFace ? new Vector3(span, h, depth) : new Vector3(depth, h, span);
            slab.GlobalTransform = new Transform3D(bRot * Basis.FromScale(scale), new Vector3(wPos.X, topY - h * 0.5f, wPos.Z));
            slab.Visible = true;
        }

        private void PlaceSlopedWalkwaySlab(
            MeshInstance3D slab, Vector3 groundOrigin, Basis bRot, bool useZFace, float sign,
            float alongOff, float normalOff, float span, float depth, float height, float liftY)
        {
            if (slab == null) return;
            var localOff = useZFace ? new Vector3(alongOff, 0f, normalOff) : new Vector3(normalOff, 0f, alongOff);
            var wPos = groundOrigin + bRot * localOff;
            var hs = span * 0.46f; var hd = depth * 0.46f;
            var pWL = SampleLocalY(groundOrigin, bRot, useZFace, alongOff - hs, normalOff - sign * hd);
            var pWR = SampleLocalY(groundOrigin, bRot, useZFace, alongOff + hs, normalOff - sign * hd);
            var pRL = SampleLocalY(groundOrigin, bRot, useZFace, alongOff - hs, normalOff + sign * hd);
            var pRR = SampleLocalY(groundOrigin, bRot, useZFace, alongOff + hs, normalOff + sign * hd);
            var yWall = MathF.Min(MathF.Max(pWL, pWR), groundOrigin.Y + 0.14f);
            var yRoad = MathF.Min(MathF.Max(pRL, pRR), groundOrigin.Y + 0.18f);
            var yLeft = (pWL + pRL) * 0.5f; var yRight = (pWR + pRR) * 0.5f;
            var depthSlope = Math.Clamp(MathF.Atan2(yRoad - yWall, MathF.Max(1.0f, depth)), -0.08f, 0.08f);
            var spanSlope = Math.Clamp(MathF.Atan2(yRight - yLeft, MathF.Max(1.5f, span)), -0.06f, 0.06f);

            var slopeRot = useZFace
                ? Basis.FromEuler(new Vector3(-sign * depthSlope, 0f, spanSlope))
                : Basis.FromEuler(new Vector3(-spanSlope, 0f, sign * depthSlope));
            var topY = MathF.Min(groundOrigin.Y + 0.14f, MathF.Max(groundOrigin.Y, MathF.Max(yWall, SampleTerrain(wPos.X, wPos.Z)))) + liftY;
            var scale = useZFace ? new Vector3(span, height, depth) : new Vector3(depth, height, span);
            slab.GlobalTransform = new Transform3D(bRot * slopeRot * Basis.FromScale(scale), new Vector3(wPos.X, topY - height * 0.5f, wPos.Z));
            slab.Visible = true;
        }

        private float SampleLocalY(Vector3 groundOrigin, Basis bRot, bool useZFace, float along, float normal)
        {
            var wp = groundOrigin + bRot * (useZFace ? new Vector3(along, 0f, normal) : new Vector3(normal, 0f, along));
            return SampleTerrain(wp.X, wp.Z);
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
            SetCutawayFloorBounceEmission(false);
            HideSalesFloorTiledOverlays();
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
