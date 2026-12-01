// GodotSeedMapControl.Routes.cs — Milestone G28 authoritative live LoadedWorldSimScene
// route builder (11,673 roads, real river bridges, mountain-pass tunnels, coastal harbors,
// ocean-hugging maritime sea lanes, terrain-guided railway) & headless self-test.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private static readonly string[] PortNames =
            { "Northport Harbor", "Eastbay Docks", "Southhaven Pier", "Westport Marina", "Ironbay Terminal", "Seawatch Quay" };

        private int _highwayCount, _townRoadCount, _bridgeCount, _tunnelCount;

        private void BuildFromLiveWorldScene(LoadedWorldSimScene scene)
        {
            _worldW = 12015f; _worldH = 12015f;
            var pts = new List<Vector2>(12288);
            var localAdded = 0;
            const int maxLocal = 3200;
            var stride = scene.Polylines != null && scene.Polylines.Count > maxLocal ? Math.Max(1, scene.Polylines.Count / maxLocal) : 1;

            if (scene.Polylines != null)
            {
                for (var i = 0; i < scene.Polylines.Count; i++)
                {
                    var pl = scene.Polylines[i];
                    if (pl?.pointsXZ == null || pl.pointsXZ.Count < 2) continue;
                    var isHwy = pl.roadClass == RoadClass.Highway || pl.widthMeters >= 11f;
                    var isArt = !isHwy && (pl.roadClass == RoadClass.Arterial || pl.isRegionalConnector);
                    if (!isHwy && !isArt)
                    {
                        if (pl.isDirtTrack || localAdded >= maxLocal || (i % stride) != 0) continue;
                        localAdded++;
                    }
                    var start = pts.Count;
                    var step = Math.Max(1, pl.pointsXZ.Count / (isHwy ? 18 : 6));
                    for (var k = 0; k < pl.pointsXZ.Count; k += step)
                        pts.Add(new Vector2(pl.pointsXZ[k].x / _worldW, pl.pointsXZ[k].y / _worldH));
                    var last = pl.pointsXZ[pl.pointsXZ.Count - 1];
                    pts.Add(new Vector2(last.x / _worldW, last.y / _worldH));
                    _roads.Add(new PolylineRecord(start, pts.Count - start, (byte)(isHwy ? 2 : (isArt ? 1 : 0)), pl.widthMeters));
                    DetectLiveCrossingsAndHarbors(scene, pl, isHwy || isArt);
                }
            }
            _roadPts = pts.ToArray();
            BuildLiveCities(scene);
        }

        private void DetectLiveCrossingsAndHarbors(LoadedWorldSimScene scene, RoadPolyline pl, bool isMajorRoad)
        {
            var midIdx = pl.pointsXZ.Count / 2;
            var mid = pl.pointsXZ[midIdx];
            var nxt = pl.pointsXZ[Math.Min(pl.pointsXZ.Count - 1, midIdx + 1)];
            if (pl.isOrganicRiverBridge && _crossings.Count < 32)
                TryAddShortCrossing(mid.x / _worldW, mid.y / _worldH, nxt.x / _worldW, nxt.y / _worldH, true);
            else if (isMajorRoad && scene.Terrain != null && _crossings.Count < 32)
            {
                var h = scene.Terrain.Sample(mid.x, mid.y);
                if (h <= 4.5f && h >= -4f)
                    TryAddShortCrossing(mid.x / _worldW, mid.y / _worldH, nxt.x / _worldW, nxt.y / _worldH, true);
                else if (h >= 240f)
                    TryAddShortCrossing(mid.x / _worldW, mid.y / _worldH, nxt.x / _worldW, nxt.y / _worldH, false);
            }
            if ((pl.isOrganicHarborAccess || pl.isShoreAccess) && _ports.Count < 6)
            {
                var end = pl.pointsXZ[pl.pointsXZ.Count - 1];
                TryAddPort(end.x / _worldW, end.y / _worldH);
            }
        }

        private void BuildLiveCities(LoadedWorldSimScene scene)
        {
            if (scene.Cities == null) return;
            var ordered = new List<CityPopRuntime>(scene.Cities.Count);
            for (var i = 0; i < scene.Cities.Count; i++)
            {
                var s = scene.Cities[i].Settlement;
                if (!s.Named || string.IsNullOrWhiteSpace(s.Name)) continue;
                if (s.Name.StartsWith("spatial-", StringComparison.OrdinalIgnoreCase)) continue;
                ordered.Add(scene.Cities[i]);
            }
            ordered.Sort((a, b) => SettlementPriority(b).CompareTo(SettlementPriority(a)));

            for (var i = 0; i < ordered.Count && _sites.Count < 30; i++)
            {
                var c = ordered[i];
                var nx = Math.Clamp(c.Settlement.CenterX / _worldW, 0.03f, 0.97f);
                var nz = Math.Clamp(c.Settlement.CenterZ / _worldH, 0.03f, 0.97f);
                var dup = false;
                for (var s = 0; s < _sites.Count; s++)
                    if (new Vector2(_sites[s].NormX - nx, _sites[s].NormZ - nz).LengthSquared() < 0.0018f) { dup = true; break; }
                if (dup) continue;
                var cleanName = c.Settlement.Name.Replace('_', ' ');
                var kind = ClassifySettlementKind(cleanName, c.ResidentCount);
                _sites.Add(new SeedSiteEntry(cleanName, kind, nx, nz));
            }
        }

        private static int SettlementPriority(CityPopRuntime c)
        {
            var nm = c.Settlement.Name ?? "";
            var tier = nm.Contains("Metropolis", StringComparison.OrdinalIgnoreCase) ? 400000
                : nm.Contains("City", StringComparison.OrdinalIgnoreCase) ? 250000
                : nm.Contains("SmallTown", StringComparison.OrdinalIgnoreCase) ? 60000
                : nm.Contains("Town", StringComparison.OrdinalIgnoreCase) ? 140000
                : nm.Contains("Village", StringComparison.OrdinalIgnoreCase) ? 20000 : 80000;
            return tier + c.ResidentCount;
        }

        private static string ClassifySettlementKind(string name, int pop)
        {
            if (name.Contains("Metropolis", StringComparison.OrdinalIgnoreCase)) return "Metropolis";
            if (name.Contains("City", StringComparison.OrdinalIgnoreCase) || pop >= 3500) return "City";
            if (name.Contains("SmallTown", StringComparison.OrdinalIgnoreCase)) return "Town";
            if (name.Contains("Town", StringComparison.OrdinalIgnoreCase) || pop >= 900) return "Town";
            if (name.Contains("Village", StringComparison.OrdinalIgnoreCase)) return "Village";
            return "Landmark";
        }

        private void BuildDerivedRailAndMaritimeNetworks()
        {
            _railways.Clear(); _railStations.Clear(); _seaLanes.Clear();
            var hubs = new List<Vector2>(8);
            for (var i = 0; i < _sites.Count && hubs.Count < 7; i++)
                if (_sites[i].Type == "Metropolis" || _sites[i].Type == "City" || hubs.Count < 5)
                    hubs.Add(new Vector2(_sites[i].NormX, _sites[i].NormZ));
            if (hubs.Count < 3) { hubs.Add(new Vector2(0.22f, 0.25f)); hubs.Add(new Vector2(0.78f, 0.28f)); hubs.Add(new Vector2(0.75f, 0.78f)); }
            hubs.Sort((a, b) => MathF.Atan2(a.Y - 0.5f, a.X - 0.5f).CompareTo(MathF.Atan2(b.Y - 0.5f, b.X - 0.5f)));

            var railFlat = new List<Vector2>(160);
            for (var i = 0; i < hubs.Count; i++)
            {
                _railStations.Add(hubs[i]);
                AddTerrainGuidedRail(railFlat, hubs[i], hubs[(i + 1) % hubs.Count], 12);
            }
            if (hubs.Count >= 4) AddTerrainGuidedRail(railFlat, hubs[0], hubs[hubs.Count / 2], 14);
            _railPts = railFlat.ToArray();

            EnsurePerimeterCoastalPorts();
            var seaFlat = new List<Vector2>(200);
            for (var i = 0; i < _ports.Count; i++)
            {
                var a = new Vector2(_ports[i].NormX, _ports[i].NormZ);
                var b = new Vector2(_ports[(i + 1) % _ports.Count].NormX, _ports[(i + 1) % _ports.Count].NormZ);
                AddOceanPerimeterLane(seaFlat, a, b, 14);
            }
            _seaPts = seaFlat.ToArray();
            PushQuickTargetsToWaypoints();
        }

        private void PushQuickTargetsToWaypoints()
        {
            if (_waypoints == null) return;
            var targets = new List<WaypointQuickTarget>(24);
            for (var i = 0; i < _ports.Count; i++)
                targets.Add(new WaypointQuickTarget(_ports[i].Name, "Port", new Vector3(_ports[i].NormX * _worldW, 0f, _ports[i].NormZ * _worldH)));
            for (var i = 0; i < _railStations.Count && i < 6; i++)
                targets.Add(new WaypointQuickTarget($"Rail Station {i + 1}", "Rail", new Vector3(_railStations[i].X * _worldW, 0f, _railStations[i].Y * _worldH)));
            for (var i = 0; i < _crossings.Count && targets.Count < 16; i++)
            {
                var c = _crossings[i];
                var mx = (c.X1 + c.X2) * 0.5f * _worldW; var mz = (c.Z1 + c.Z2) * 0.5f * _worldH;
                targets.Add(new WaypointQuickTarget(c.IsBridge ? $"River Bridge {i + 1}" : $"Alpine Tunnel {i + 1}", c.IsBridge ? "Bridge" : "Tunnel", new Vector3(mx, 0f, mz)));
            }
            for (var i = 0; i < _sites.Count && targets.Count < 24; i++)
                targets.Add(new WaypointQuickTarget(_sites[i].Name, _sites[i].Type, new Vector3(_sites[i].NormX * _worldW, 0f, _sites[i].NormZ * _worldH)));
            _waypoints.SyncQuickTargets(targets);
        }

        private void TryPlotWaypointAt(Vector2 screenPos)
        {
            var rect = ComputeMapRect();
            if (!rect.HasPoint(screenPos)) return;

            var snapR2 = 18f * 18f;
            float bestD2 = snapR2;
            string bestLbl = null, bestCat = "Custom";
            float bestNx = Math.Clamp((screenPos.X - rect.Position.X) / MathF.Max(1f, rect.Size.X), 0.01f, 0.99f);
            float bestNz = Math.Clamp(1f - (screenPos.Y - rect.Position.Y) / MathF.Max(1f, rect.Size.Y), 0.01f, 0.99f);

            void Consider(float nx, float nz, string lbl, string cat)
            {
                var d2 = NormToScreen(rect, nx, nz).DistanceSquaredTo(screenPos);
                if (d2 < bestD2) { bestD2 = d2; bestNx = nx; bestNz = nz; bestLbl = lbl; bestCat = cat; }
            }

            if (_liveGameStart is { OwnsHome: true })
                Consider(_liveGameStart.OwnedBuildingX / _worldW, _liveGameStart.OwnedBuildingZ / _worldH, "Owned Safehouse", "Safehouse");
            for (var i = 0; i < _ports.Count; i++) Consider(_ports[i].NormX, _ports[i].NormZ, _ports[i].Name, "Port");
            for (var i = 0; i < _railStations.Count; i++) Consider(_railStations[i].X, _railStations[i].Y, $"Rail Station {i + 1}", "Rail");
            for (var i = 0; i < _crossings.Count; i++)
                Consider((_crossings[i].X1 + _crossings[i].X2) * 0.5f, (_crossings[i].Z1 + _crossings[i].Z2) * 0.5f,
                    _crossings[i].IsBridge ? $"River Bridge {i + 1}" : $"Alpine Tunnel {i + 1}", _crossings[i].IsBridge ? "Bridge" : "Tunnel");
            for (var i = 0; i < _sites.Count; i++) Consider(_sites[i].NormX, _sites[i].NormZ, _sites[i].Name, _sites[i].Type);

            var wx = bestNx * _worldW; var wz = bestNz * _worldH;
            var label = bestLbl ?? $"Sector ({Mathf.RoundToInt(wx)}, {Mathf.RoundToInt(wz)})";
            SelectedSiteName = label;
            SelectedNormXZ = new Vector2(bestNx, bestNz);
            _waypoints?.SetWaypointXZ(wx, wz, label, bestCat);
            WaypointClicked?.Invoke(new Vector2(wx, wz), label, bestCat);
            QueueRedraw();
        }

        private void AddTerrainGuidedRail(List<Vector2> flat, Vector2 a, Vector2 b, int segs)
        {
            var pts = new Vector2[segs + 1];
            var dir = (b - a).Normalized();
            var perp = new Vector2(-dir.Y, dir.X);
            for (var i = 0; i <= segs; i++)
            {
                var p = a.Lerp(b, i / (float)segs);
                if (i > 0 && i < segs)
                {
                    var h0 = SampleElevNorm(p.X, p.Y);
                    if (h0 < 4f || h0 > 210f)
                    {
                        var bestP = p; var bestPen = RailPenalty(h0);
                        for (var s = -4; s <= 4; s++)
                        {
                            var cand = p + perp * (s * 0.015f);
                            var pen = RailPenalty(SampleElevNorm(cand.X, cand.Y)) + MathF.Abs(s) * 4f;
                            if (pen < bestPen) { bestPen = pen; bestP = cand; }
                        }
                        p = bestP;
                    }
                }
                pts[i] = new Vector2(Math.Clamp(p.X, 0.04f, 0.96f), Math.Clamp(p.Y, 0.04f, 0.96f));
            }
            for (var pass = 0; pass < 2; pass++)
                for (var i = 1; i < segs; i++) pts[i] = pts[i - 1] * 0.25f + pts[i] * 0.50f + pts[i + 1] * 0.25f;
            var start = flat.Count;
            flat.AddRange(pts);
            _railways.Add(new PolylineRecord(start, pts.Length, 1, 2.2f));
        }

        private static float RailPenalty(float h) => h < 2f ? 600f - h * 10f : (h > 220f ? (h - 220f) * 1.4f : 0f);

        private void AddOceanPerimeterLane(List<Vector2> flat, Vector2 a, Vector2 b, int segs)
        {
            var angA = MathF.Atan2(a.Y - 0.5f, a.X - 0.5f);
            var angB = MathF.Atan2(b.Y - 0.5f, b.X - 0.5f);
            var dAng = angB - angA;
            if (dAng <= 0f) dAng += Mathf.Tau;
            var start = flat.Count;
            for (var i = 0; i <= segs; i++)
            {
                if (i == 0) { flat.Add(a); continue; }
                if (i == segs) { flat.Add(b); continue; }
                var t = i / (float)segs;
                var ang = angA + dAng * t;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                var rOcean = FindOpenOceanRadius(dir);
                var edgeBlend = MathF.Sin(t * Mathf.Pi);
                var p = new Vector2(0.5f, 0.5f) + dir * Mathf.Lerp(a.DistanceTo(new Vector2(0.5f, 0.5f)), rOcean, MathF.Min(1f, edgeBlend * 2.2f));
                flat.Add(new Vector2(Math.Clamp(p.X, 0.015f, 0.985f), Math.Clamp(p.Y, 0.015f, 0.985f)));
            }
            _seaLanes.Add(new PolylineRecord(start, segs + 1, 0, 1.8f));
        }

        private float FindOpenOceanRadius(Vector2 dir)
        {
            var maxR = MathF.Min(0.485f / MathF.Max(0.01f, MathF.Abs(dir.X)), 0.485f / MathF.Max(0.01f, MathF.Abs(dir.Y)));
            for (var r = 0.34f; r <= maxR; r += 0.014f)
            {
                var p = new Vector2(0.5f, 0.5f) + dir * r;
                if (SampleElevNorm(p.X, p.Y) <= -2.5f) return MathF.Min(maxR, r + 0.022f);
            }
            return maxR;
        }

        private void EnsurePerimeterCoastalPorts()
        {
            Vector2[] dirs = { new(0.15f, 1f), new(1f, 0.15f), new(0.55f, -1f), new(-0.55f, -1f), new(-1f, 0.15f) };
            for (var i = 0; i < dirs.Length && _ports.Count < 5; i++)
            {
                var d = dirs[i].Normalized();
                var shore = new Vector2(0.5f, 0.5f) + d * 0.42f;
                for (var step = 12; step <= 48; step++)
                {
                    var p = new Vector2(0.5f, 0.5f) + d * (step * 0.01f);
                    if (p.X <= 0.03f || p.X >= 0.97f || p.Y <= 0.03f || p.Y >= 0.97f) break;
                    if (SampleElevNorm(p.X, p.Y) > 0.5f) shore = p; else break;
                }
                TryAddPort(shore.X, shore.Y);
            }
            _ports.Sort((a, b) => MathF.Atan2(a.NormZ - 0.5f, a.NormX - 0.5f).CompareTo(MathF.Atan2(b.NormZ - 0.5f, b.NormX - 0.5f)));
        }

        private float SampleElevNorm(float nx, float nz)
        {
            if (_liveScene?.Terrain != null) return _liveScene.Terrain.Sample(nx * _worldW, nz * _worldH);
            if (_jsonElevRes > 2 && _jsonElev.Length >= _jsonElevRes * _jsonElevRes)
            {
                var ix = Math.Clamp((int)(nx * (_jsonElevRes - 1)), 0, _jsonElevRes - 1);
                var iz = Math.Clamp((int)(nz * (_jsonElevRes - 1)), 0, _jsonElevRes - 1);
                return _jsonElev[iz * _jsonElevRes + ix];
            }
            return (new Vector2(nx - 0.5f, nz - 0.5f).Length() < 0.43f) ? 25f : -10f;
        }

        private void TryAddPort(float nx, float nz)
        {
            nx = Math.Clamp(nx, 0.03f, 0.97f); nz = Math.Clamp(nz, 0.03f, 0.97f);
            for (var i = 0; i < _ports.Count; i++)
                if (new Vector2(_ports[i].NormX - nx, _ports[i].NormZ - nz).LengthSquared() < 0.020f) return;
            _ports.Add(new PortEntry(PortNames[_ports.Count % PortNames.Length], nx, nz));
        }

        private void TryAddShortCrossing(float x1, float z1, float x2, float z2, bool isBridge)
        {
            for (var i = 0; i < _crossings.Count; i++)
                if (new Vector2(_crossings[i].X1 - x1, _crossings[i].Z1 - z1).LengthSquared() < (isBridge ? 0.0022f : 0.0036f)) return;
            var dir = new Vector2(x2 - x1, z2 - z1);
            dir = dir.LengthSquared() > 1e-8f ? dir.Normalized() * 0.010f : new Vector2(0.010f, 0f);
            _crossings.Add(new SegmentRecord(x1 - dir.X, z1 - dir.Y, x1 + dir.X, z1 + dir.Y, isBridge));
        }

        private void UpdateCountsText()
        {
            _highwayCount = 0; _townRoadCount = 0; _bridgeCount = 0; _tunnelCount = 0;
            for (var i = 0; i < _roads.Count; i++) { if (_roads[i].Tier == 2) _highwayCount++; else _townRoadCount++; }
            for (var i = 0; i < _crossings.Count; i++) { if (_crossings[i].IsBridge) _bridgeCount++; else _tunnelCount++; }
            CountsText = $"{_sites.Count} Towns · {_highwayCount} Hwys · {_townRoadCount:N0} Streets · {_railways.Count} Rail · {_ports.Count} Ports · {_bridgeCount}B/{_tunnelCount}T";
        }

        public static WorldMapRoutesSelfTestResult RunHeadlessSelfTest(string repoRoot, string seedId, LoadedWorldSimScene scene)
        {
            var ctrl = new GodotSeedMapControl();
            ctrl.LoadSeed(repoRoot, seedId, scene);
            var terrainBin = @"A:\ZomberaTemp\wb-par\viewer-current\seed-1\scene\terrain.bin";
            var hillshadeOk = !System.IO.File.Exists(terrainBin)
                || GodotTopographicMapCache.LoadOrGenerateHillshadeFromBin(terrainBin, "seed-1-probe") != null;
            var ok = ctrl.ReliefSourceKind == "terrain-png-padfree" && ctrl.CanonicalSeedId == "seed-1"
                && ctrl._highwayCount > 0 && ctrl._townRoadCount > 0 && ctrl._railways.Count > 0
                && ctrl._ports.Count >= 4 && ctrl._seaLanes.Count >= 4 && (ctrl._bridgeCount + ctrl._tunnelCount) > 0 && hillshadeOk;
            var res = new WorldMapRoutesSelfTestResult(
                ok, ctrl.ReliefSourceKind, ctrl.CanonicalSeedId, ctrl._highwayCount, ctrl._townRoadCount,
                ctrl._railways.Count, ctrl._ports.Count, ctrl._seaLanes.Count, ctrl._bridgeCount, ctrl._tunnelCount, hillshadeOk);
            ctrl.Free();
            return res;
        }
    }
}
