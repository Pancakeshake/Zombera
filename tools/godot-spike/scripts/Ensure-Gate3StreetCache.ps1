<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZSTR1 Streetscape + ZSHP1 Shopfront Binary Disk Cache + EXP-075/076/077 Fast-Miss
  patcher with balanced-brace normalized SHA256 body-hash drift detection (Windows PowerShell 5.1 compatible).
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$WorktreeDir, [switch]$NoCommit)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$changed = New-Object System.Collections.ArrayList

function Get-MethodBodySha16([string]$txt, [string]$name) {
    $m = [regex]::Match($txt, "private void $name\s*\("); if (-not $m.Success) { return '' }
    $i = $txt.IndexOf('{', $m.Index + $m.Length); if ($i -lt 0) { return '' }
    $d = 0; $end = $i
    for ($p = $i; $p -lt $txt.Length; $p++) { if ($txt[$p] -eq '{') { $d++ } elseif ($txt[$p] -eq '}') { $d--; if ($d -eq 0) { $end = $p; break } } }
    $body = [regex]::Replace([regex]::Replace($txt.Substring($m.Index, $end - $m.Index + 1), '/\*[\s\S]*?\*/', ''), '//[^\r\n]*', '')
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes(([regex]::Replace($body, '\s+', ' ')).Trim()))).Replace('-','').ToLowerInvariant()).Substring(0, 16) } finally { $sha.Dispose() }
}

$dresserRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.cs'
$partialRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.DiskCache.cs'
$tmplFull = Join-Path $PSScriptRoot 'WorldCache\GodotStreetscapeDresser.DiskCache.cs.tmpl'
$dresserFull = Join-Path $WorktreeDir ($dresserRel -replace '/', '\')
$partialFull = Join-Path $WorktreeDir ($partialRel -replace '/', '\')
$worldDir = Join-Path $WorktreeDir 'tools\godot-spike\scripts\World'
$linesFull = Join-Path $worldDir 'GodotStreetscapeDresser.Lines.cs'
$shopFull = Join-Path $worldDir 'GodotStreetscapeDresser.Shopfronts.cs'
$mktFull = Join-Path $worldDir 'GodotStreetscapeDresser.Shopfronts.MarketStock.cs'
$loadFull = Join-Path $worldDir 'GodotStreetscapeDresser.Load.cs'
$wildcardStreetHashPatched = $false; $scopedStreetHashPatched = $false; $streetFastMissPatched = $false
$streetParallelVegFencePatched = $false; $shopfrontFastCachePatched = $false
$shopfrontFastColdMissEnabled = $false; $wildVegFastEnabled = $false; $roadStepBodyDrift = $false; $wildTreeBodyDrift = $false

if ((Test-Path -LiteralPath $dresserFull) -and (Test-Path -LiteralPath $tmplFull)) {
    # Guard #52: Exact balanced-brace normalized SHA256 body-hash verification prevents silent bypass of Track A edits!
    if ((Test-Path -LiteralPath $linesFull) -and (Test-Path -LiteralPath $shopFull) -and (Test-Path -LiteralPath $mktFull)) {
        $lTxt = ([System.IO.File]::ReadAllText($linesFull)).Replace("`r`n", "`n")
        $sTxt = ([System.IO.File]::ReadAllText($shopFull)).Replace("`r`n", "`n")
        $mTxt = ([System.IO.File]::ReadAllText($mktFull)).Replace("`r`n", "`n")
        $roadMatch = ((Get-MethodBodySha16 $lTxt 'RenderUrbanRoadEdgeDetails') -eq '50bbaf92f4cbe102') -and ((Get-MethodBodySha16 $lTxt 'EmitRoadEdgeSegment') -eq 'f0a005fad68c439a') -and ((Get-MethodBodySha16 $lTxt 'EmitRoadStepDetails') -eq '68c12ecc1d9b2cc2')
        $shopMatch = ((Get-MethodBodySha16 $sTxt 'RenderShopfronts') -eq 'c2bfb37119f71ef9') -and ((Get-MethodBodySha16 $sTxt 'FlushShopfrontPools') -eq '3b77aaab0c2445d7') -and ((Get-MethodBodySha16 $mTxt 'FlushMarketStockPools') -eq 'e285ae198f587da8')
        $shopfrontFastColdMissEnabled = $roadMatch -and $shopMatch
        $roadStepBodyDrift = -not $shopfrontFastColdMissEnabled
    }
    if (Test-Path -LiteralPath $loadFull) {
        $ldTxt = ([System.IO.File]::ReadAllText($loadFull)).Replace("`r`n", "`n")
        $wildVegFastEnabled = ((Get-MethodBodySha16 $ldTxt 'AddWildTree') -eq '5bf78c8c8948ce26') -and ((Get-MethodBodySha16 $ldTxt 'EmitGroveCompanions') -eq '77c82c25f5071b54')
        $wildTreeBodyDrift = -not $wildVegFastEnabled
    }

    $tmplNorm = ([System.IO.File]::ReadAllText($tmplFull)).Replace("`r`n", "`n")
    $newSaveLoop = @(
        '            var kvs = new KeyValuePair<long, Cell>[_cells.Count]; int kvIdx = 0; foreach (var kv in _cells) kvs[kvIdx++] = kv;',
        '            var cellsArr = new StreetCacheCell[kvs.Length];',
        '            System.Threading.Tasks.Parallel.For(0, kvs.Length, ci => {',
        '                var c = kvs[ci].Value; var props = new StreetCacheProp[c.Props.Count]; var panels = new StreetCachePanel[c.Panels.Count]; var wf = new float[c.WirePoints.Count * 3];',
        '                for (var i = 0; i < c.Props.Count; i++) { var p = c.Props[i]; props[i] = new StreetCacheProp { Proto = p.Proto, X = p.X, Y = p.Y, Z = p.Z, Yaw = p.Yaw, Sx = p.Sx, Sy = p.Sy, Sz = p.Sz }; }',
        '                for (var i = 0; i < c.Panels.Count; i++) { var pn = c.Panels[i]; panels[i] = new StreetCachePanel { Style = pn.Style, Ax = pn.A.X, Ay = pn.A.Y, Az = pn.A.Z, Bx = pn.B.X, By = pn.B.Y, Bz = pn.B.Z }; }',
        '                for (var i = 0; i < c.WirePoints.Count; i++) { var w = c.WirePoints[i]; wf[i * 3] = w.X; wf[i * 3 + 1] = w.Y; wf[i * 3 + 2] = w.Z; }',
        '                cellsArr[ci] = new StreetCacheCell { Key = kvs[ci].Key, Props = props, Panels = panels, WireFloats = wf }; });',
        '            var snap = new StreetCacheSnapshot { FenceStyleNames = fenceNames, ProtoNames = protoNames, LampHeads = LampHeads.ToArray(), Cells = cellsArr, TotalProps = PropCount };'
    ) -join "`n"
    $tmplNorm = [regex]::Replace($tmplNorm, '(?s)            var cells = new List<StreetCacheCell>\(_cells\.Count\);.*?            \};', $newSaveLoop, 1)

    $wildVegCall = if ($wildVegFastEnabled) { 'AddWildVegetationFast(groups["placements-wilderness-nature-*.json"]);' } else { 'foreach (var f in Seat(MaterializeGroup(groups["placements-wilderness-nature-*.json"]))) AddVegetation(f.Items, residential: false);' }
    $coldMissCall = if ($shopfrontFastColdMissEnabled) { 'RenderShopfrontsColdFast(out shopLog, out subProf);' } else { 'RenderShopfronts();' }
    $shopColdMethods = if ($shopfrontFastColdMissEnabled) {
@'
        private void RenderShopfrontsColdFast(out string shopLog, out string subProf)
        {
            shopLog = ""; subProf = ""; if (_scene?.Buildings == null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew(); var tex = WordTextures;
            var signQuads = new List<Transform3D>[tex.Length]; for (var q = 0; q < tex.Length; q++) signQuads[q] = new List<Transform3D>();
            int cutIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus); float cutX = 0f, cutZ = 0f; bool hasCut = cutIdx >= 0;
            if (hasCut) { var cb = _scene.Buildings[cutIdx]; cutX = cb.X; cutZ = cb.Z; }
            float townX = hasCut ? cutX : _focus.X, townZ = hasCut ? cutZ : _focus.Y;
            RenderUrbanRoadEdgeDetailsFast(new Vector2(townX, townZ), out long gMs, out long pMs, out long rMs, out long uMs);
            var roadEdgeMs = sw.ElapsedMilliseconds; sw.Restart();
            var buf = new ShopfrontBuffers(); var doorLiteXf = new List<Transform3D>(128); var doorLiteCol = new List<Color>(128);
            var up = new UpperAndShowcaseBuffers(); var stock = new MarketStockBuffers(); var heightTiers = ComputeCommercialHeightTiers(_scene.Buildings);
            var abandonedAnchors = new List<Vector2>(16); var cartAnchors = new List<Vector2>(8); int signSeq = 0;
            for (int bIdx = 0; bIdx < _scene.Buildings.Count; bIdx++) {
                var b = _scene.Buildings[bIdx];
                if (hasCut) { float dCutSq = (b.X - cutX) * (b.X - cutX) + (b.Z - cutZ) * (b.Z - cutZ); if (dCutSq < 24f * 24f) { if (bIdx != cutIdx && dCutSq >= 36f) TryEmitCutawayNeighborUpperRow(b, heightTiers[bIdx], townX, townZ, buf, up); continue; } }
                if (!IsShopfront(b.Use) || b.Width < 4f || b.Depth < 4f) continue;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z); if (near == null) continue;
                var road = near.Value; float rdx = road.X - b.X, rdz = road.Z - b.Z; if (rdx * rdx + rdz * rdz > 28f * 28f) continue;
                var walls = BuildWalls(b); int door = FindRoadFacingWall(walls, rdx, rdz); float bigWide = Mathf.Max(b.Width, b.Depth), cg = _ground.Sample(b.X, b.Z), gy = Mathf.Min(b.Y != 0f ? b.Y : cg, cg + 0.62f);
                for (var i = 0; i < 4; i++) {
                    var w = walls[i]; if (w.wide < 3f) continue;
                    float nx = w.nx, nz = w.nz, cx = b.X + nx * w.half, cz = b.Z + nz * w.half, upperBaseY = Mathf.Min(gy, cg);
                    var wRight = new Vector3(nz, 0f, -nx); var wOut = new Vector3(nx, 0f, nz);
                    bool isFront = i == door, isSide = !isFront && w.wide >= bigWide - 0.5f && w.wide >= 10f; int word = (isFront || isSide) ? signSeq++ % tex.Length : -1;
                    if (!(isFront && word == 3)) TryEmitGroundedUpperWindowRow(b, heightTiers[bIdx], cx, upperBaseY, cz, w.wide, wRight, wOut, isFront, townX, townZ, buf, up);
                    if (!isFront && !isSide) continue;
                    ref readonly var arch = ref BusinessArchetypes[word % BusinessArchetypes.Length];
                    float h1 = Hash2(b.X + i * 1.3f, b.Z - i * 1.7f), signW = w.wide * (0.58f + 0.24f * h1) * (isFront ? 1f : 0.72f), signH = 0.78f + 0.36f * h1, signY = Mathf.Clamp(b.Height - (0.52f + 0.45f * h1), 2.88f, 4.10f), awnD = 0.96f + 0.36f * Hash2(b.Z, b.X);
                    buf.Plaque.Add(WallBox(cx, gy, cz, wRight, wOut, signW, signH, 0.22f, signY, 0.34f)); buf.PlaqueCol.Add(arch.SignCol);
                    signQuads[word].Add(new Transform3D(new Basis(wRight * signW, Vector3.Up * signH, wOut), new Vector3(cx + nx * 0.47f, gy + signY, cz + nz * 0.47f)));
                    buf.Accent.Add(WallBox(cx, gy, cz, wRight, wOut, signW * 0.94f, 0.08f, 0.05f, signY - signH * 0.5f - 0.07f, 0.48f)); buf.AccentCol.Add(arch.AwningA);
                    EmitSlopedAwning(cx, gy, cz, wRight, wOut, signW + 0.24f, awnD, Mathf.Min(2.74f, signY - signH * 0.5f - 0.16f), in arch, buf);
                    if (isSide) EmitSideServiceStoop(cx, gy, cz, wRight, wOut, buf); if (!isFront) continue;
                    EmitBusinessEntrance(cx, gy, cz, wRight, wOut, word, in arch, buf); EmitBrightEntranceOverlay(cx, gy, cz, wRight, wOut, in arch, buf, doorLiteXf, doorLiteCol);
                    EmitBusinessDisplayWindows(cx, gy, cz, w.wide, wRight, wOut, word, in arch, buf); EmitShowcaseWarmBackingAndProduce(cx, gy, cz, w.wide, wRight, wOut, word, in arch, buf, up, stock);
                    if (word == 3) TryEmitCafeUpperFacade(b, heightTiers[bIdx], cx, upperBaseY, cz, w.wide, signW, wRight, wOut, townX, townZ, buf, up);
                    float w2r = (rdx * nx + rdz * nz) - road.HalfWidth - w.half;
                    EmitLowSidewalkAndStairs(cx, gy, cz, w.wide, w2r, wRight, wOut, word, in arch, buf);
                    TryStageAbandonedCurbsideVignette(cx, cz, w.wide, w2r, road.HalfWidth, wRight, wOut, word, townX, townZ, abandonedAnchors, cartAnchors, buf);
                }
                AddRoofDetails(buf.Roof, b);
            }
            var shopLoopMs = sw.ElapsedMilliseconds; sw.Restart();
            shopLog = $"[SHOPFRONTS] placedSigns={buf.Plaque.Count} windows={buf.Glass.Count} upperBays={up.UpperWin.Count} produceSpheres={stock.Spheres.Count} bottles={stock.Cylinders.Count} roofs={buf.Roof.Count} abandonedVignettes={abandonedAnchors.Count}";
            GD.Print(shopLog); FlushShopfrontPoolsFast(buf, signQuads, tex, doorLiteXf, doorLiteCol, up, stock);
            subProf = $"roadEdgeMs={roadEdgeMs}(g={gMs},p={pMs},r={rMs},u={uMs}) shopLoopMs={shopLoopMs} shopFlushMs={sw.ElapsedMilliseconds} ";
        }
        private void RenderUrbanRoadEdgeDetailsFast(Vector2 townAnchor, out long gridMs, out long parMs, out long resMs, out long upMs)
        {
            gridMs = parMs = resMs = upMs = 0; if (_scene?.Polylines == null || _ground == null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew(); const float maxDist2 = 1400f * 1400f;
            bool hasCp = _carparkRect.Size.X > 0.1f; Vector2 cpC = hasCp ? _carparkRect.GetCenter() : _focus;
            bool hasCrossing = TryLocateBoulevardCrossing(townAnchor, out var crossing); float cpDriveU = _hasCarpark ? ChooseClearDrivewayCenterU() : 0f;
            var activeRoads = new List<int>(1024);
            for (var rIdx = 0; rIdx < _scene.Polylines.Count; rIdx++) {
                var road = _scene.Polylines[rIdx]; if (road == null || road.isDirtTrack || road.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                float hw = road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f;
                if (hw >= 2.6f && IsPolylineWithinUrbanRange(road, _focus, cpC, hasCp, townAnchor, maxDist2)) activeRoads.Add(rIdx);
            }
            var segGrid = new ShopfrontRoadSegGrid(_scene.Polylines, activeRoads); gridMs = sw.ElapsedMilliseconds; sw.Restart();
            int nAct = activeRoads.Count;
            var pFX = new List<Transform3D>[nAct]; var pFC = new List<Color>[nAct]; var pCX = new List<Transform3D>[nAct]; var pCC = new List<Color>[nAct]; var pGX = new List<Transform3D>[nAct]; var pGC = new List<Color>[nAct]; var pCul = new int[nAct];
            Color colFog = new(0.90f, 0.90f, 0.87f), colLoad = new(0.90f, 0.70f, 0.16f), colGutter = new(0.28f, 0.29f, 0.31f), colCurbA = new(0.53f, 0.52f, 0.49f), colCurbB = new(0.49f, 0.48f, 0.46f);
            System.Threading.Tasks.Parallel.For(0, nAct, idx => {
                int rIdx = activeRoads[idx]; var road = _scene.Polylines[rIdx]; var pts = road.pointsXZ;
                float hw = road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f; bool hasProf = road.profileY != null && road.profileY.Count == pts.Count;
                var fX = new List<Transform3D>(256); var fC = new List<Color>(256); var cX = new List<Transform3D>(512); var cC = new List<Color>(512); var gX = new List<Transform3D>(64); var gC = new List<Color>(64);
                float accumDist = 0f;
                for (var s = 0; s + 1 < pts.Count; s++) {
                    var a = pts[s]; var b = pts[s + 1]; float dx = b.x - a.x, dz = b.y - a.y, segLen = MathF.Sqrt(dx * dx + dz * dz); if (segLen < 0.8f) continue;
                    float pY0 = hasProf ? road.profileY[s] : float.MinValue, pY1 = hasProf ? road.profileY[s + 1] : float.MinValue, rx = dz / segLen, rz = -dx / segLen;
                    var rA = SmoothRoadRight(road, s); var rB = SmoothRoadRight(road, s + 1);
                    int steps = Math.Max(1, (int)MathF.Ceiling(segLen / (_hasCarpark && IsSegNearCarparkMouth(a.x, a.y, b.x, b.y, cpDriveU) ? 0.85f : 3.4f)));
                    float stepLen = segLen / steps; bool hp = pY0 > -1e8f && pY1 > -1e8f;
                    for (var k = 0; k < steps; k++) {
                        float tA = (float)k / steps, tB = (k + 1f) / steps, x0 = a.x + dx * tA, z0 = a.y + dz * tA, x1 = a.x + dx * tB, z1 = a.y + dz * tB, cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
                        if (segGrid.IsInsideIntersectingRoad(rIdx, cx, cz)) { accumDist += stepLen; continue; }
                        float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1), y0 = hp ? Mathf.Max(g0, Mathf.Lerp(pY0, pY1, tA)) : g0, y1 = hp ? Mathf.Max(g1, Mathf.Lerp(pY0, pY1, tB)) : g1;
                        var fwd = new Vector3(x1 - x0, y1 - y0, z1 - z0); float len3D = MathF.Max(0.1f, fwd.Length()); fwd /= len3D;
                        var rightV = new Vector3(rx, 0f, rz); var upV = fwd.Cross(rightV).Normalized(); float deckY = (y0 + y1) * 0.5f + 0.215f;
                        var r0 = rA.Lerp(rB, tA); var r1 = rA.Lerp(rB, tB); bool isBlvd = hw >= 7.5f, hasBay = hw >= 4.0f; float bayW = isBlvd ? 3.30f : 2.45f, travelHalf = hasBay ? hw - bayW : hw;
                        float dTown2 = (cx - townAnchor.X) * (cx - townAnchor.X) + (cz - townAnchor.Y) * (cz - townAnchor.Y);
                        bool isTownCore = hw >= 3.2f && dTown2 <= 420f * 420f, isLoad = isBlvd && dTown2 <= 75f * 75f, inCM = hasCrossing && IsInsideCrossingZone(cx, cz, in crossing, 4.4f, 4.0f), inCB = hasCrossing && IsInsideCrossingZone(cx, cz, in crossing, 4.2f, 12.0f);
                        bool isRuralOuterRoad = hw < 6.5f && dTown2 > 140f * 140f && (_fields == null || _fields.NearestLowBuildingH(cx, cz, 36f, 40f) < 0f);
                        if (isBlvd && !inCM) EmitBoulevardMedianAndLaneLines(cx, cz, deckY, rx, rz, rightV, upV, fwd, len3D, travelHalf, k, fX, fC);
                        int drainS = (int)MathF.Floor(accumDist / 18f), prevD = (int)MathF.Floor((accumDist - stepLen) / 18f);
                        float tickS = isLoad ? 5.4f : isBlvd ? 6.4f : 6.2f; int bayT = (int)MathF.Floor(accumDist / tickS), prevBT = (int)MathF.Floor((accumDist - stepLen) / tickS);
                        for (int side = -1; side <= 1; side += 2) {
                            if (_hasCarpark && IsInCarparkDrivewayMouth(cx + rx * (side * hw), cz + rz * (side * hw), cpDriveU, stepLen * 0.52f + 0.08f, 3.5f)) continue;
                            float fogOff = hw - 0.36f, fx = cx + rx * (side * fogOff), fz = cz + rz * (side * fogOff); if (segGrid.IsInsideIntersectingRoad(rIdx, fx, fz)) continue;
                            if (isRuralOuterRoad) { float sx = cx + rx * (side * (hw + 0.85f)), sz = cz + rz * (side * (hw + 0.85f)), sg = _ground.Sample(sx, sz), sTop = Mathf.Max(sg + 0.32f, deckY + 0.03f); cX.Add(RoadStrip(sx, (sTop + sg - 0.14f) * 0.5f, sz, rightV, upV, fwd, 1.92f, sTop - (sg - 0.14f), len3D + 0.08f)); cC.Add(new Color(0.32f, 0.34f, 0.23f)); continue; }
                            fX.Add(RoadStrip(fx, RoadPaintY(fx, fz, deckY, fogOff, hw), fz, rightV, upV, fwd, 0.14f, 0.012f, len3D + 0.06f)); fC.Add(colFog);
                            if (hasBay && !inCB) { if (isBlvd) EmitContinuousBoulevardBay(x0, z0, y0, x1, z1, y1, r0, r1, side, hw, bayW, isLoad, k, bayT != prevBT, colFog, colLoad, fX, fC); else EmitCurbsideBayMarkings(cx, cz, deckY, rx, rz, side, hw, bayW, false, false, k, bayT != prevBT, rightV, upV, fwd, len3D, colFog, colLoad, fX, fC); }
                            float gx = cx + rx * (side * (hw - 0.14f)), gz = cz + rz * (side * (hw - 0.14f)), gRaw = _ground.Sample(gx, gz), gTop = Mathf.Max(gRaw + 0.22f, deckY + 0.032f), gBot = gRaw - 0.08f;
                            cX.Add(RoadStrip(gx, (gTop + gBot) * 0.5f, gz, rightV, upV, fwd, 0.42f, gTop - gBot, len3D + 0.06f)); cC.Add(colGutter);
                            float kx = cx + rx * (side * (hw + 0.16f)), kz = cz + rz * (side * (hw + 0.16f));
                            if (!InDriveway(kx, kz) && (_fields == null || !_fields.InsideBuilding(kx, kz, 0.15f))) {
                                float kg = _ground.Sample(kx, kz), curbTop = Mathf.Max(kg + 0.40f, deckY + 0.18f), curbBot = kg - 0.18f;
                                cX.Add(RoadStrip(kx, (curbTop + curbBot) * 0.5f, kz, rightV, upV, fwd, 0.38f, curbTop - curbBot, len3D + 0.06f)); cC.Add(((k + (side > 0 ? 1 : 0)) & 1) == 0 ? colCurbA : colCurbB);
                                if (isTownCore) EmitUrbanSidewalkApron(cx, cz, rx, rz, side, hw, curbTop, k, rightV, upV, fwd, len3D, cX, cC);
                            }
                            if (drainS != prevD && (drainS & 1) == (side > 0 ? 1 : 0)) { EmitStormDrainGrate(gx, gTop + 0.012f, gz, rightV, upV, fwd, gX, gC); EmitCurbStreetFixture(cx + rx * (side * (hw + 0.58f)), cz + rz * (side * (hw + 0.58f)), deckY, drainS, rightV, upV, fwd, gX, gC); }
                        }
                        if ((int)MathF.Floor(accumDist / 34f) != (int)MathF.Floor((accumDist - stepLen) / 34f) && hw >= 3.2f) { float mx2 = cx + rx * (travelHalf * 0.42f), mz2 = cz + rz * (travelHalf * 0.42f), my2 = Mathf.Max(_ground.Sample(mx2, mz2) + 0.20f, deckY) + 0.024f; gX.Add(RoadStrip(mx2, my2, mz2, rightV, upV, fwd, 0.76f, 0.024f, 0.76f)); gC.Add(new Color(0.16f, 0.17f, 0.19f)); gX.Add(RoadStrip(mx2, my2 + 0.010f, mz2, rightV, upV, fwd, 0.58f, 0.018f, 0.58f)); gC.Add(new Color(0.28f, 0.30f, 0.33f)); }
                        accumDist += stepLen;
                    }
                }
                int cul = 0; if (TryEmitCulDeSacEnd(road, 0, 1, hw, hasProf ? road.profileY[0] : float.MinValue, townAnchor, fX, fC, cX, cC)) cul++; if (TryEmitCulDeSacEnd(road, pts.Count - 1, pts.Count - 2, hw, hasProf ? road.profileY[^1] : float.MinValue, townAnchor, fX, fC, cX, cC)) cul++;
                pFX[idx] = fX; pFC[idx] = fC; pCX[idx] = cX; pCC[idx] = cC; pGX[idx] = gX; pGC[idx] = gC; pCul[idx] = cul;
            });
            int tF = 256, tC = 16384, tG = 256, culDeSacs = 0; for (int i = 0; i < nAct; i++) { tF += pFX[i].Count; tC += pCX[i].Count; tG += pGX[i].Count; culDeSacs += pCul[i]; }
            var fogXf = new List<Transform3D>(tF); var fogCol = new List<Color>(tF); var curbXf = new List<Transform3D>(tC); var curbCol = new List<Color>(tC); var grateXf = new List<Transform3D>(tG); var grateCol = new List<Color>(tG);
            for (int i = 0; i < nAct; i++) { fogXf.AddRange(pFX[i]); fogCol.AddRange(pFC[i]); curbXf.AddRange(pCX[i]); curbCol.AddRange(pCC[i]); grateXf.AddRange(pGX[i]); grateCol.AddRange(pGC[i]); }
            parMs = sw.ElapsedMilliseconds; sw.Restart();
            if (hasCrossing) EmitStorefrontBoulevardCrossing(in crossing, fogXf, fogCol, curbXf, curbCol, grateXf, grateCol);
            if (_hasCarpark) EmitCarparkDroppedKerbApron(cpDriveU, curbXf, curbCol, fogXf, fogCol);
            EmitResidentialPathsAndDriveways(townAnchor, curbXf, curbCol); resMs = sw.ElapsedMilliseconds; sw.Restart();
            if (fogXf.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "RoadEdgeFogLines", fogXf, fogCol, rough: 0.78f);
            if (curbXf.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "RoadCurbsAndGutters", curbXf, curbCol, rough: 0.90f);
            if (grateXf.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "RoadStormDrainGrates", grateXf, grateCol, rough: 0.42f, metal: 0.62f);
            upMs = sw.ElapsedMilliseconds; GD.Print($"[ROAD_DETAIL] fogLines={fogXf.Count} curbsGutters={curbXf.Count} grates={grateXf.Count} culDeSacs={culDeSacs}");
        }
        private void FlushShopfrontPoolsFast(ShopfrontBuffers buf, List<Transform3D>[] signQuads, Texture2D[] tex, List<Transform3D> doorLiteXf, List<Color> doorLiteCol, UpperAndShowcaseBuffers up, MarketStockBuffers stock)
        {
            if (buf.Plaque.Count == 0 && buf.Sidewalk.Count == 0) return;
            if (buf.Plaque.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopSigns", buf.Plaque, buf.PlaqueCol, rough: 0.62f);
            for (var w = 0; w < tex.Length; w++) if (signQuads[w].Count > 0) GodotShopfrontFastCache.AddSignPoolFast(_root, $"ShopWord{w}", signQuads[w], tex[w]);
            if (buf.Accent.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopSignAccent", buf.Accent, buf.AccentCol, rough: 0.55f);
            if (buf.Awning.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopAwnings", buf.Awning, buf.AwningCol, rough: 0.82f);
            if (buf.Trim.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopFacadeTrim", buf.Trim, buf.TrimCol, rough: 0.36f, metal: 0.32f);
            if (buf.Interior.Count > 0) _shopInteriorMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopInteriorDisplays", buf.Interior, buf.InteriorCol, 0f, new Color(1f, 0.86f, 0.64f), 0.86f, 0.04f);
            if (buf.LitDisplay.Count > 0) _shopLitDisplayMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopLitMerchandise", buf.LitDisplay, buf.LitDisplayCol, 0f, new Color(1f, 0.90f, 0.72f), 0.56f, 0.06f);
            if (doorLiteXf.Count > 0) _shopDoorLiteMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopEntranceDoorLites", doorLiteXf, doorLiteCol, 0.24f, new Color(0.92f, 0.78f, 0.52f), 0.42f, 0.04f);
            if (up.ShowcaseBack.Count > 0) _shopShowcaseBackMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopShowcaseBacking", up.ShowcaseBack, up.ShowcaseBackCol, 0.10f, new Color(0.72f, 0.64f, 0.52f), 0.78f, 0.04f);
            if (up.UpperWin.Count > 0) { _shopUpperWinMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopUpperFloorWindows", up.UpperWin, up.UpperWinCol, 0f, new Color(0.94f, 0.70f, 0.36f), 0.08f, 0.35f); _shopUpperWinMat.AlbedoColor = new Color(0.14f, 0.20f, 0.28f); }
            if (up.UpperTrim.Count > 0) _shopUpperTrimMat = GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopUpperTrim", up.UpperTrim, up.UpperTrimCol, 0f, new Color(0.40f, 0.32f, 0.22f), 0.78f, 0.08f);
            if (stock.Spheres.Count > 0) GodotShopfrontFastCache.AddCustomMeshColoredPoolFast(_root, "ShopMarketRoundProduce", new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 7, Rings = 4, Material = new StandardMaterial3D { AlbedoColor = Colors.White, Roughness = 0.46f, Metallic = 0.04f, VertexColorUseAsAlbedo = true } }, stock.Spheres, stock.SphereCols);
            if (stock.Cylinders.Count > 0) GodotShopfrontFastCache.AddCustomMeshColoredPoolFast(_root, "ShopMarketBottles", new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1.0f, RadialSegments = 7, Rings = 1, Material = new StandardMaterial3D { AlbedoColor = Colors.White, Roughness = 0.22f, Metallic = 0.18f, VertexColorUseAsAlbedo = true } }, stock.Cylinders, stock.CylinderCols);
            if (buf.Glass.Count > 0) _shopWindowGlowMat = GodotShopfrontFastCache.AddColoredGlassPoolFast(_root, "ShopWindowGlow", buf.Glass, buf.GlassCol);
            if (buf.Step.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopStep", buf.Step, buf.StepCol, rough: 0.86f);
            if (buf.Sidewalk.Count > 0) GodotShopfrontFastCache.AddBoxPoolFast(_root, "ShopSidewalk", buf.Sidewalk, new Color(0.52f, 0.51f, 0.48f), 0.92f, 0f, null, 0f);
            if (buf.Kerb.Count > 0) GodotShopfrontFastCache.AddBoxPoolFast(_root, "ShopKerb", buf.Kerb, new Color(0.56f, 0.55f, 0.52f), 0.92f, 0f, null, 0f);
            if (buf.Plinth.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopPlinth", buf.Plinth, buf.PlinthCol, rough: 0.88f);
            if (buf.Props.Count > 0) GodotShopfrontFastCache.AddColoredPoolFast(_root, "ShopSidewalkProps", buf.Props, buf.PropsCol, rough: 0.78f, metal: 0.12f);
            if (buf.Roof.Count > 0) GodotShopfrontFastCache.AddBoxPoolFast(_root, "ShopRoofKit", buf.Roof, new Color(0.36f, 0.37f, 0.39f), 0.72f, 0.22f, null, 0f);
        }
'@.Replace("`r`n", "`n")
    } else { '' }

    $wildcardHelper = @'
            return Resolve(name);
        }
        public static string CombineWildcardStreetFingerprint(string baseFp, out int wildcardCount) => CombineWildcardStreetFingerprintFromDir(baseFp, Godot.ProjectSettings.GlobalizePath("res://scripts/World"), out wildcardCount);
        private static bool IsExcludedFromStreetCache(string f) => string.Equals(f, "GodotStreetscapeDresser.DiskCache.cs", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotTerrainAndWaterBuilder", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotKitBuildingStreamer", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotKitLibrary.cs", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotCellStreamer.cs", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "GodotLotGrader.cs", StringComparison.OrdinalIgnoreCase) || f.StartsWith("RoadHairpinFilletPass", StringComparison.OrdinalIgnoreCase) || f.StartsWith("GodotSubsystemBootstrap", StringComparison.OrdinalIgnoreCase);
        public static string CombineWildcardStreetFingerprintFromDir(string baseFp, string worldDir, out int wildcardCount)
        {
            wildcardCount = 0; using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"ZSTR1-SCOPED-v3:{baseFp ?? ""}\n"));
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir)) return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            var files = Directory.GetFiles(worldDir, "GodotStreetscapeDresser*.cs", SearchOption.TopDirectoryOnly); Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var p in files) { if (IsExcludedFromStreetCache(Path.GetFileName(p))) continue; AppendNormalizedFileHash(sha, p); wildcardCount++; }
            foreach (var dep in new[] { "GodotStreetscapeFields.cs", "ResidentialPodiumGrader.cs", "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs" }) { var p = Path.Combine(worldDir, dep); if (!File.Exists(p)) continue; AppendNormalizedFileHash(sha, p); wildcardCount++; }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }
        private static void AppendNormalizedFileHash(System.Security.Cryptography.IncrementalHash sha, string path) { var bytes = System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("\r\n", "\n")); sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"street-src:{Path.GetFileName(path)}:{bytes.Length}\n")); sha.AppendData(bytes); sha.AppendData(System.Text.Encoding.UTF8.GetBytes("\n")); }
        private void LoadAllFast(string dir, out string profile)
        {
            profile = ""; if (!Directory.Exists(dir)) { GD.PrintErr($"[STREET] no placements dir {dir}"); return; }
            string[] pats = { "placements-street-grid-*.json", "placements-parked-cars.json", "placements-power-lines.json", "placements-fences.json", "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json", "placements-wilderness-nature-*.json", "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" };
            var groups = GodotStreetscapeFastCache.LoadAllPlacementGroups(dir, pats, out var parseMs, out _); var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var f in MaterializeGroup(groups["placements-street-grid-*.json"])) foreach (var it in f.Items) if (it.Prefab.StartsWith("SM_KerbRamp", StringComparison.Ordinal)) AddDriveway(it.X, it.Z);
            foreach (var f in Seat(MaterializeGroup(groups["placements-parked-cars.json"]))) AddCars(f.Items); var carsMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var f in MaterializeGroup(groups["placements-power-lines.json"])) AddPowerLinesFast(f); var powerMs = sw.ElapsedMilliseconds; sw.Restart();
            AddFencesFast(groups["placements-fences.json"]); var fencesMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json" }) foreach (var f in Seat(MaterializeGroup(groups[pat]))) { AddVegetation(f.Items, residential: true); AddHedges(f.Lines); }
            __WILD_VEG_CALL__ var vegMs = sw.ElapsedMilliseconds; sw.Restart();
            foreach (var pat in new[] { "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" }) foreach (var f in Seat(MaterializeGroup(groups[pat]))) AddPlain(f.Items);
            EmitDownhillRoadsideCanopy(); profile = $"parseMs={parseMs} carsMs={carsMs} powerMs={powerMs} fencesMs={fencesMs} vegMs={vegMs} plainMs={sw.ElapsedMilliseconds} ";
        }
        private static RawFile[] MaterializeGroup(CachedPlacementGroup g)
        {
            var res = new RawFile[g.FileItems.Length]; var pool = g.Pool;
            for (var fi = 0; fi < res.Length; fi++) {
                var rf = new RawFile(); var its = g.FileItems[fi]; rf.Items.Capacity = its.Length; var lns = g.FileLines[fi]; rf.Lines.Capacity = lns.Length;
                for (var k = 0; k < its.Length; k++) { var it = its[k]; rf.Items.Add(new RawItem { Prefab = pool[it.PrefabId], X = it.X, Y = it.Y, Z = it.Z, Yaw = it.Yaw, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); }
                for (var k = 0; k < lns.Length; k++) { var ln = lns[k]; rf.Lines.Add(new RawLine { Prefab = pool[ln.PrefabId], Piece = ln.Piece, Points = ln.Points }); }
                res[fi] = rf;
            }
            return res;
        }
        private void AddWildVegetationFast(CachedPlacementGroup wg)
        {
            if (wg == null || wg.FileItems.Length == 0) return;
            EnsureWildPineProto(); EnsureWildBroadleafProto(); EnsureSlenderEucalyptProto();
            var pool = wg.Pool; var protoByPool = new int[pool.Length]; Array.Fill(protoByPool, -2);
            for (var fi = 0; fi < wg.FileItems.Length; fi++) foreach (var it in wg.FileItems[fi]) if (protoByPool[it.PrefabId] == -2) protoByPool[it.PrefabId] = Resolve(pool[it.PrefabId]);
            var baseH = new float[_protos.Count]; var isTree = new bool[_protos.Count]; for (var i = 0; i < _protos.Count; i++) { baseH[i] = _protos[i].BaseH; isTree[i] = _protos[i].IsTree; }
            int nf = wg.FileItems.Length; var perFileProps = new List<Prop>[nf]; var perFileSkips = new Dictionary<string, int>[nf];
            System.Threading.Tasks.Parallel.For(0, nf, fi => {
                var items = wg.FileItems[fi]; var outP = new List<Prop>(items.Length); var sk = new Dictionary<string, int>(8);
                void Sk(string w) { sk.TryGetValue(w, out var n); sk[w] = n + 1; }
                void EmitW(float jx, float jz, int proto, bool roadside) {
                    float sy = (roadside ? 0.85f : 0.62f) + Hash2(jx * 0.5f, jz * 0.5f) * (roadside ? 0.50f : 1.03f), sx = 0.72f + Hash2(jx * 0.9f + 1f, jz * 0.3f) * 0.63f, sz = 0.72f + Hash2(jx * 0.4f, jz * 0.8f + 3f) * 0.63f;
                    if (sy * baseH[proto] > OpenZoneMaxH) { float k = OpenZoneMaxH / (sy * baseH[proto]); sx *= k; sy *= k; sz *= k; }
                    outP.Add(new Prop { Proto = proto, X = jx, Y = _ground.Sample(jx, jz), Z = jz, Yaw = Hash2(jx * 1.1f, jz * 1.7f) * (2f * MathF.PI), Sx = sx, Sy = sy, Sz = sz });
                }
                void EmitGrove(float cx, float cz, int streetProto) {
                    int n = 2 + (int)(Hash2(cx * 3.3f, cz * 2.7f) * 4f);
                    for (var c = 0; c < n; c++) {
                        float ang = Hash2(cx * (1.3f + c), cz * (2.1f - c)) * (2f * MathF.PI), rad = 3.0f + Hash2(cz * (0.9f + c), cx * (1.7f + c)) * 8.5f, gx = cx + MathF.Cos(ang) * rad, gz = cz + MathF.Sin(ang) * rad; if (!Clear(gx, gz)) continue;
                        int cp = GroveSpecies(gx, gz, streetProto); float h = 0.55f + Hash2(gx * 0.5f, gz * 0.5f) * 1.10f, wx = 0.68f + Hash2(gx * 0.8f, gz * 0.6f) * 0.62f, wz = 0.68f + Hash2(gz * 0.7f, gx * 0.9f) * 0.62f;
                        if (h * baseH[cp] > OpenZoneMaxH) { float k = OpenZoneMaxH / (h * baseH[cp]); wx *= k; wz *= k; h *= k; }
                        outP.Add(new Prop { Proto = cp, X = gx, Y = _ground.Sample(gx, gz), Z = gz, Yaw = Hash2(gx, gz) * (2f * MathF.PI), Sx = wx, Sy = h, Sz = wz });
                    }
                }
                for (var idx = 0; idx < items.Length; idx++) {
                    var it = items[idx]; float gy = _ground.Sample(it.X, it.Z); if (MathF.Abs(gy - it.Y) > 1f) Sk(gy < it.Y ? "seat-was-floating" : "seat-was-sunk");
                    int proto = protoByPool[it.PrefabId]; if (proto < 0) { Sk(pool[it.PrefabId]); continue; }
                    if (!isTree[proto]) { outP.Add(new Prop { Proto = proto, X = it.X, Y = gy, Z = it.Z, Yaw = it.Yaw * Deg, Sx = it.Sx, Sy = it.Sy, Sz = it.Sz }); continue; }
                    bool open = _fields.RoadEdgeDist(it.X, it.Z) >= RoadSatM; float dFocus2 = (it.X - _focus.X) * (it.X - _focus.X) + (it.Z - _focus.Y) * (it.Z - _focus.Y), jx, jz;
                    if (open) { if (!OpenHillSeat(it.X, it.Z, out jx, out jz)) { Sk("wild-jitter-road"); continue; } }
                    else if (_fields.NearestLowBuildingH(it.X, it.Z, 40f, 12f) < 0) { jx = it.X + (Hash2(it.X * 1.7f, it.Z * 0.9f) - 0.5f) * 48f; jz = it.Z + (Hash2(it.Z * 1.3f, it.X * 2.1f) - 0.5f) * 48f; }
                    else RoadsideJitter(it.X, it.Z, out jx, out jz);
                    if (!SeatClear(ref jx, ref jz, it.X, it.Z)) { Sk("wild-jitter-blocked"); continue; }
                    bool openS = _fields.RoadEdgeDist(jx, jz) >= RoadSatM; float mask = WarpedClearingMask(jx, jz);
                    if (dFocus2 > 220f * 220f && (openS || _fields.NearestLowBuildingH(jx, jz, 34f, 40f) < 0f)) {
                        if (mask <= 0.55f) { Sk("wild-clearing"); continue; }
                        if (Hash2(jx * 2.7f + 3.1f, jz * 1.9f - 4.3f) < 0.35f) { Sk("wild-slope-gap"); continue; }
                        EmitW(jx, jz, WildSpeciesProto(jx, jz, proto), false); EmitGrove(jx, jz, proto); continue;
                    }
                    if (openS && !FeatheredKeep(mask, jx * 3.1f - 4.2f, jz * 2.6f + 7.7f)) { Sk("wild-clearing"); continue; }
                    EmitW(jx, jz, WildSpeciesProto(jx, jz, proto), !openS);
                    if (openS && mask > 0.50f) EmitGrove(jx, jz, proto);
                }
                perFileProps[fi] = outP; perFileSkips[fi] = sk;
            });
            long lastKey = long.MinValue; Cell lastCell = null;
            for (var fi = 0; fi < nf; fi++) { foreach (var kv in perFileSkips[fi]) { _skipped.TryGetValue(kv.Key, out var n); _skipped[kv.Key] = n + kv.Value; } var list = perFileProps[fi]; for (var i = 0; i < list.Count; i++) { var pr = list[i]; var key = ((long)(int)MathF.Floor(pr.X / CellM) << 32) | (uint)(int)MathF.Floor(pr.Z / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Props.Add(pr); PropCount++; } }
        }
        private void AddFencesFast(CachedPlacementGroup fg)
        {
            if (fg == null || fg.FileLines.Length == 0) return;
            var lines = fg.FileLines[0]; var pool = fg.Pool; var styleByPool = new int[pool.Length]; Array.Fill(styleByPool, -2);
            for (var i = 0; i < lines.Length; i++) if (styleByPool[lines[i].PrefabId] == -2) styleByPool[lines[i].PrefabId] = FenceStyle(pool[lines[i].PrefabId]);
            var capProto = FencePostCapProto(); var driveHit = new HashSet<long>(_driveways.Count * 9);
            foreach (var kv in _driveways) { int cx = (int)(kv.Key >> 32), cz = (int)(uint)kv.Key; for (var ox = -1; ox <= 1; ox++) for (var oz = -1; oz <= 1; oz++) driveHit.Add(((long)(cx + ox) << 32) | (uint)(cz + oz)); }
            var stripeMap = new Dictionary<int, List<int>>(64); var boundary = new List<int>(512);
            for (var ri = 0; ri < lines.Length; ri++) {
                var pts = lines[ri].Points; if (pts.Length < 2) { boundary.Add(ri); continue; }
                float mnX = pts[0].X, mxX = pts[0].X; for (var k = 1; k < pts.Length; k++) { if (pts[k].X < mnX) mnX = pts[k].X; if (pts[k].X > mxX) mxX = pts[k].X; }
                int s0 = (int)MathF.Floor((mnX - 1f) / CellM), s1 = (int)MathF.Floor((mxX + 1f) / CellM);
                if (s0 != s1) boundary.Add(ri); else { if (!stripeMap.TryGetValue(s0, out var bl)) stripeMap[s0] = bl = new List<int>(256); bl.Add(ri); }
            }
            var stripeLists = new List<int>[stripeMap.Count]; int smi = 0; foreach (var bl in stripeMap.Values) stripeLists[smi++] = bl;
            var sProps = new List<Prop>[stripeLists.Length]; var sPanels = new List<(float Mx, float Mz, Panel Pn)>[stripeLists.Length]; var sSkips = new Dictionary<string, int>[stripeLists.Length];
            var styleH = new float[_fenceStyles.Count]; var stylePost = new int[_fenceStyles.Count]; for (var i = 0; i < _fenceStyles.Count; i++) { styleH[i] = _fenceStyles[i].H; stylePost[i] = _fenceStyles[i].Post; }
            System.Threading.Tasks.Parallel.For(0, stripeLists.Length, si => {
                var runIds = stripeLists[si]; var cGrid = new Dictionary<long, List<Vector3>>(256); var outP = new List<Prop>(runIds.Count * 16); var outPn = new List<(float, float, Panel)>(runIds.Count * 8); var sk = new Dictionary<string, int>(10);
                void Sk(string w) { sk.TryGetValue(w, out var n); sk[w] = n + 1; }
                void AddPost(int st, Vector3 gp, float pLY, float cLY, bool pier) {
                    float ml = MathF.Max(pLY, cLY), tb = ml > -1e8f ? MathF.Max(gp.Y, ml) : gp.Y, bot = gp.Y - 0.45f, top = tb + styleH[st] + 0.10f, pw = pier ? 0.30f : 0.22f, cw = pier ? 0.34f : 0.26f;
                    outP.Add(new Prop { Proto = stylePost[st], X = gp.X, Y = (bot + top) * 0.5f, Z = gp.Z, Sx = pw, Sy = top - bot, Sz = pw }); outP.Add(new Prop { Proto = capProto, X = gp.X, Y = top + 0.035f, Z = gp.Z, Sx = cw, Sy = 0.07f, Sz = cw });
                    var ck = GridKey(gp.X, gp.Z, 2f); if (!cGrid.TryGetValue(ck, out var cl)) cGrid[ck] = cl = new List<Vector3>(2); if (cl.Count < 4) cl.Add(gp);
                }
                for (var r = 0; r < runIds.Count; r++) {
                    var run = lines[runIds[r]]; var pts = run.Points; var seated = new Vector3[pts.Length];
                    for (var k = 0; k < pts.Length; k++) { var pt = pts[k]; float gy = _ground.Sample(pt.X, pt.Z); if (MathF.Abs(gy - pt.Y) > 1f) Sk(gy < pt.Y ? "seat-was-floating" : "seat-was-sunk"); seated[k] = new Vector3(pt.X, gy, pt.Z); }
                    int st = styleByPool[run.PrefabId]; if (st < 0) { Sk(pool[run.PrefabId]); continue; }
                    float piece = MathF.Max(0.8f, run.Piece); if (seated.Length == 2 && new Vector2(seated[1].X - seated[0].X, seated[1].Z - seated[0].Z).Length() < MathF.Max(2.35f, piece * 0.62f)) { Sk("fence-stub"); continue; }
                    bool lastKept = false; Vector3 lastB = Vector3.Zero; float lastLY = float.MinValue;
                    for (var i = 1; i < seated.Length; i++) {
                        Vector3 a = SnapFenceCorner(seated[i - 1], cGrid), b = SnapFenceCorner(seated[i], cGrid); float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
                        if (len < 1f) { if (lastKept) { AddPost(st, lastB, lastLY, lastLY, true); lastKept = false; lastLY = float.MinValue; } continue; }
                        int n = Math.Max(1, (int)MathF.Round(len / MathF.Max(1f, piece))); if (len / n < 1f) n = Math.Max(1, (int)MathF.Floor(len));
                        float pLen = len / n, dx = (b.X - a.X) / len, dz = (b.Z - a.Z) / len, ins = MathF.Min(0.13f, pLen * 0.18f);
                        for (var k = 0; k < n; k++) {
                            var pa = a.Lerp(b, (float)k / n); var pb = a.Lerp(b, (float)(k + 1) / n); float ga = _ground.Sample(pa.X, pa.Z), gb = _ground.Sample(pb.X, pb.Z);
                            Vector3 gaP = new(pa.X, ga, pa.Z), gbP = new(pb.X, gb, pb.Z); float dy = MathF.Abs(gb - ga), mx = (pa.X + pb.X) * 0.5f, mz = (pa.Z + pb.Z) * 0.5f; bool keep = true;
                            if (pLen < 0.85f) { Sk("fence-sliver"); keep = false; } else if (dy > FenceMaxDy || dy > FenceMaxSlope * pLen) { Sk("fence-slope"); keep = false; } else if (_fields.RoadEdgeDist(mx, mz) < FenceRoadPadM) { Sk("fence-road"); keep = false; } else if (driveHit.Contains(GridKey(mx, mz, DriveCellM)) && InDriveway(mx, mz)) { Sk("fence-driveway"); keep = false; } else if (_fields.InsideBuilding(mx, mz, 0.25f)) { Sk("fence-building"); keep = false; }
                            if (!keep && lastKept) { AddPost(st, lastB, lastLY, lastLY, true); lastLY = float.MinValue; }
                            if (keep) { float ly = MathF.Min(ga, gb); AddPost(st, gaP, lastKept ? lastLY : ly, ly, !lastKept || (k == 0 && i > 1)); Sk("kept-fence-panel"); outPn.Add((mx, mz, new Panel { Style = st, A = new Vector3(pa.X + dx * ins, ly, pa.Z + dz * ins), B = new Vector3(pb.X - dx * ins, ly, pb.Z - dz * ins) })); lastLY = ly; }
                            lastKept = keep; lastB = gbP;
                        }
                    }
                    if (lastKept) AddPost(st, lastB, lastLY, lastLY, true);
                }
                sProps[si] = outP; sPanels[si] = outPn; sSkips[si] = sk;
            });
            long lastKey = long.MinValue; Cell lastCell = null;
            for (var si = 0; si < stripeLists.Length; si++) {
                foreach (var kv in sSkips[si]) { _skipped.TryGetValue(kv.Key, out var n); _skipped[kv.Key] = n + kv.Value; }
                var pl = sProps[si]; for (var i = 0; i < pl.Count; i++) { var pr = pl[i]; var key = ((long)(int)MathF.Floor(pr.X / CellM) << 32) | (uint)(int)MathF.Floor(pr.Z / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Props.Add(pr); PropCount++; }
                var pnl = sPanels[si]; for (var i = 0; i < pnl.Count; i++) { var p = pnl[i]; var key = ((long)(int)MathF.Floor(p.Mx / CellM) << 32) | (uint)(int)MathF.Floor(p.Mz / CellM); if (key != lastKey) { lastKey = key; if (!_cells.TryGetValue(key, out lastCell)) _cells[key] = lastCell = new Cell(); } lastCell.Panels.Add(p.Pn); }
            }
            if (boundary.Count > 0) { var bFile = new RawFile(); bFile.Lines.Capacity = boundary.Count; foreach (var ri in boundary) { var ln = lines[ri]; bFile.Lines.Add(new RawLine { Prefab = pool[ln.PrefabId], Piece = ln.Piece, Points = (Vector3[])ln.Points.Clone() }); } AddFences(Seat(new[] { bFile })[0].Lines); }
        }
        private void AddPowerLinesFast(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count); foreach (var it in f.Items) if (IsInCarparkOverheadClearance(it.X, it.Z)) Skip("carpark-underground-pole"); else if (Resolve(it.Prefab) >= 0) poles.Add(it); else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>(); for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            var ends = new int[f.Lines.Count * 2]; var degree = new int[poles.Count]; for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
            var alias = DedupePoles(poles, degree); var polesArr = poles.ToArray();
            System.Threading.Tasks.Parallel.For(0, polesArr.Length, i => { if (alias[i] != i || _fields.RoadEdgeDist(polesArr[i].X, polesArr[i].Z) >= 3.0f) return; polesArr[i] = PushPoleOffRoad(polesArr[i]); });
            for (var i = 0; i < polesArr.Length; i++) poles[i] = polesArr[i];
            SnapOrphanSwitchbackPolesFast(poles, alias, ends);
            for (var i = 0; i < poles.Count; i++) if (alias[i] == i) AddProp(Resolve(poles[i].Prefab), poles[i].X, _ground.Sample(poles[i].X, poles[i].Z), poles[i].Z, poles[i].Yaw * Deg, poles[i].Sx, poles[i].Sy, poles[i].Sz);
            var spans = new HashSet<long>(); for (var w = 0; w < f.Lines.Count; w++) AddSpan(f.Lines[w], poles, alias, ends[w * 2], ends[w * 2 + 1], spans);
        }
        private void SnapOrphanSwitchbackPolesFast(List<RawItem> poles, int[] alias, int[] ends)
        {
            var adj = new Dictionary<int, List<int>>();
            for (var w = 0; w + 1 < ends.Length; w += 2) { if (ends[w] < 0 || ends[w + 1] < 0) continue; int ka = alias[ends[w]], kb = alias[ends[w + 1]]; if (ka == kb) continue; if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>(3); if (!la.Contains(kb)) la.Add(kb); if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>(3); if (!lb.Contains(ka)) lb.Add(ka); }
            var adjKeys = new int[adj.Count]; var adjVals = new List<int>[adj.Count]; { var idx = 0; foreach (var kv in adj) { adjKeys[idx] = kv.Key; adjVals[idx] = kv.Value; idx++; } }
            var maybeOrphan = new bool[adjKeys.Length];
            System.Threading.Tasks.Parallel.For(0, adjKeys.Length, i => { if (adjVals[i].Count < 2) return; var p = poles[adjKeys[i]]; var close = FindNearestPavedRoad(p.X, p.Z, 24f); maybeOrphan[i] = (close == null || close.Value.Dist - close.Value.HalfWidth > 4.5f); });
            var active = new HashSet<int>(); for (var i = 0; i < adjKeys.Length; i++) if (maybeOrphan[i]) active.Add(adjKeys[i]); var nextActive = new HashSet<int>(); int snapped = 0;
            for (var pass = 0; pass < 4 && active.Count > 0; pass++) { nextActive.Clear(); int passHits = 0; for (var i = 0; i < adjKeys.Length; i++) { var k = adjKeys[i]; if (!active.Contains(k)) continue; if (TrySnapOrphanPole(poles, k, adjVals[i])) { passHits++; nextActive.Add(k); foreach (var nb in adjVals[i]) { active.Add(nb); nextActive.Add(nb); } } } snapped += passHits; if (passHits == 0) break; (active, nextActive) = (nextActive, active); }
            if (snapped > 0) GD.Print($"[POWER_SNAP] snappedOrphanPoles={snapped}");
        }
        private void RenderShopfrontsFast(string scCacheDir, string scFp, out string shopInfo)
        {
            shopInfo = "";
            var shopFp = GodotShopfrontFastCache.ComputeFingerprint(scFp, _scene, _focus, _carparkRect, _hasCarpark, _fields != null, Godot.ProjectSettings.GlobalizePath("res://scripts/Qa"));
            if (GodotShopfrontFastCache.TryRestore(scCacheDir, shopFp, _root, WordTextures, out var cVeh, out var cLog, out var hitMs)) {
                BindShopMaterialsFromRoot();
                if (_hasCarpark) { float du = ChooseClearDrivewayCenterU(); BuildSeamlessCarparkDrivewayMesh(du, _carparkWalkInV - 0.40f, MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f), ClampDrivewayToRoadShoulder(du, _carparkDriveEndV)); }
                foreach (var v in cVeh) { int p = ResolveShopVehicleProto(v.ProtoName); if (p >= 0) AddProp(p, v.X, v.Y, v.Z, v.Yaw, v.Sx, v.Sy, v.Sz); }
                if (!string.IsNullOrEmpty(cLog)) GD.Print(cLog); shopInfo = $"shopHit=True shopRestMs={hitMs} "; return;
            }
            int childStart = _root.GetChildCount(); var cellBefore = new Dictionary<long, int>(_cells.Count); foreach (var kv in _cells) cellBefore[kv.Key] = kv.Value.Props.Count;
            string shopLog = "", subProf = ""; __COLD_MISS_CALL__
            var addedVeh = new List<CachedShopVehicle>(64);
            foreach (var kv in _cells) { int prev = cellBefore.TryGetValue(kv.Key, out var n0) ? n0 : 0; var pl = kv.Value.Props; for (int i = prev; i < pl.Count; i++) { var pr = pl[i]; addedVeh.Add(new CachedShopVehicle { ProtoName = _protos[pr.Proto].Name, X = pr.X, Y = pr.Y, Z = pr.Z, Yaw = pr.Yaw, Sx = pr.Sx, Sy = pr.Sy, Sz = pr.Sz }); } }
            var swS = System.Diagnostics.Stopwatch.StartNew();
            if (GodotShopfrontFastCache.Save(scCacheDir, shopFp, _root, childStart, addedVeh, shopLog, out var sBytes)) GD.Print($"[ShopfrontCache] MISS SAVED shopfronts-{shopFp.Substring(0, 16)}.zshp1 ({sBytes / 1048576.0:F2} MB) in {swS.ElapsedMilliseconds} ms");
            shopInfo = $"shopHit=False {subProf}shopSaveMs={swS.ElapsedMilliseconds} ";
        }
        private void BindShopMaterialsFromRoot()
        {
            StandardMaterial3D MatOf(string n) => (_root.GetNodeOrNull<MultiMeshInstance3D>(n)?.Multimesh?.Mesh as PrimitiveMesh)?.Material as StandardMaterial3D;
            _shopInteriorMat = MatOf("ShopInteriorDisplays"); _shopLitDisplayMat = MatOf("ShopLitMerchandise"); _shopDoorLiteMat = MatOf("ShopEntranceDoorLites");
            _shopShowcaseBackMat = MatOf("ShopShowcaseBacking"); _shopUpperWinMat = MatOf("ShopUpperFloorWindows"); _shopUpperTrimMat = MatOf("ShopUpperTrim"); _shopWindowGlowMat = MatOf("ShopWindowGlow");
        }
        private int ResolveShopVehicleProto(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1; if (_protoByKey.TryGetValue(name, out var id)) return id;
            if (name == "fallback_curb_microbus") return GetOrCreateSculptedVehicleProto(true); if (name == "fallback_curb_sedan") return GetOrCreateSculptedVehicleProto(false);
            if (name.StartsWith("svp_", StringComparison.Ordinal)) { var m = LoadMergedGlb(Path.Combine(_vehiclesDir ?? "", name + ".glb")); return _protoByKey[name] = m == null ? -1 : AddProto(new ProtoMesh { Name = name, Mesh = m, VisibleM = 650f, BaseH = name.Contains("microbus") ? 2.0f : 1.5f }); }
            return ResolveCachedProto(name);
        }
__SHOP_COLD_METHODS__    }
}
'@.Replace("`r`n", "`n").Replace('__WILD_VEG_CALL__', $wildVegCall).Replace('__COLD_MISS_CALL__', $coldMissCall).Replace('__SHOP_COLD_METHODS__', $shopColdMethods)
    $tmplTail = "            return Resolve(name);`n        }`n    }`n}"
    if (-not $tmplNorm.Contains($tmplTail)) { throw "Unexpected template tail in $tmplFull (cannot inject EXP-062/073/075/076/077 street helpers)" }
    $partialCs = ($tmplNorm.Replace($tmplTail, $wildcardHelper.TrimEnd("`n"))).Replace("`n", "`r`n")
    if (-not (Test-Path -LiteralPath $partialFull) -or [System.IO.File]::ReadAllText($partialFull) -ne $partialCs) {
        [System.IO.File]::WriteAllText($partialFull, $partialCs, $utf8NoBom); [void]$changed.Add($partialRel)
    }

    $norm = ([System.IO.File]::ReadAllText($dresserFull)).Replace("`r`n", "`n"); $orig = $norm
    $hasYardTrees = $norm.Contains("            AddResidentialYardTrees();")
    $oldBlock = @('            var t0 = Time.GetTicksMsec();','            _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);','            var t1 = Time.GetTicksMsec();','            _ground = scene.Terrain;','            _scene = scene;','            _focus = focus;','            _carparkRect = PlanCommercialCarpark();','            LoadAll(placementsDir);','            RenderCommercialCarpark();','            RenderShopfronts();') -join "`n"
    $yardMissLines = if ($hasYardTrees) { "`n                var ty0 = Time.GetTicksMsec(); AddResidentialYardTrees(); scYardsMs = (long)(Time.GetTicksMsec() - ty0);" } else { "" }
    $newBlock = @(
        '            _ground = scene.Terrain; _scene = scene; _focus = focus; _carparkRect = PlanCommercialCarpark();',
        '            var t0 = Time.GetTicksMsec(); var scCacheDir = GodotStreetscapeDiskCache.ResolveCacheDirectory();',
        '            var scBaseFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);',
        '            var scFp = CombineWildcardStreetFingerprint(scBaseFp, out var scWildcardSrc); scFpSum = $"{scFpSum} wsrc={scWildcardSrc}";',
        '            var tFp = Time.GetTicksMsec(); var t1 = tFp; var scProf = ""; long scYardsMs = 0, scSaveMs = 0; bool scHit = true;',
        '            if (!TryRestoreFromDiskCache(scCacheDir, scFp, out _)) {',
        '                scHit = false;',
        '                _fields = (GodotStreetscapeFields)GodotStreetscapeFastCache.BuildOrRestoreFields(typeof(GodotStreetscapeFields), scene, data.Buildings, worldMax.X, worldMax.Y, out _, out _) ?? new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '                t1 = Time.GetTicksMsec();',
        ("                LoadAllFast(placementsDir, out scProf);" + $yardMissLines),
        '                var ts0 = Time.GetTicksMsec(); SaveToDiskCache(scCacheDir, scFp, scFpSum); scSaveMs = (long)(Time.GetTicksMsec() - ts0);',
        '            }',
        '            var tc0 = Time.GetTicksMsec(); RenderCommercialCarpark(); var tc1 = Time.GetTicksMsec(); RenderShopfrontsFast(scCacheDir, scFp, out var scShopInfo); var tc2 = Time.GetTicksMsec();'
    ) -join "`n"

    if ($norm -notmatch 'TryRestoreFromDiskCache' -and $norm.Contains($oldBlock)) {
        if ($hasYardTrees) { $norm = $norm.Replace("            RenderShopfronts();`n            AddResidentialYardTrees();", "            RenderShopfronts();") }
        $norm = $norm.Replace($oldBlock, $newBlock)
        $sortOld = '            foreach (var cell in _cells.Values) cell.Props.Sort((a, b) => a.Proto.CompareTo(b.Proto));'
        $sortNew = '            System.Threading.Tasks.Parallel.ForEach(_cells.Values, cell => cell.Props.Sort((a, b) => a.Proto.CompareTo(b.Proto)));' + "`n" + '            var tc3 = Time.GetTicksMsec(); GD.Print($"[STREET_PROFILE] hit={scHit} fpMs={tFp - t0} fieldsMs={t1 - tFp} {scProf}yardsMs={scYardsMs} saveMs={scSaveMs} carparkMs={tc1 - tc0} shopfrontsMs={tc2 - tc1} ({scShopInfo.Trim()}) sortMs={tc3 - tc2} totalMs={tc3 - t0}");'
        if ($norm.Contains($sortOld)) { $norm = $norm.Replace($sortOld, $sortNew) }
    }
    $wildcardStreetHashPatched = ($norm -match 'CombineWildcardStreetFingerprint') -and ($partialCs -match 'GodotStreetscapeDresser\*\.cs')
    $scopedStreetHashPatched = $wildcardStreetHashPatched -and ($partialCs -match 'ZSTR1-SCOPED-v3') -and ($partialCs -match 'IsExcludedFromStreetCache')
    $streetFastMissPatched = ($norm -match 'GodotStreetscapeFastCache\.BuildOrRestoreFields') -and ($norm -match 'LoadAllFast') -and ($norm -match '\[STREET_PROFILE\]') -and ($partialCs -match 'SnapOrphanSwitchbackPolesFast')
    $streetParallelVegFencePatched = $streetFastMissPatched -and ($partialCs -match 'AddWildVegetationFast') -and ($partialCs -match 'AddFencesFast') -and ($norm -match 'Parallel\.ForEach\(_cells\.Values')
    $shopfrontFastCachePatched = $streetParallelVegFencePatched -and ($norm -match 'RenderShopfrontsFast') -and ($partialCs -match 'GodotShopfrontFastCache\.TryRestore') -and ($partialCs -match 'GodotShopfrontFastCache\.Save')
    if ($norm -ne $orig) { [System.IO.File]::WriteAllText($dresserFull, $norm.Replace("`n", "`r`n"), $utf8NoBom); [void]$changed.Add($dresserRel) }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }; $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-038/062/073/075/076/077 ZSTR1+ZSHP1 street/shopfront cache + body-hash drift guard' 2>&1 } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    wildcardStreetHashPatched = $wildcardStreetHashPatched; scopedStreetHashPatched = $scopedStreetHashPatched
    streetFastMissPatched = $streetFastMissPatched; streetParallelVegFencePatched = $streetParallelVegFencePatched
    shopfrontFastCachePatched = $shopfrontFastCachePatched; shopfrontFastColdMissEnabled = $shopfrontFastColdMissEnabled
    wildVegFastEnabled = $wildVegFastEnabled; roadStepBodyDrift = $roadStepBodyDrift; wildTreeBodyDrift = $wildTreeBodyDrift
} | ConvertTo-Json -Compress
