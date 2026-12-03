// GodotStreetscapeDresser.Shopfronts.cs — R26-A2 production commercial shopfronts: distinct per-business
// architecture via .ShopfrontDetails.cs + .AbandonedCurb.cs, wall-to-curb continuous paved promenade,
// side/service-door Juliet stoops (04 #9), and whole-polyline profileY-aligned urban road edges.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private StandardMaterial3D _shopInteriorMat, _shopLitDisplayMat, _shopWindowGlowMat, _shopDoorLiteMat,
            _shopUpperWinMat, _shopUpperTrimMat, _shopShowcaseBackMat;

        // Daylight: 0.0 additive emission on ShopLitMerchandise so vivid red/green/orange/blue vertex colors stay 100% punchy!
        // Storm: warm ground-floor retail glow while upper-storey bays remain dark recessed slate-blue glass.
        // True night (AmbientLightSkyContribution < 0.05): selective warm-amber upper windows + subtle warm trim spill.
        public void SetNightShopGlow(bool night)
        {
            var worldEnv = FindWorldEnvironment();
            bool trueNight = night && worldEnv?.Environment != null && worldEnv.Environment.AmbientLightSkyContribution < 0.05f;
            if (_shopInteriorMat != null)
            {
                _shopInteriorMat.EmissionEnergyMultiplier = night ? 0.38f : 0.0f;
                _shopInteriorMat.Roughness = night ? 0.72f : 0.86f;
            }
            if (_shopLitDisplayMat != null)
                _shopLitDisplayMat.EmissionEnergyMultiplier = night ? 0.65f : 0.0f;
            if (_shopDoorLiteMat != null)
                _shopDoorLiteMat.EmissionEnergyMultiplier = night ? 0.72f : 0.24f;
            if (_shopShowcaseBackMat != null)
                _shopShowcaseBackMat.EmissionEnergyMultiplier = night ? 0.24f : 0.10f;
            if (_shopUpperWinMat != null)
            {
                _shopUpperWinMat.AlbedoColor = trueNight ? new Color(0.92f, 0.78f, 0.54f) : new Color(0.14f, 0.20f, 0.28f);
                _shopUpperWinMat.Roughness = trueNight ? 0.26f : 0.08f;
                _shopUpperWinMat.Metallic = trueNight ? 0.14f : 0.35f;
                _shopUpperWinMat.EmissionEnergyMultiplier = trueNight ? 0.56f : 0.0f;
            }
            if (_shopUpperTrimMat != null)
                _shopUpperTrimMat.EmissionEnergyMultiplier = trueNight ? 0.30f : 0.0f;
            if (_shopWindowGlowMat != null)
            {
                _shopWindowGlowMat.AlbedoColor = night ? new Color(0.92f, 0.80f, 0.62f, 1.0f) : Colors.White;
                _shopWindowGlowMat.Roughness = night ? 0.10f : 0.05f;
                _shopWindowGlowMat.Metallic = 0.25f;
                _shopWindowGlowMat.EmissionEnergyMultiplier = night ? 0.24f : 0.0f;
            }
        }

        private void RenderShopfronts()
        {
            if (_scene?.Buildings == null) return;

            var tex = WordTextures;
            var signQuads = new List<Transform3D>[tex.Length];
            for (var q = 0; q < tex.Length; q++) signQuads[q] = new List<Transform3D>();

            // Compute DensestCluster town anchor FIRST so RenderUrbanRoadEdgeDetails covers the actual town (3.6km from _focus)!
            int cutIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            float cutX = 0f, cutZ = 0f;
            bool hasCut = cutIdx >= 0;
            if (hasCut) { var cb = _scene.Buildings[cutIdx]; cutX = cb.X; cutZ = cb.Z; }
            float townX = hasCut ? cutX : _focus.X, townZ = hasCut ? cutZ : _focus.Y;
            RenderUrbanRoadEdgeDetails(new Vector2(townX, townZ));

            var buf = new ShopfrontBuffers();
            var doorLiteXf = new List<Transform3D>(128);
            var doorLiteCol = new List<Color>(128);
            var up = new UpperAndShowcaseBuffers();
            var stock = new MarketStockBuffers();
            var heightTiers = ComputeCommercialHeightTiers(_scene.Buildings);
            var abandonedAnchors = new List<Vector2>(16);
            var cartAnchors = new List<Vector2>(8);

            int signSeq = 0;
            for (int bIdx = 0; bIdx < _scene.Buildings.Count; bIdx++) DressLot(bIdx);
            GD.Print($"[SHOPFRONTS] placedSigns={buf.Plaque.Count} windows={buf.Glass.Count} upperBays={up.UpperWin.Count} produceSpheres={stock.Spheres.Count} bottles={stock.Cylinders.Count} roofs={buf.Roof.Count} abandonedVignettes={abandonedAnchors.Count}");
            FlushShopfrontPools(buf, signQuads, tex, doorLiteXf, doorLiteCol, up, stock);

            void DressLot(int bIdx)
            {
                var b = _scene.Buildings[bIdx];
                if (IsShopfront(b.Use) && DressAuthoredShop(bIdx, b, townX, townZ, abandonedAnchors, cartAnchors, buf)) return;
                if (hasCut)
                {
                    float dCutSq = (b.X - cutX) * (b.X - cutX) + (b.Z - cutZ) * (b.Z - cutZ);
                    if (dCutSq < 24f * 24f)
                    {
                        if (bIdx != cutIdx && dCutSq >= 36f)
                            TryEmitCutawayNeighborUpperRow(b, heightTiers[bIdx], townX, townZ, buf, up);
                        return;
                    }
                }
                if (!IsShopfront(b.Use) || b.Width < 4f || b.Depth < 4f) return;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
                if (near == null) return;
                var road = near.Value;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                if (rdx * rdx + rdz * rdz > 28f * 28f) return;

                var walls = BuildWalls(b);
                int door = FindRoadFacingWall(walls, rdx, rdz);
                float bigWide = Mathf.Max(b.Width, b.Depth);
                float centerGround = _ground.Sample(b.X, b.Z);
                float gy = Mathf.Min(b.Y != 0f ? b.Y : centerGround, centerGround + 0.62f);

                for (int i = 0; i < walls.Length; i++) DressWall(i);
                AddRoofDetails(buf.Roof, b);

                void DressWall(int i)
                {
                    var w = walls[i];
                    if (w.wide < 3f) return;
                    float nx = w.nx, nz = w.nz;
                    float cx = b.X + nx * w.half, cz = b.Z + nz * w.half;
                    var wRight = new Vector3(nz, 0f, -nx);
                    var wOut = new Vector3(nx, 0f, nz);

                    bool isFront = i == door;
                    bool isSide = !isFront && w.wide >= bigWide - 0.5f && w.wide >= 10f;
                    int word = (isFront || isSide) ? signSeq++ % tex.Length : -1;
                    float upperBaseY = Mathf.Min(gy, centerGround);
                    if (!(isFront && word == 3))
                        TryEmitGroundedUpperWindowRow(b, heightTiers[bIdx], cx, upperBaseY, cz, w.wide, wRight, wOut, isFront, townX, townZ, buf, up);
                    if (!isFront && !isSide) { if (w.wide >= bigWide * 0.5f) EmitSideServiceStoop(cx, gy, cz, wRight, wOut, buf); return; }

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
                    if (isSide) EmitSideServiceStoop(cx, gy, cz, wRight, wOut, buf);
                    if (!isFront) return;

                    EmitBusinessEntrance(cx, gy, cz, wRight, wOut, word, in arch, buf);
                    EmitBrightEntranceOverlay(cx, gy, cz, wRight, wOut, in arch, buf, doorLiteXf, doorLiteCol);
                    EmitBusinessDisplayWindows(cx, gy, cz, w.wide, wRight, wOut, word, in arch, buf);
                    EmitShowcaseWarmBackingAndProduce(cx, gy, cz, w.wide, wRight, wOut, word, in arch, buf, up, stock);
                    if (word == 3)
                        TryEmitCafeUpperFacade(b, heightTiers[bIdx], cx, upperBaseY, cz, w.wide, signW, wRight, wOut, townX, townZ, buf, up);
                    float wallToRoadEdge = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
                    EmitLowSidewalkAndStairs(cx, gy, cz, w.wide, wallToRoadEdge, wRight, wOut, word, in arch, buf);
                    TryStageAbandonedCurbsideVignette(cx, cz, w.wide, wallToRoadEdge, road.HalfWidth, wRight, wOut, word, townX, townZ, abandonedAnchors, cartAnchors, buf);
                }
            }
        }

        // R29-C4 (05 #9): crisp pale cream/aluminum door frame, mullion, amber lites, steel bars/brass levers and granite sill.
        private static void EmitBrightEntranceOverlay(
            float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, in ShopArchetype arch,
            ShopfrontBuffers buf, List<Transform3D> doorLiteXf, List<Color> doorLiteCol)
        {
            float dw = arch.DoorWidth, half = dw * 0.5f;
            var frameCol = new Color(0.76f, 0.74f, 0.70f);
            var amberLite = new Color(0.74f, 0.62f, 0.42f);
            var steelBar = new Color(0.84f, 0.86f, 0.89f);
            var brassCol = new Color(0.92f, 0.78f, 0.34f);

            // Crisp pale cream / brushed-aluminum outer jambs, cornice header & transom bar (proud of dark recess)
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.13f, 2.46f, 0.07f, 1.23f, 0.215f, -half - 0.055f), frameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.13f, 2.46f, 0.07f, 1.23f, 0.215f, half + 0.055f), frameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.28f, 0.15f, 0.09f, 2.47f, 0.225f), frameCol);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw + 0.08f, 0.09f, 0.07f, 2.02f, 0.215f), frameCol);

            // Warm amber backlit transom fanlight + dark interior shelving/counter depth & glossy sky streaks behind door glass
            doorLiteXf.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.18f, 0.28f, 0.04f, 2.22f, 0.120f));
            doorLiteCol.Add(amberLite.Lightened(0.10f));
            EmitDoorInteriorDepthAndReflections(cx, gy, cz, dw, wRight, wOut, arch.DoubleDoor, buf);

            if (arch.DoubleDoor)
            {
                float leafW = half - 0.15f;
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.10f, 2.00f, 0.07f, 1.00f, 0.215f), frameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 0.10f, 0.06f, 1.02f, 0.215f), frameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.12f, 0.045f, 0.05f, 1.50f, 0.215f), frameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.06f, 0.36f, 0.05f, 0.22f, 0.215f), new Color(0.60f, 0.57f, 0.52f));
                for (int s = -1; s <= 1; s += 2)
                {
                    float leafLat = s * (half * 0.50f + 0.02f);
                    doorLiteXf.Add(WallBox(cx, gy, cz, wRight, wOut, leafW, 0.88f, 0.04f, 1.50f, 0.120f, leafLat));
                    doorLiteCol.Add(amberLite);
                    doorLiteXf.Add(WallBox(cx, gy, cz, wRight, wOut, leafW, 0.44f, 0.04f, 0.68f, 0.120f, leafLat));
                    doorLiteCol.Add(amberLite.Darkened(0.10f));
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, leafW - 0.08f, 0.065f, 0.055f, 1.02f, 0.265f, leafLat), steelBar);
                    AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.06f, 0.26f, 0.065f, 1.02f, 0.275f, s * 0.16f), brassCol);
                }
            }
            else
            {
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.98f, 0.06f, 1.00f, 0.215f, -half + 0.08f), frameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.09f, 1.98f, 0.06f, 1.00f, 0.215f, half - 0.08f), frameCol);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.10f, 0.10f, 0.06f, 1.02f, 0.215f), frameCol);
                doorLiteXf.Add(WallBox(cx, gy, cz, wRight, wOut, dw - 0.30f, 0.86f, 0.04f, 1.50f, 0.120f));
                doorLiteCol.Add(amberLite);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, dw - 0.38f, 0.06f, 0.055f, 1.02f, 0.265f), steelBar);
                AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.16f, 0.045f, 0.07f, 1.02f, 0.285f, half - 0.24f), brassCol);
            }

            // Crisp pale stone/granite threshold sill at the top of the entrance stairs
            buf.Step.Add(WallBox(cx, gy, cz, wRight, wOut, dw + 0.44f, 0.13f, 0.54f, 0.065f, 0.30f));
            buf.StepCol.Add(new Color(0.76f, 0.75f, 0.71f));
        }

        // R45-C4 #8: alley-facing side door gets a grounded steel fire-escape (0.75 m balcony + stair to the ground) when >= 0.9 m clear, else a flush dark-framed window trim that never protrudes — so the wall is never left bare.
        private void EmitSideServiceStoop(float cx, float gy, float cz, Vector3 wRight, Vector3 wOut, ShopfrontBuffers buf)
        {
            var steel = new Color(0.28f, 0.30f, 0.33f);
            if (_fields != null && _fields.InsideBuilding(cx + wOut.X * 0.9f, cz + wOut.Z * 0.9f, 0.12f)) { AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 1.1f, 1.3f, 0.04f, 1.2f, 0.03f), steel); for (int s = -1; s <= 1; s += 2) AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.08f, 1.3f, 0.06f, 1.2f, 0.05f, s * 0.55f), steel); return; }
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 1.5f, 0.08f, 0.75f, 0.0f, 0.375f), steel);
            AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 1.5f, 0.05f, 0.05f, 1.02f, 0.73f), steel);
            for (int s = -1; s <= 1; s += 2) AddTrim(buf, WallBox(cx, gy, cz, wRight, wOut, 0.05f, 1.02f, 0.05f, 0.51f, 0.73f, s * 0.72f), steel);
            float drop = gy - _ground.Sample(cx + wOut.X * 0.95f, cz + wOut.Z * 0.95f);
            for (int t = 1; t <= 3; t++) AddTrim(buf, WallBox(cx, gy - drop * t / 3f, cz, wRight, wOut, 0.9f, 0.06f, 0.26f, 0.0f, 0.75f + t * 0.24f), steel);
        }

        private void FlushShopfrontPools(
            ShopfrontBuffers buf, List<Transform3D>[] signQuads, Texture2D[] tex,
            List<Transform3D> doorLiteXf, List<Color> doorLiteCol, UpperAndShowcaseBuffers up, MarketStockBuffers stock)
        {
            if (buf.Plaque.Count == 0 && buf.Sidewalk.Count == 0) return;
            if (buf.Plaque.Count > 0) AddColoredPool("ShopSigns", buf.Plaque, buf.PlaqueCol, rough: 0.62f);
            for (var w = 0; w < tex.Length; w++)
                if (signQuads[w].Count > 0) AddSignPool($"ShopWord{w}", signQuads[w], tex[w]);
            if (buf.Accent.Count > 0) AddColoredPool("ShopSignAccent", buf.Accent, buf.AccentCol, rough: 0.55f);
            if (buf.Awning.Count > 0) AddColoredPool("ShopAwnings", buf.Awning, buf.AwningCol, rough: 0.82f);
            if (buf.Trim.Count > 0) AddColoredPool("ShopFacadeTrim", buf.Trim, buf.TrimCol, rough: 0.36f, metal: 0.32f);
            if (buf.Interior.Count > 0)
                _shopInteriorMat = AddColoredPool("ShopInteriorDisplays", buf.Interior, buf.InteriorCol, emissionE: 0.0f, emission: new Color(1.0f, 0.86f, 0.64f), rough: 0.86f, metal: 0.04f);
            if (buf.LitDisplay.Count > 0)
                _shopLitDisplayMat = AddColoredPool("ShopLitMerchandise", buf.LitDisplay, buf.LitDisplayCol, emissionE: 0.0f, emission: new Color(1.0f, 0.90f, 0.72f), rough: 0.56f, metal: 0.06f);
            if (doorLiteXf.Count > 0)
                _shopDoorLiteMat = AddColoredPool("ShopEntranceDoorLites", doorLiteXf, doorLiteCol, emissionE: 0.24f, emission: new Color(0.92f, 0.78f, 0.52f), rough: 0.42f, metal: 0.04f);
            if (up.ShowcaseBack.Count > 0)
                _shopShowcaseBackMat = AddColoredPool("ShopShowcaseBacking", up.ShowcaseBack, up.ShowcaseBackCol, emissionE: 0.10f, emission: new Color(0.72f, 0.64f, 0.52f), rough: 0.78f, metal: 0.04f);
            if (up.UpperWin.Count > 0)
            {
                _shopUpperWinMat = AddColoredPool("ShopUpperFloorWindows", up.UpperWin, up.UpperWinCol, emissionE: 0.0f, emission: new Color(0.94f, 0.70f, 0.36f), rough: 0.08f, metal: 0.35f);
                _shopUpperWinMat.AlbedoColor = new Color(0.14f, 0.20f, 0.28f);
            }
            if (up.UpperTrim.Count > 0)
                _shopUpperTrimMat = AddColoredPool("ShopUpperTrim", up.UpperTrim, up.UpperTrimCol, emissionE: 0.0f, emission: new Color(0.40f, 0.32f, 0.22f), rough: 0.78f, metal: 0.08f);
            FlushMarketStockPools(stock);
            if (buf.Glass.Count > 0) _shopWindowGlowMat = AddColoredGlassPool("ShopWindowGlow", buf.Glass, buf.GlassCol);
            if (buf.Step.Count > 0) AddColoredPool("ShopStep", buf.Step, buf.StepCol, rough: 0.86f);
            if (buf.Sidewalk.Count > 0) AddBoxPool("ShopSidewalk", buf.Sidewalk, new Color(0.52f, 0.51f, 0.48f), 0.92f, 0f, null, 0f);
            if (buf.Kerb.Count > 0) AddBoxPool("ShopKerb", buf.Kerb, new Color(0.56f, 0.55f, 0.52f), 0.92f, 0f, null, 0f);
            if (buf.Plinth.Count > 0) AddColoredPool("ShopPlinth", buf.Plinth, buf.PlinthCol, rough: 0.88f);
            if (buf.Props.Count > 0) AddColoredPool("ShopSidewalkProps", buf.Props, buf.PropsCol, rough: 0.78f, metal: 0.12f);
            if (buf.Roof.Count > 0) AddBoxPool("ShopRoofKit", buf.Roof, new Color(0.36f, 0.37f, 0.39f), 0.72f, 0.22f, null, 0f);
        }

        // Continuous wall-to-curb pedestrian promenade (+1.9m wider on both ends & bridged across the +0.31m green verge
        // flush to the street curb!) so DELI, CAFE, MARKET, CLINIC & BAKERY share ONE unbroken sidewalk (kills 05 #10).
        private void EmitLowSidewalkAndStairs(
            float cx, float gy, float cz, float wide, float wallToRoadEdge,
            Vector3 wRight, Vector3 wOut, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            float nx = wOut.X, nz = wOut.Z;
            float maxWalkOut = wallToRoadEdge > 0.9f ? Math.Clamp(wallToRoadEdge - 0.02f, 2.2f, 8.2f) : 3.2f;
            float walkInner = 0.24f;
            float walkDepth = MathF.Max(1.8f, maxWalkOut - walkInner);
            float walkMid = walkInner + walkDepth * 0.5f;

            float edgeX = cx + nx * maxWalkOut, edgeZ = cz + nz * maxWalkOut;
            float gL = _ground.Sample(edgeX - wRight.X * wide * 0.45f, edgeZ - wRight.Z * wide * 0.45f);
            float gC = _ground.Sample(edgeX, edgeZ);
            float gR = _ground.Sample(edgeX + wRight.X * wide * 0.45f, edgeZ + wRight.Z * wide * 0.45f);
            float minG = Mathf.Min(gL, Mathf.Min(gC, gR));
            float maxG = Mathf.Max(gL, Mathf.Max(gC, gR));
            float roadDeckY = SampleNearestRoadDeckY(edgeX, edgeZ);
            // Clear ZomberaRoads' +0.31m green verge across the full shopfront width & align flush with boulevard concrete apron!
            float walkTop = Mathf.Min(Mathf.Max(maxG + 0.395f, roadDeckY + 0.175f), gy - 0.02f);
            float walkBot = minG - 0.38f;
            float walkW = wide + 3.8f;

            buf.Sidewalk.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, walkTop - walkBot, walkDepth, (walkTop + walkBot) * 0.5f, walkMid));
            buf.Kerb.Add(WallBox(cx, 0f, cz, wRight, wOut, walkW, (walkTop + 0.02f) - walkBot, 0.26f, (walkTop + 0.02f + walkBot) * 0.5f, maxWalkOut - 0.12f));
            EmitShopSidewalkEndDropRetaining(cx, walkTop, cz, walkW, walkInner, walkDepth, wRight, wOut, buf);

            float rise = gy - walkTop;
            if (rise > 0.05f)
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
                float availRun = MathF.Max(0.70f, maxWalkOut - landDepth - 0.45f);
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
                float cheekRun = landDepth + treads * treadD;
                for (int side = -1; side <= 1; side += 2)
                {
                    buf.Plinth.Add(WallBox(cx, 0f, cz, wRight, wOut, 0.16f, (gy + 0.06f) - stairBot, cheekRun, (gy + 0.06f + stairBot) * 0.5f, cheekRun * 0.5f, side * (stairW * 0.5f + 0.06f)));
                    buf.PlinthCol.Add(arch.PlinthCol.Darkened(0.06f));
                }
            }

            EmitBusinessSidewalkProps(cx, walkTop, cz, wide, walkMid, wRight, wOut, wordIdx, in arch, buf);
            EmitEntranceDeliveryProps(cx, walkTop, cz, wide, maxWalkOut, wRight, wOut, wordIdx, in arch, buf);
        }

        // Architectural light-grey concrete retaining end-cap + pale beveled coping + galvanized guardrail when a
        // standalone shopfront sidewalk ends in a >0.35m sheer drop beside a building (never blocks adjacent shops).
        private void EmitShopSidewalkEndDropRetaining(
            float cx, float walkTop, float cz, float walkW, float walkInner, float walkDepth,
            Vector3 wRight, Vector3 wOut, ShopfrontBuffers buf)
        {
            float halfW = walkW * 0.5f;
            float walkMid = walkInner + walkDepth * 0.5f;
            var wallCol = new Color(0.56f, 0.55f, 0.52f);
            var copingCol = new Color(0.66f, 0.65f, 0.62f);
            var steelDark = new Color(0.24f, 0.26f, 0.29f);
            var steelCap = new Color(0.32f, 0.35f, 0.38f);

            for (int side = -1; side <= 1; side += 2)
            {
                float adjX = cx + wRight.X * (side * (halfW + 1.4f)) - wOut.X * 1.2f;
                float adjZ = cz + wRight.Z * (side * (halfW + 1.4f)) - wOut.Z * 1.2f;
                if (_fields != null && _fields.InsideBuilding(adjX, adjZ, 2.2f)) continue;

                float dropX = cx + wRight.X * (side * (halfW + 0.45f)) + wOut.X * walkMid;
                float dropZ = cz + wRight.Z * (side * (halfW + 0.45f)) + wOut.Z * walkMid;
                if (InDriveway(dropX, dropZ)) continue;
                float dropG = _ground.Sample(dropX, dropZ);
                if (walkTop - dropG <= 0.35f) continue;

                float wallBot = dropG - 0.35f;
                float wallTop = walkTop - 0.08f;
                buf.Plinth.Add(WallBox(cx, 0f, cz, wRight, wOut, 0.26f, wallTop - wallBot, walkDepth, (wallTop + wallBot) * 0.5f, walkMid, side * (halfW - 0.10f)));
                buf.PlinthCol.Add(wallCol);
                buf.Step.Add(WallBox(cx, walkTop, cz, wRight, wOut, 0.24f, 0.10f, walkDepth + 0.06f, -0.03f, walkMid, side * (halfW - 0.06f)));
                buf.StepCol.Add(copingCol);

                float railDepth = MathF.Max(0.8f, walkDepth - 0.38f);
                float railMid = walkInner + railDepth * 0.5f;
                float railLat = side * (halfW - 0.08f);
                AddTrim(buf, WallBox(cx, walkTop, cz, wRight, wOut, 0.06f, 0.055f, railDepth, 0.98f, railMid, railLat), steelCap);
                AddTrim(buf, WallBox(cx, walkTop, cz, wRight, wOut, 0.045f, 0.045f, railDepth, 0.50f, railMid, railLat), steelDark);
                int posts = Math.Max(2, (int)MathF.Ceiling(railDepth / 2.0f) + 1);
                for (int p = 0; p < posts; p++)
                {
                    float outP = walkInner + 0.08f + ((float)p / (posts - 1)) * (railDepth - 0.16f);
                    AddTrim(buf, WallBox(cx, walkTop, cz, wRight, wOut, 0.055f, 1.02f, 0.055f, 0.51f, outP, railLat), steelDark);
                }
            }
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

        private StandardMaterial3D AddColoredPool(string name, List<Transform3D> xforms, List<Color> cols, float emissionE = 0f, Color? emission = null, float rough = 0.75f, float metal = 0f, float visibleM = 0f)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 1f), Roughness = rough, Metallic = metal, VertexColorUseAsAlbedo = true };
            if (emissionE > 0f || emission.HasValue) { mat.EmissionEnabled = true; mat.Emission = emission ?? new Color(1f, 0.85f, 0.6f); mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = visibleM,
                VisibilityRangeEndMargin = visibleM > 0f ? 20f : 0f,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
            });
            return mat;
        }

        private StandardMaterial3D AddColoredGlassPool(string name, List<Transform3D> xforms, List<Color> cols)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                Roughness = 0.05f, Metallic = 0.25f, MetallicSpecular = 0.95f,
                EmissionEnabled = true, Emission = new Color(1f, 0.78f, 0.46f), EmissionEnergyMultiplier = 0.0f
            };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }
    }
}
