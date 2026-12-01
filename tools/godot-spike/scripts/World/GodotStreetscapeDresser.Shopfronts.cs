// GodotStreetscapeDresser.Shopfronts.cs — R24-C2 production commercial shopfronts:
// distinct per-business architecture (MARKET/CLINIC/BAKERY/CAFE/TOOLS/CHEMIST/DELI/HARDWARE)
// via .ShopfrontDetails.cs, varied masonry plinths, angled striped awnings, visible backlit
// interior showcase merchandise behind sky-reflective glazing, batched sidewalk life props,
// flush terrain-graded shot-04 cutaway entrance walkway, and urban road-edge scale dressing.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private StandardMaterial3D _shopInteriorMat, _shopLitDisplayMat, _shopWindowGlowMat;

        // Daylight: deep high-contrast interior shadow-box + crisp lit merchandise behind dark low-alpha glass.
        // Night/storm: warm glowing retail interiors illuminating the wet street.
        public void SetNightShopGlow(bool night)
        {
            if (_shopInteriorMat != null)
            {
                _shopInteriorMat.EmissionEnergyMultiplier = night ? 0.46f : 0.04f;
                _shopInteriorMat.Roughness = night ? 0.72f : 0.84f;
            }
            if (_shopLitDisplayMat != null)
                _shopLitDisplayMat.EmissionEnergyMultiplier = night ? 1.15f : 0.38f;
            if (_shopWindowGlowMat != null)
            {
                _shopWindowGlowMat.AlbedoColor = night ? new Color(0.92f, 0.80f, 0.62f, 1.0f) : Colors.White;
                _shopWindowGlowMat.Roughness = night ? 0.12f : 0.05f;
                _shopWindowGlowMat.Metallic = 0.05f;
                _shopWindowGlowMat.EmissionEnergyMultiplier = night ? 0.28f : 0.0f;
            }
        }

        private void RenderShopfronts()
        {
            if (_scene?.Buildings == null) return;
            RenderUrbanRoadEdgeDetails();

            var tex = WordTextures;
            var signQuads = new List<Transform3D>[tex.Length];
            for (var q = 0; q < tex.Length; q++) signQuads[q] = new List<Transform3D>();

            int cutIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            float cutX = 0f, cutZ = 0f;
            bool hasCut = cutIdx >= 0;
            if (hasCut) { var cb = _scene.Buildings[cutIdx]; cutX = cb.X; cutZ = cb.Z; }

            var buf = new ShopfrontBuffers();
            if (hasCut) EmitCutawayEntranceWalkway(_scene.Buildings[cutIdx], buf);

            int signSeq = 0;
            int abandonedStaged = 0;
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
                float bigWide = Mathf.Max(b.Width, b.Depth);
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
                    if (!isFront && !isSide) continue;

                    int word = signSeq++ % tex.Length;
                    ref readonly var arch = ref BusinessArchetypes[word % BusinessArchetypes.Length];
                    float h1 = Hash2(b.X + i * 1.3f, b.Z - i * 1.7f);
                    float scale = isFront ? 1f : 0.72f;
                    float signW = w.wide * (0.58f + 0.24f * h1) * scale;
                    float signH = 0.78f + 0.36f * h1;
                    float signY = Mathf.Clamp(b.Height - (0.52f + 0.45f * h1), 2.88f, 4.10f);
                    float awnDepth = 0.96f + 0.36f * Hash2(b.Z, b.X);

                    buf.Plaque.Add(WallBox(cx, gy, cz, wRight, wOut, signW, signH, 0.22f, signY, 0.34f));
                    buf.PlaqueCol.Add(arch.SignCol);
                    var qbasis = new Basis(wRight * signW, Vector3.Up * signH, wOut);
                    signQuads[word].Add(new Transform3D(qbasis, new Vector3(cx + nx * 0.47f, gy + signY, cz + nz * 0.47f)));
                    buf.Accent.Add(WallBox(cx, gy, cz, wRight, wOut, signW * 0.94f, 0.08f, 0.05f, signY - signH * 0.5f - 0.07f, 0.48f));
                    buf.AccentCol.Add(arch.AwningA);

                    float awnAttachY = Mathf.Min(2.74f, signY - signH * 0.5f - 0.16f);
                    EmitSlopedAwning(cx, gy, cz, wRight, wOut, signW + 0.24f, awnDepth, awnAttachY, in arch, buf);
                    if (!isFront) continue;

                    EmitBusinessEntrance(cx, gy, cz, wRight, wOut, word, in arch, buf);
                    EmitBusinessDisplayWindows(cx, gy, cz, w.wide, wRight, wOut, word, in arch, buf);
                    float wallToRoadEdge = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
                    EmitLowSidewalkAndStairs(cx, gy, cz, w.wide, wallToRoadEdge, wRight, wOut, word, in arch, buf);

                    // Stage 3 grounded abandoned curbside delivery vignettes strictly inside the parking bay (Shot 07 Major #15).
                    float distFocusSq = (b.X - _focus.X) * (b.X - _focus.X) + (b.Z - _focus.Y) * (b.Z - _focus.Y);
                    if (abandonedStaged < 3 && (word == 0 || word == 5 || word == 2)
                        && road.HalfWidth >= 3.8f && wallToRoadEdge >= 1.8f && w.wide >= 7.5f
                        && distFocusSq >= 16f * 16f && distFocusSq <= 92f * 92f)
                    {
                        float bayX = cx + nx * (wallToRoadEdge + 1.28f), bayZ = cz + nz * (wallToRoadEdge + 1.28f);
                        float bayDeckY = _ground.Sample(bayX, bayZ) + 0.24f;
                        EmitAbandonedCurbsideDeliveryVignette(cx, bayDeckY, cz, wallToRoadEdge, wRight, wOut, withVan: abandonedStaged < 2, buf);
                        abandonedStaged++;
                    }
                }
                AddRoofDetails(buf.Roof, b);
            }

            GD.Print($"[SHOPFRONTS] placedSigns={buf.Plaque.Count} windows={buf.Glass.Count} roofs={buf.Roof.Count}");
            FlushShopfrontPools(buf, signQuads, tex);
        }

        private void FlushShopfrontPools(ShopfrontBuffers buf, List<Transform3D>[] signQuads, Texture2D[] tex)
        {
            if (buf.Plaque.Count == 0 && buf.Sidewalk.Count == 0) return;
            if (buf.Plaque.Count > 0) AddColoredPool("ShopSigns", buf.Plaque, buf.PlaqueCol, rough: 0.62f);
            for (var w = 0; w < tex.Length; w++)
                if (signQuads[w].Count > 0) AddSignPool($"ShopWord{w}", signQuads[w], tex[w]);
            if (buf.Accent.Count > 0) AddColoredPool("ShopSignAccent", buf.Accent, buf.AccentCol, rough: 0.55f);
            if (buf.Awning.Count > 0) AddColoredPool("ShopAwnings", buf.Awning, buf.AwningCol, rough: 0.82f);
            if (buf.Trim.Count > 0) AddColoredPool("ShopFacadeTrim", buf.Trim, buf.TrimCol, rough: 0.36f, metal: 0.32f);
            if (buf.Interior.Count > 0)
            {
                _shopInteriorMat = AddColoredPool("ShopInteriorDisplays", buf.Interior, buf.InteriorCol,
                    emissionE: 0.04f, emission: new Color(1.0f, 0.88f, 0.68f), rough: 0.84f, metal: 0.04f);
            }
            if (buf.LitDisplay.Count > 0)
            {
                _shopLitDisplayMat = AddColoredPool("ShopLitMerchandise", buf.LitDisplay, buf.LitDisplayCol,
                    emissionE: 0.38f, emission: new Color(1.0f, 0.92f, 0.78f), rough: 0.64f, metal: 0.08f);
            }
            if (buf.Glass.Count > 0)
                _shopWindowGlowMat = AddColoredGlassPool("ShopWindowGlow", buf.Glass, buf.GlassCol);
            if (buf.Step.Count > 0) AddColoredPool("ShopStep", buf.Step, buf.StepCol, rough: 0.86f);
            if (buf.Sidewalk.Count > 0) AddBoxPool("ShopSidewalk", buf.Sidewalk, new Color(0.75f, 0.73f, 0.69f), 0.90f, 0f, null, 0f);
            if (buf.Kerb.Count > 0) AddBoxPool("ShopKerb", buf.Kerb, new Color(0.56f, 0.55f, 0.52f), 0.88f, 0f, null, 0f);
            if (buf.Plinth.Count > 0) AddColoredPool("ShopPlinth", buf.Plinth, buf.PlinthCol, rough: 0.88f);
            if (buf.Props.Count > 0) AddColoredPool("ShopSidewalkProps", buf.Props, buf.PropsCol, rough: 0.78f, metal: 0.12f);
            if (buf.Roof.Count > 0) AddBoxPool("ShopRoofKit", buf.Roof, new Color(0.36f, 0.37f, 0.39f), 0.72f, 0.22f, null, 0f);
        }

        // Shot-04 cutaway supermarket: bridges cleanly from the brown doorway right across the GodotLotGrader-raised
        // green verge to the roadside curb (+0.045m above graded verge so grass NEVER pokes through and ZERO strip
        // isolates on the asphalt!).
        private void EmitCutawayEntranceWalkway(WorldSimBuildingMeta cb, ShopfrontBuffers buf)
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

            // Gather nearby buildings (within 32m) to evaluate exact GodotLotGrader verge elevation across the green strip.
            var nearBldgs = CollectBuildingsNear(cb.X, cb.Z, 32f);
            float wallToKerb = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
            float reach = Math.Clamp(wallToKerb - 0.10f, 2.2f, 9.5f);
            float doorLat = -w.wide * 0.22f;
            float walkW = Math.Clamp(w.wide * 0.46f, 3.6f, 5.2f);
            float roadEdgeY = _ground.Sample(cx + nx * (reach + 0.15f), cz + nz * (reach + 0.15f)) + 0.08f;

            // Continuous 6-slice LOW ground-hugging concrete path strictly clamped <= +0.34m above raw local ground
            // (NEVER uses unclamped cb.Y — kills the 5m white stadium bleacher regression in shots 04/07/08 permanently!).
            const int slices = 6;
            float startOut = -0.10f;
            float spanOut = reach - startOut;
            float sliceD = spanOut / slices;
            float maxLiftAboveGround = 0f;
            for (var s = 0; s < slices; s++)
            {
                float outMid = startOut + (s + 0.5f) * sliceD;
                float sx = cx + nx * outMid + wRight.X * doorLat;
                float sz = cz + nz * outMid + wRight.Z * doorLat;
                float rawG = _ground.Sample(sx, sz);
                float gradedVerge = SampleMaxGradedVergeY(sx, sz, wRight, walkW * 0.48f, nearBldgs);
                float topY = Math.Clamp(Mathf.Max(rawG + 0.12f, gradedVerge + 0.05f), rawG + 0.10f, rawG + 0.34f);
                float botY = rawG - 0.30f;
                maxLiftAboveGround = Mathf.Max(maxLiftAboveGround, topY - rawG);
                buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, topY - botY, sliceD + 0.10f, (topY + botY) * 0.5f, outMid, doorLat));
                for (int side = -1; side <= 1; side += 2)
                    buf.Kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, 0.18f, (topY + 0.015f) - botY, sliceD + 0.10f, (topY + 0.015f + botY) * 0.5f, outMid, doorLat + side * (walkW * 0.5f + 0.08f)));
            }

            // Facade concrete forecourt apron tucked along the street-facing wall + low doorway threshold (clamped <= +0.34m).
            float apronX = cx + nx * 0.55f, apronZ = cz + nz * 0.55f;
            float rawApronG = _ground.Sample(apronX, apronZ);
            float apronGraded = SampleMaxGradedVergeY(apronX, apronZ, wRight, w.wide * 0.45f, nearBldgs);
            float apronTop = Math.Clamp(Mathf.Max(rawApronG + 0.12f, apronGraded + 0.05f), rawApronG + 0.10f, rawApronG + 0.34f);
            maxLiftAboveGround = Mathf.Max(maxLiftAboveGround, apronTop - rawApronG);
            buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, w.wide + 0.30f, apronTop - (rawApronG - 0.30f), 1.15f, (apronTop + rawApronG - 0.30f) * 0.5f, 0.50f));
            buf.Step.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW + 0.2f, 0.12f, 0.72f, apronTop + 0.02f, 0.34f, doorLat));
            buf.StepCol.Add(new Color(0.60f, 0.58f, 0.55f));
            float kerbRawG = _ground.Sample(cx + nx * (reach - 0.06f) + wRight.X * doorLat, cz + nz * (reach - 0.06f) + wRight.Z * doorLat);
            float kerbTop = Math.Clamp(roadEdgeY + 0.26f, kerbRawG + 0.18f, kerbRawG + 0.35f);
            buf.Kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW + 0.36f, kerbTop - (kerbRawG - 0.25f), 0.24f, (kerbTop + kerbRawG - 0.25f) * 0.5f, reach - 0.06f, doorLat));
            GD.Print($"[CUTAWAY_WALK] width={walkW:F1}m reach={reach:F2}m wallToKerb={wallToKerb:F2}m maxLiftAboveGround={maxLiftAboveGround:F2}m");
        }

        private List<WorldSimBuildingMeta> CollectBuildingsNear(float x, float z, float radius)
        {
            var list = new List<WorldSimBuildingMeta>(8);
            float r2 = radius * radius;
            foreach (var b in _scene.Buildings)
                if ((b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z) <= r2) list.Add(b);
            return list;
        }

        // Mirrors GodotLotGrader.Grade across local neighbors + 4m terrain-quad corners so walkway always clears grass.
        private float SampleMaxGradedVergeY(float x, float z, Vector3 wRight, float halfSpan, List<WorldSimBuildingMeta> nearBldgs)
        {
            float maxY = float.MinValue;
            for (int k = -1; k <= 1; k++)
            {
                float px = x + wRight.X * (k * halfSpan);
                float pz = z + wRight.Z * (k * halfSpan);
                maxY = Mathf.Max(maxY, SampleLocalGradedPoint(px, pz, nearBldgs));
                // Check nearest 4m terrain grid corner to beat linear quad interpolation ridges on sloped verges
                float gx = MathF.Round(px / 4f) * 4f, gz = MathF.Round(pz / 4f) * 4f;
                maxY = Mathf.Max(maxY, SampleLocalGradedPoint(gx, gz, nearBldgs));
            }
            return maxY;
        }

        private float SampleLocalGradedPoint(float x, float z, List<WorldSimBuildingMeta> nearBldgs)
        {
            float rawY = _ground.Sample(x, z);
            if (ResidentialPodiumGrader.FindNearestRoad(_scene, x, z) is { } r && r.Dist < r.HalfWidth + 0.5f)
                return rawY;
            float bestT = 0f, bestPad = rawY;
            foreach (var b in nearBldgs)
            {
                float c = MathF.Cos(b.YawRad), s = MathF.Sin(b.YawRad);
                float rx = x - b.X, rz = z - b.Z;
                float lx = MathF.Max(MathF.Abs(c * rx - s * rz) - MathF.Max(1f, b.Width * 0.5f), 0f);
                float lz = MathF.Max(MathF.Abs(s * rx + c * rz) - MathF.Max(1f, b.Depth * 0.5f), 0f);
                float d = MathF.Sqrt(lx * lx + lz * lz);
                if (d >= 18f) continue;
                float u = 1f - d / 18f;
                float t = u * u * (3f - 2f * u);
                if (t <= bestT) continue;
                bestT = t;
                float bg = _ground.Sample(b.X, b.Z);
                float bFloor = Math.Clamp(b.Y != 0f ? b.Y : bg, bg - 0.30f, bg + 0.62f);
                bestPad = bFloor - GodotLotGrader.Stem;
            }
            return rawY + (bestPad - rawY) * bestT;
        }

        // Low continuous 0.16m pedestrian sidewalk + kerb lip + varied masonry plinth + aligned stairs + sidewalk props.
        private void EmitLowSidewalkAndStairs(
            float cx, float gy, float cz, float wide, float wallToRoadEdge,
            Vector3 wRight, Vector3 wOut, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float nx = wOut.X, nz = wOut.Z;
            float maxWalkOut = wallToRoadEdge > 1.2f ? Math.Clamp(wallToRoadEdge - 0.08f, 2.2f, 3.6f) : 2.9f;
            float walkInner = 0.44f;
            float walkDepth = MathF.Max(1.6f, maxWalkOut - walkInner);
            float walkMid = walkInner + walkDepth * 0.5f;

            float gL = _ground.Sample(cx + nx * maxWalkOut - wRight.X * wide * 0.45f, cz + nz * maxWalkOut - wRight.Z * wide * 0.45f);
            float gC = _ground.Sample(cx + nx * maxWalkOut, cz + nz * maxWalkOut);
            float gR = _ground.Sample(cx + nx * maxWalkOut + wRight.X * wide * 0.45f, cz + nz * maxWalkOut + wRight.Z * wide * 0.45f);
            float minG = Mathf.Min(gL, Mathf.Min(gC, gR));
            float walkTop = Mathf.Min((gL + gC + gR) / 3f + 0.16f, gy - 0.02f);
            float walkBot = minG - 0.35f;
            float walkW = wide + 2.6f;

            buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, walkTop - walkBot, walkDepth, (walkTop + walkBot) * 0.5f, walkMid));
            buf.Kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, (walkTop + 0.015f) - walkBot, 0.22f, (walkTop + 0.015f + walkBot) * 0.5f, maxWalkOut - 0.10f));

            float rise = gy - walkTop;
            if (rise > 0.06f)
            {
                float plTop = gy - 0.01f, plBot = walkTop - 0.15f;
                buf.Plinth.Add(WallBox(cx, 0f, cz, wRight, wOut, wide + 0.10f, plTop - plBot, 0.54f, (plTop + plBot) * 0.5f, 0.26f));
                buf.PlinthCol.Add(arch.PlinthCol);
            }

            float landDepth = 0.68f;
            float stairBot = walkTop - 0.08f;
            float stairW = MathF.Max(2.2f, arch.DoorWidth + 0.68f);
            if (rise > 0.10f)
            {
                buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, stairW, (gy - 0.01f) - stairBot, landDepth, (gy - 0.01f + stairBot) * 0.5f, landDepth * 0.5f));
                int treads = Math.Clamp((int)MathF.Ceiling(rise / 0.17f), 2, 4);
                float availRun = MathF.Max(0.70f, maxWalkOut - landDepth - 0.35f);
                float treadD = Math.Clamp(availRun / treads, 0.26f, 0.36f);
                for (var t = 1; t <= treads; t++)
                {
                    float frac = 1f - (float)t / (treads + 1);
                    float treadTop = walkTop + rise * frac;
                    float outCenter = landDepth + (t - 0.5f) * treadD;
                    if ((t & 1) == 1)
                    {
                        buf.Step.Add(WallBox(cx, 0f, cz, wRight, wOut, stairW - 0.06f, treadTop - stairBot, treadD + 0.02f, (treadTop + stairBot) * 0.5f, outCenter));
                        buf.StepCol.Add(arch.PlinthCol.Lightened(0.12f));
                    }
                    else
                    {
                        buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, stairW - 0.06f, treadTop - stairBot, treadD + 0.02f, (treadTop + stairBot) * 0.5f, outCenter));
                    }
                }
                // Low masonry stair cheek-walls flanking the steps for architectural grounding
                float cheekRun = landDepth + treads * treadD;
                for (int side = -1; side <= 1; side += 2)
                {
                    buf.Plinth.Add(WallBox(cx, 0f, cz, wRight, wOut, 0.16f, (gy + 0.06f) - stairBot, cheekRun, (gy + 0.06f + stairBot) * 0.5f, cheekRun * 0.5f, side * (stairW * 0.5f + 0.06f)));
                    buf.PlinthCol.Add(arch.PlinthCol.Darkened(0.06f));
                }
            }

            EmitBusinessSidewalkProps(cx, walkTop, cz, wide, walkMid, wRight, wOut, wordIdx, in arch, buf);
        }

        private static (float nx, float nz, float half, float wide)[] BuildWalls(WorldSimBuildingMeta b)
        {
            float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
            float v0 = -u1, v1 = u0;
            return new[]
            {
                (u0, u1, 0.5f * b.Width, b.Depth), (-u0, -u1, 0.5f * b.Width, b.Depth),
                (v0, v1, 0.5f * b.Depth, b.Width), (-v0, -v1, 0.5f * b.Depth, b.Width),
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
                cx + wOut.X * outAmt + wRight.X * lateral, gy + yCenter, cz + wOut.Z * outAmt + wRight.Z * lateral);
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

        private StandardMaterial3D AddColoredGlassPool(string name, List<Transform3D> xforms, List<Color> cols)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                Roughness = 0.06f, Metallic = 0.06f, MetallicSpecular = 0.88f,
                EmissionEnabled = true, Emission = new Color(1f, 0.78f, 0.46f), EmissionEnergyMultiplier = 0.0f
            };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }
    }
}
