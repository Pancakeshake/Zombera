// GodotStreetscapeDresser.Shopfronts.cs — Track A R23a production commercial shopfronts:
// road-facing signage, awnings, crisp brushed-aluminum doorframe + push bar + warm recessed
// doorway glass/transom glow, low continuous 0.16m pedestrian sidewalks with darker kerb lip,
// dark stone foundation plinth strip, full-run 2-4 tread aligned entry stairs, and a flush
// terrain-conformed entrance walkway bridging the shot-04 cutaway supermarket to the kerb.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static readonly Color[] ShopSignPalette =
        {
            new(0.18f, 0.48f, 0.24f), // forest green
            new(0.72f, 0.19f, 0.14f), // brick red
            new(0.17f, 0.32f, 0.66f), // navy blue
            new(0.80f, 0.60f, 0.16f), // ochre gold
            new(0.56f, 0.15f, 0.24f), // burgundy
            new(0.16f, 0.55f, 0.56f), // teal
            new(0.82f, 0.38f, 0.12f), // burnt orange
            new(0.36f, 0.40f, 0.46f), // slate charcoal
        };

        // Crisp sky-reflective architectural glass tints (0.42-0.66 sRGB) so daylight display panes reflect sky, never black voids.
        private static readonly Color[] ShopWindowTones =
        {
            new(0.46f, 0.56f, 0.66f), // sky-slate glass
            new(0.42f, 0.52f, 0.60f), // cool storefront reflection
            new(0.50f, 0.58f, 0.64f), // bright daylight sky glint
            new(0.44f, 0.54f, 0.58f), // subtle teal-slate glass
        };

        private StandardMaterial3D _shopDoorGlassMat, _shopWindowGlowMat;

        // Daylight: crisp sky-reflective architectural glass (zero flat tan emission). Night/storm: warm glowing interiors.
        public void SetNightShopGlow(bool night)
        {
            if (_shopDoorGlassMat != null)
            {
                _shopDoorGlassMat.Roughness = night ? 0.20f : 0.12f;
                _shopDoorGlassMat.Metallic = night ? 0.22f : 0.48f;
                _shopDoorGlassMat.EmissionEnergyMultiplier = night ? 0.85f : 0.16f;
            }
            if (_shopWindowGlowMat != null)
            {
                _shopWindowGlowMat.AlbedoColor = night ? new Color(0.76f, 0.64f, 0.48f) : Colors.White;
                _shopWindowGlowMat.Roughness = night ? 0.22f : 0.12f;
                _shopWindowGlowMat.Metallic = night ? 0.20f : 0.50f;
                _shopWindowGlowMat.EmissionEnergyMultiplier = night ? 0.72f : 0.0f;
            }
        }

        private void RenderShopfronts()
        {
            if (_scene?.Buildings == null) return;
            var tex = WordTextures;
            var signQuads = new List<Transform3D>[tex.Length];
            for (var q = 0; q < tex.Length; q++) signQuads[q] = new List<Transform3D>();

            int cutIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            float cutX = 0f, cutZ = 0f;
            bool hasCut = cutIdx >= 0;
            if (hasCut) { var cb = _scene.Buildings[cutIdx]; cutX = cb.X; cutZ = cb.Z; }

            var plaque = new List<Transform3D>(); var plaqueCol = new List<Color>();
            var accent = new List<Transform3D>(); var accentCol = new List<Color>();
            var awning = new List<Transform3D>(); var awningCol = new List<Color>();
            var frame = new List<Transform3D>();
            var glass = new List<Transform3D>();
            var step = new List<Transform3D>();
            var sidewalk = new List<Transform3D>();
            var kerb = new List<Transform3D>();
            var plinth = new List<Transform3D>();
            var win = new List<Transform3D>(); var winCol = new List<Color>();
            var roof = new List<Transform3D>();

            if (hasCut) EmitCutawayEntranceWalkway(_scene.Buildings[cutIdx], sidewalk, kerb, step);

            int signSeq = 0;
            foreach (var b in _scene.Buildings)
            {
                if (hasCut && (b.X - cutX) * (b.X - cutX) + (b.Z - cutZ) * (b.Z - cutZ) < 24f * 24f) continue;
                if (!IsShopfront(b.Use) || b.Width < 4f || b.Depth < 4f) continue;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
                if (near == null) continue;
                var road = near.Value;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                if (rdx * rdx + rdz * rdz > 28f * 28f) continue;

                var walls = BuildWalls(b);
                int door = FindRoadFacingWall(walls, rdx, rdz);
                int idx = (int)(Hash2(b.X, b.Z) * ShopSignPalette.Length) % ShopSignPalette.Length;
                var col = ShopSignPalette[idx];
                var awnCol = ShopSignPalette[(idx + 3) % ShopSignPalette.Length];
                float awnDepth = 0.78f + 0.45f * Hash2(b.Z, b.X);
                float bigWide = Mathf.Max(b.Width, b.Depth);
                bool lit = Hash2(b.X * 1.7f, b.Z * 2.3f) > 0.5f;
                float centerGround = _ground.Sample(b.X, b.Z);
                float gy = Mathf.Min(b.Y != 0f ? b.Y : centerGround, centerGround + 0.62f);

                for (var i = 0; i < 4; i++)
                {
                    var w = walls[i];
                    if (w.wide < 3f) continue;
                    float nx = w.nx, nz = w.nz;
                    float cx = b.X + nx * w.half, cz = b.Z + nz * w.half;
                    var wRight = new Vector3(nz, 0f, -nx);
                    var wOut = new Vector3(nx, 0f, nz);

                    bool isFront = i == door;
                    bool isSide = !isFront && w.wide >= bigWide - 0.5f && w.wide >= 10f;
                    if (isFront || isSide)
                    {
                        float h1 = Hash2(b.X + i * 1.3f, b.Z - i * 1.7f);
                        float scale = isFront ? 1f : 0.72f;
                        float signW = w.wide * (0.58f + 0.24f * h1) * scale;
                        float signY = Mathf.Clamp(b.Height - (0.55f + 0.5f * h1), 2.75f, 4.10f);
                        plaque.Add(WallBox(cx, gy, cz, wRight, wOut, signW, 0.78f + 0.4f * h1, 0.22f, signY, 0.34f));
                        plaqueCol.Add(col);
                        int word = signSeq++ % tex.Length;
                        var qbasis = new Basis(wRight * signW, Vector3.Up * (0.78f + 0.4f * h1), wOut);
                        signQuads[word].Add(new Transform3D(qbasis, new Vector3(cx + nx * 0.47f, gy + signY, cz + nz * 0.47f)));
                        accent.Add(WallBox(cx, gy, cz, wRight, wOut, signW * 0.92f, 0.08f, 0.04f, signY - 0.52f, 0.48f));
                        accentCol.Add(awnCol);
                        awning.Add(WallBox(cx, gy, cz, wRight, wOut, signW + 0.2f, 0.13f, awnDepth, Mathf.Min(2.75f, signY - 0.75f), 0.5f * awnDepth));
                        awningCol.Add(awnCol);
                    }
                    if (!isFront) continue;

                    EmitShopEntrance(cx, gy, cz, wRight, wOut, frame, glass, step);
                    EmitDisplayWindows(cx, gy, cz, w.wide, wRight, wOut, lit, idx, win, winCol);
                    float wallToRoadEdge = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
                    EmitLowSidewalkAndStairs(cx, gy, cz, w.wide, wallToRoadEdge, wRight, wOut, sidewalk, kerb, plinth, step);
                }
                AddRoofDetails(roof, b);
            }

            GD.Print($"[SHOPFRONTS] placedSigns={plaque.Count} windows={win.Count} roofs={roof.Count}");
            if (plaque.Count == 0 && sidewalk.Count == 0) return;
            if (plaque.Count > 0) AddColoredPool("ShopSigns", plaque, plaqueCol);
            for (var w = 0; w < tex.Length; w++)
                if (signQuads[w].Count > 0) AddSignPool($"ShopWord{w}", signQuads[w], tex[w]);
            if (accent.Count > 0) AddColoredPool("ShopSignAccent", accent, accentCol);
            if (awning.Count > 0) AddColoredPool("ShopAwnings", awning, awningCol);
            if (frame.Count > 0) AddBoxPool("ShopDoorFrame", frame, new Color(0.80f, 0.82f, 0.86f), 0.26f, 0.85f, null, 0f);
            if (glass.Count > 0) _shopDoorGlassMat = AddBoxPool("ShopDoorGlass", glass, new Color(0.36f, 0.46f, 0.56f), 0.12f, 0.48f, new Color(1f, 0.78f, 0.48f), 0.16f);
            if (step.Count > 0) AddBoxPool("ShopStep", step, new Color(0.52f, 0.50f, 0.48f), 0.88f, 0f, null, 0f);
            if (sidewalk.Count > 0) AddBoxPool("ShopSidewalk", sidewalk, new Color(0.66f, 0.64f, 0.61f), 0.92f, 0f, null, 0f);
            if (kerb.Count > 0) AddBoxPool("ShopKerb", kerb, new Color(0.45f, 0.44f, 0.42f), 0.90f, 0f, null, 0f);
            if (plinth.Count > 0) AddBoxPool("ShopPlinth", plinth, new Color(0.32f, 0.31f, 0.30f), 0.94f, 0f, null, 0f);
            if (win.Count > 0)
            {
                _shopWindowGlowMat = AddColoredPool("ShopWindowGlow", win, winCol, 0f, null, 0.12f, 0.50f);
                _shopWindowGlowMat.EmissionEnabled = true;
                _shopWindowGlowMat.Emission = new Color(1f, 0.76f, 0.44f);
                _shopWindowGlowMat.EmissionEnergyMultiplier = 0.0f;
            }
            if (roof.Count > 0) AddBoxPool("ShopRoofKit", roof, new Color(0.34f, 0.35f, 0.37f), 0.7f, 0.2f, null, 0f);
        }

        // Shot-04 cutaway supermarket: lay a flush concrete forecourt + continuous walkway directly from the
        // street-facing facade/door across the green grass verge all the way to the roadside kerb/sidewalk strip.
        private void EmitCutawayEntranceWalkway(
            WorldSimBuildingMeta cb, List<Transform3D> sidewalk, List<Transform3D> kerb, List<Transform3D> step)
        {
            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, cb.X, cb.Z);
            if (near == null) return;
            var road = near.Value;
            var walls = BuildWalls(cb);
            float rdx = road.X - cb.X, rdz = road.Z - cb.Z;
            int frontIdx = FindRoadFacingWall(walls, rdx, rdz);
            var w = walls[frontIdx];
            float nx = w.nx, nz = w.nz;
            float cx = cb.X + nx * w.half, cz = cb.Z + nz * w.half;
            var wRight = new Vector3(nz, 0f, -nx);
            var wOut = new Vector3(nx, 0f, nz);

            // Bridge cleanly across the green verge right into the roadside sidewalk strip, stopping at carriageway kerb.
            float wallToKerb = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
            float reach = Math.Clamp(wallToKerb - 0.08f, 2.2f, 9.5f);
            float walkW = w.wide + 0.4f;
            const int slices = 4;
            float sliceD = reach / slices;
            for (var s = 0; s < slices; s++)
            {
                float outMid = (s + 0.5f) * sliceD;
                float sx = cx + nx * outMid, sz = cz + nz * outMid;
                float gL = _ground.Sample(sx - wRight.X * walkW * 0.45f, sz - wRight.Z * walkW * 0.45f);
                float gC = _ground.Sample(sx, sz);
                float gR = _ground.Sample(sx + wRight.X * walkW * 0.45f, sz + wRight.Z * walkW * 0.45f);
                float topY = Mathf.Max(gC, (gL + gC + gR) / 3f) + 0.14f;
                float botY = Mathf.Min(gL, Mathf.Min(gC, gR)) - 0.35f;
                sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, topY - botY, sliceD + 0.08f, (topY + botY) * 0.5f, outMid));
            }
            // Kerb lip along the road-facing edge & darker concrete threshold apron along the doorway wall.
            float kerbX = cx + nx * (reach - 0.12f), kerbZ = cz + nz * (reach - 0.12f);
            float kerbG = _ground.Sample(kerbX, kerbZ);
            kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, 0.48f, 0.24f, kerbG - 0.08f, reach - 0.12f));
            float doorG = _ground.Sample(cx + nx * 0.35f, cz + nz * 0.35f);
            step.Add(WallBox(cx, 0f, cz, wRight, wOut, MathF.Min(w.wide * 0.45f, 3.6f), 0.16f, 0.72f, doorG + 0.12f, 0.36f, -w.wide * 0.22f));
            GD.Print($"[CUTAWAY_WALK] width={walkW:F1}m reach={reach:F2}m wallToKerb={wallToKerb:F2}m");
        }

        // Crisp brushed-aluminum doorframe + transom + metallic push bar + warm recessed glass under awning.
        private static void EmitShopEntrance(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            List<Transform3D> frame, List<Transform3D> glass, List<Transform3D> step)
        {
            frame.Add(WallBox(cx, gy, cz, wRight, wOut, 0.12f, 2.38f, 0.16f, 1.19f, 0.08f, -0.74f)); // left jamb
            frame.Add(WallBox(cx, gy, cz, wRight, wOut, 0.12f, 2.38f, 0.16f, 1.19f, 0.08f, 0.74f));  // right jamb
            frame.Add(WallBox(cx, gy, cz, wRight, wOut, 1.60f, 0.12f, 0.16f, 2.33f, 0.08f));         // header
            frame.Add(WallBox(cx, gy, cz, wRight, wOut, 1.38f, 0.07f, 0.14f, 1.96f, 0.09f));         // transom bar
            frame.Add(WallBox(cx, gy, cz, wRight, wOut, 1.16f, 0.07f, 0.08f, 1.02f, 0.18f));         // push bar
            glass.Add(WallBox(cx, gy, cz, wRight, wOut, 1.36f, 2.22f, 0.08f, 1.14f, 0.09f));         // warm glass + transom
            step.Add(WallBox(cx, gy, cz, wRight, wOut, 1.72f, 0.10f, 0.44f, 0.04f, 0.24f));          // threshold sill
        }

        private static void EmitDisplayWindows(
            float cx, float gy, float cz, float wide, Vector3 wRight, Vector3 wOut,
            bool lit, int paletteIdx, List<Transform3D> win, List<Color> winCol)
        {
            float doorHalf = 1.1f, edge = wide * 0.5f - 0.35f, flankW = edge - doorHalf;
            if (!lit || flankW <= 1.2f) return;
            for (int s = -1; s <= 1; s += 2)
            {
                int panes = flankW > 3.2f ? 3 : 2;
                float paneGap = 0.14f;
                float paneW = (flankW - paneGap * (panes - 1) - 0.25f) / panes;
                if (paneW < 0.5f) continue;
                float flankCenter = s * (doorHalf + flankW * 0.5f);
                for (int p = 0; p < panes; p++)
                {
                    float lat = flankCenter + (p - (panes - 1) * 0.5f) * (paneW + paneGap);
                    win.Add(WallBox(cx, gy, cz, wRight, wOut, paneW, 1.4f, 0.04f, 1.35f, 0.05f, lat));
                    var tone = ShopWindowTones[(paletteIdx + p + (s > 0 ? 1 : 0)) % ShopWindowTones.Length];
                    winCol.Add(tone);
                }
            }
        }

        // Low continuous 0.16m pedestrian sidewalk + kerb lip + dark recessed stone plinth + full-run aligned stairs.
        private void EmitLowSidewalkAndStairs(
            float cx, float gy, float cz, float wide, float wallToRoadEdge,
            Vector3 wRight, Vector3 wOut, List<Transform3D> sidewalk, List<Transform3D> kerb,
            List<Transform3D> plinth, List<Transform3D> step)
        {
            float nx = wOut.X, nz = wOut.Z;
            float maxWalkOut = wallToRoadEdge > 1.2f ? Math.Clamp(wallToRoadEdge - 0.08f, 2.2f, 3.6f) : 2.9f;
            float walkInner = 0.45f;
            float walkDepth = MathF.Max(1.6f, maxWalkOut - walkInner);
            float walkMid = walkInner + walkDepth * 0.5f;

            float gL = _ground.Sample(cx + nx * maxWalkOut - wRight.X * wide * 0.45f, cz + nz * maxWalkOut - wRight.Z * wide * 0.45f);
            float gC = _ground.Sample(cx + nx * maxWalkOut, cz + nz * maxWalkOut);
            float gR = _ground.Sample(cx + nx * maxWalkOut + wRight.X * wide * 0.45f, cz + nz * maxWalkOut + wRight.Z * wide * 0.45f);
            float minG = Mathf.Min(gL, Mathf.Min(gC, gR));
            float walkTop = Mathf.Min((gL + gC + gR) / 3f + 0.16f, gy - 0.02f);
            float walkBot = minG - 0.35f;
            float walkW = wide + 2.6f;

            // Continuous low pedestrian sidewalk slab (16 cm above street edge, NOT a chest-high wall).
            sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, walkTop - walkBot, walkDepth, (walkTop + walkBot) * 0.5f, walkMid));
            // Crisp darker granite kerb lip along the street edge.
            kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, (walkTop + 0.015f) - walkBot, 0.22f, (walkTop + 0.015f + walkBot) * 0.5f, maxWalkOut - 0.10f));

            float rise = gy - walkTop;
            if (rise > 0.06f)
            {
                // Recessed darker stone foundation plinth tucked tight under the raised shop wall.
                float plTop = gy - 0.01f, plBot = walkTop - 0.15f;
                plinth.Add(WallBox(cx, 0f, cz, wRight, wOut, wide + 0.10f, plTop - plBot, 0.54f, (plTop + plBot) * 0.5f, 0.26f));
            }

            // Full-run aligned entry stairs descending smoothly from doorway threshold (gy) all the way to walkTop.
            float landDepth = 0.68f;
            float stairBot = walkTop - 0.08f;
            if (rise > 0.10f)
            {
                sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, 2.5f, (gy - 0.01f) - stairBot, landDepth, (gy - 0.01f + stairBot) * 0.5f, landDepth * 0.5f));
                int treads = Math.Clamp((int)MathF.Ceiling(rise / 0.17f), 2, 4);
                float availRun = MathF.Max(0.70f, maxWalkOut - landDepth - 0.35f);
                float treadD = Math.Clamp(availRun / treads, 0.26f, 0.36f);
                for (var t = 1; t <= treads; t++)
                {
                    float frac = 1f - (float)t / (treads + 1);
                    float treadTop = walkTop + rise * frac;
                    float outCenter = landDepth + (t - 0.5f) * treadD;
                    var dst = (t & 1) == 1 ? step : sidewalk; // alternating subtle tread contrast
                    dst.Add(WallBox(cx, 0f, cz, wRight, wOut, 2.46f, treadTop - stairBot, treadD + 0.02f, (treadTop + stairBot) * 0.5f, outCenter));
                }
            }
        }

        private static (float nx, float nz, float half, float wide)[] BuildWalls(WorldSimBuildingMeta b)
        {
            float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
            float v0 = -u1, v1 = u0;
            return new[]
            {
                (u0, u1, 0.5f * b.Width, b.Depth),
                (-u0, -u1, 0.5f * b.Width, b.Depth),
                (v0, v1, 0.5f * b.Depth, b.Width),
                (-v0, -v1, 0.5f * b.Depth, b.Width),
            };
        }

        private static int FindRoadFacingWall((float nx, float nz, float half, float wide)[] walls, float rdx, float rdz)
        {
            int best = 0; float bestDot = -1e9f;
            for (var i = 0; i < 4; i++)
            {
                float d = walls[i].nx * rdx + walls[i].nz * rdz;
                if (d > bestDot) { bestDot = d; best = i; }
            }
            return best;
        }

        private static Transform3D WallBox(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut,
            float width, float tall, float deep, float yCenter, float outAmt, float lateral = 0f)
        {
            var basis = new Basis(wRight * width, Vector3.Up * MathF.Max(0.02f, tall), wOut * deep);
            var origin = new Vector3(
                cx + wOut.X * outAmt + wRight.X * lateral,
                gy + yCenter,
                cz + wOut.Z * outAmt + wRight.Z * lateral);
            return new Transform3D(basis, origin);
        }

        private void AddRoofDetails(List<Transform3D> roof, WorldSimBuildingMeta b)
        {
            if (b.Height > 5.2f) return;
            float cg = _ground.Sample(b.X, b.Z);
            float roofTop = Mathf.Min(b.Height, 4.1f);
            float roofY = Mathf.Min(b.Y != 0f ? b.Y : cg, cg + 0.62f) + roofTop;
            float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
            float v0 = -u1, v1 = u0;
            float hu = 0.3f * b.Width, hv = 0.3f * b.Depth;
            Transform3D RoofBox(float du, float dv, float sx, float sy, float sz)
            {
                float px = b.X + u0 * du + v0 * dv, pz = b.Z + u1 * du + v1 * dv;
                var basis = new Basis(Vector3.Up, b.YawRad) * Basis.FromScale(new Vector3(sx, sy, sz));
                return new Transform3D(basis, new Vector3(px, roofY + sy * 0.5f, pz));
            }
            float h = Hash2(b.X + 3.1f, b.Z - 1.7f);
            roof.Add(RoofBox(-hu, hv, 1.6f, 1.0f, 1.6f));
            roof.Add(RoofBox(hu, -hv, 0.6f, 0.8f + 0.6f * h, 0.6f));
            roof.Add(RoofBox(hu * 0.2f, hv * 0.4f, 0.9f, 0.35f, 0.9f));
        }

        private static bool IsShopfront(string use)
        {
            if (string.IsNullOrEmpty(use)) return false;
            use = use.ToLowerInvariant();
            return !use.Contains("house") && !use.Contains("park") && !use.Contains("water")
                && !use.Contains("substation") && !use.Contains("lot") && !use.Contains("yard")
                && !use.Contains("plaza") && !use.Contains("empty") && !use.Contains("ruin")
                && !use.Contains("pad") && !use.Contains("field") && !use.Contains("garage")
                && !use.Contains("shed");
        }

        private StandardMaterial3D AddBoxPool(string name, List<Transform3D> xforms, Color albedo, float rough, float metal, Color? emission, float emissionE)
        {
            var mat = new StandardMaterial3D { AlbedoColor = albedo, Roughness = rough, Metallic = metal };
            if (emission is { } e) { mat.EmissionEnabled = true; mat.Emission = e; mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) mm.SetInstanceTransform(i, xforms[i]);
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }

        private void AddSignPool(string name, List<Transform3D> xforms, Texture2D tex)
        {
            var mat = new StandardMaterial3D { AlbedoTexture = tex, Roughness = 0.55f, Metallic = 0f, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new QuadMesh { Size = Vector2.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) mm.SetInstanceTransform(i, xforms[i]);
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        private StandardMaterial3D AddColoredPool(string name, List<Transform3D> xforms, List<Color> cols, float emissionE = 0f, Color? emission = null, float rough = 0.75f, float metal = 0f)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 1f), Roughness = rough, Metallic = metal, VertexColorUseAsAlbedo = true };
            if (emissionE > 0f) { mat.EmissionEnabled = true; mat.Emission = emission ?? new Color(1f, 0.85f, 0.6f); mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }
    }
}
