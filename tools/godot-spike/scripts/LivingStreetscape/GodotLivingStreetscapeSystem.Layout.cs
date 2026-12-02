// GodotLivingStreetscapeSystem.Layout.cs — Road-clearance-guarded layout & terrain/sidewalk
// grounding builders for G55 LivingStreetscape: district palette, traffic signal junctions,
// readable district street signs, guardrails, street lamps, POIs, and overhead power spans.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private static readonly Vector2[] MastCornerOffsets =
        {
            new(6.8f, 6.8f), new(-6.8f, 6.8f), new(6.8f, -6.8f), new(-6.8f, -6.8f)
        };

        private void BuildDistrictPalette(LoadedWorldSimScene scene)
        {
            _districtPalette.Clear();
            _districtPalette.Add("DOWNTOWN");
            _districtPalette.Add("COMMERCIAL");
            _districtPalette.Add("SUBURBAN");
            _districtPalette.Add("INDUSTRIAL");
            if (scene?.Cities == null) return;
            for (var i = 0; i < scene.Cities.Count && _districtPalette.Count < 8; i++)
            {
                var city = scene.Cities[i];
                if (city == null) continue;
                var name = city.Settlement.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;
                var upper = name.Trim().ToUpperInvariant();
                if (!_districtPalette.Contains(upper)) _districtPalette.Add(upper);
            }
        }

        private string GetDistrictName(byte idx) =>
            _districtPalette.Count > 0 ? _districtPalette[idx % _districtPalette.Count] : "DOWNTOWN";

        private byte ResolveDistrictIndex(Vector2 xz, int fallbackSeed)
        {
            var nearest = FindNearestSettlementName(_host?.WorldScene?.Cities, xz, 260f);
            if (!string.IsNullOrEmpty(nearest))
            {
                var found = _districtPalette.IndexOf(nearest);
                if (found >= 0) return (byte)found;
            }
            var distCenter = (_host?.CityCenter ?? Vector2.Zero).DistanceTo(xz);
            if (distCenter < 120f) return 0;
            if (distCenter < 240f) return (byte)(1 + (Math.Abs(fallbackSeed) & 1));
            return (byte)(Math.Abs(fallbackSeed) % Math.Max(1, _districtPalette.Count));
        }

        private static string FindNearestSettlementName(List<CityPopRuntime> cities, Vector2 xz, float maxRadiusM)
        {
            if (cities == null || cities.Count == 0) return "";
            var bestD2 = maxRadiusM * maxRadiusM;
            var bestName = "";
            for (var i = 0; i < cities.Count; i++)
            {
                var city = cities[i];
                if (city == null || string.IsNullOrWhiteSpace(city.Settlement.Name)) continue;
                var dx = xz.X - city.Settlement.CenterX;
                var dz = xz.Y - city.Settlement.CenterZ;
                var d2 = dx * dx + dz * dz;
                if (d2 >= bestD2) continue;
                bestD2 = d2;
                bestName = city.Settlement.Name.Trim().ToUpperInvariant();
            }
            return bestName;
        }

        private void CollectUrbanRoads(LoadedWorldSimScene scene, Vector2 center)
        {
            _urbanRoads.Clear();
            var raw = scene?.QueryPolylinesNear(center.X, center.Y, 640f);
            if (raw == null || raw.Count == 0) raw = scene?.Polylines;
            if (raw == null) return;
            for (var i = 0; i < raw.Count && _urbanRoads.Count < 80; i++)
            {
                var p = raw[i];
                if (p?.pointsXZ == null || p.pointsXZ.Count < 2 || p.isServiceLane) continue;
                var pts = new Vector2[p.pointsXZ.Count];
                for (var k = 0; k < p.pointsXZ.Count; k++) { var v = p.pointsXZ[k]; pts[k] = new Vector2(v.x, v.y); }
                _urbanRoads.Add(new UrbanRoadPath(pts, p.widthMeters));
            }
        }

        private void DetectTrafficSignals(Vector2 center)
        {
            for (var i = 0; i < _urbanRoads.Count && _signals.Count < MaxSignals; i++)
                for (var j = i + 1; j < _urbanRoads.Count && _signals.Count < MaxSignals; j++)
                    if (TryFindJunctionPoint(_urbanRoads[i].Points, _urbanRoads[j].Points, out var hitXZ) && IsFarFromExistingSignal(hitXZ, 32f))
                        AddSignalJunction(hitXZ);

            if (_signals.Count >= 4) return;
            var offsets = new[] { Vector2.Zero, new Vector2(96f, 0f), new Vector2(0f, 96f), new Vector2(-96f, 0f) };
            for (var i = 0; i < offsets.Length && _signals.Count < 4; i++)
            {
                var p = center + offsets[i];
                if (IsFarFromExistingSignal(p, 28f)) AddSignalJunction(p);
            }
        }

        private void AddSignalJunction(Vector2 xz)
        {
            var id = _signals.Count;
            var initialTimer = (id * 5.0f) % StreetscapeSignalTiming.FullCycleSec;
            StreetscapeSignalTiming.EvaluateOrthogonalPhases(initialTimer, _gridPowered, out var ns, out var ew);
            var mastXZ = ResolveClearSignalMastSpot(xz);
            _signals.Add(new TrafficSignalJunction
            {
                JunctionId = id, PosXZ = xz, GroundY = SampleGroundY(xz.X, xz.Y),
                MastPosXZ = mastXZ, MastGroundY = SampleGroundY(mastXZ.X, mastXZ.Y),
                NsPhase = ns, EwPhase = ew, TimerSec = initialTimer, IsGridPowered = _gridPowered
            });
        }

        private Vector2 ResolveClearSignalMastSpot(Vector2 junctionXZ)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                var checkBldg = pass == 0;
                for (var c = 0; c < MastCornerOffsets.Length; c++)
                {
                    var off = MastCornerOffsets[c];
                    if (!_roadGuard.TryFindClearSpot(junctionXZ + off, off.Normalized(), 0.45f, out var clearXZ, 9.2f, checkBldg, false))
                        continue;
                    _roadGuard.RegisterPlaced(clearXZ.X, clearXZ.Y, 0.45f);
                    return clearXZ;
                }
            }
            return junctionXZ + MastCornerOffsets[0];
        }

        private bool IsFarFromExistingSignal(Vector2 xz, float minDistM)
        {
            var minSq = minDistM * minDistM;
            for (var i = 0; i < _signals.Count; i++)
                if (_signals[i].PosXZ.DistanceSquaredTo(xz) < minSq) return false;
            return true;
        }

        private void BuildSignsAndGuardrails()
        {
            for (var i = 0; i < _signals.Count && _signs.Count + 3 <= MaxSigns; i++)
            {
                var s = _signals[i];
                TryAddGuardedSign(StreetSignKind.DistrictStreetName, s.PosXZ + new Vector2(7.0f, -7.0f), new Vector2(1f, -1f), MathF.PI * 0.25f, i);
                TryAddGuardedSign(StreetSignKind.Stop, s.PosXZ + new Vector2(7.2f, 7.2f), new Vector2(1f, 1f), 0f, i);
                TryAddGuardedSign(StreetSignKind.Crosswalk, s.PosXZ + new Vector2(-7.2f, -7.2f), new Vector2(-1f, -1f), MathF.PI, i);
            }

            for (var r = 0; r < _urbanRoads.Count; r++)
            {
                var poly = _urbanRoads[r];
                var halfW = Math.Clamp(poly.WidthM > 1f ? poly.WidthM * 0.5f : 4.2f, 3.0f, 8.0f);
                ProcessRoadSignsAndGuardrails(poly.Points, halfW, poly.WidthM >= 9.5f, r);
            }

            EnsureMinimumDistrictSignsAndGuardrails();
        }

        private void EnsureMinimumDistrictSignsAndGuardrails()
        {
            for (var i = 0; i < _signals.Count && DistrictSignCount < 4 && _signs.Count < MaxSigns; i++)
            {
                var s = _signals[i];
                TryAddGuardedSign(StreetSignKind.DistrictStreetName, s.PosXZ + new Vector2(-8.2f, 8.2f), new Vector2(-1f, 1f), -MathF.PI * 0.25f, i + 11);
            }

            if (_guardrails.Count >= 4) return;
            var c = _host?.CityCenter ?? Vector2.Zero;
            for (var i = 0; i < 8 && _guardrails.Count < 4; i++)
                TryAddGuardedGuardrail(new Vector2(c.X + 42f + i * 11f, c.Y + 26f), new Vector2(c.X + 51f + i * 11f, c.Y + 28f));
        }

        private void ProcessRoadSignsAndGuardrails(Vector2[] pts, float halfW, bool isArterial, int roadIdx)
        {
            for (var k = 0; k < pts.Length - 1; k++)
            {
                var a = pts[k]; var b = pts[k + 1]; var seg = b - a; var len = seg.Length();
                if (len < 6f) continue;
                var dir = seg / len; var right = new Vector2(-dir.Y, dir.X);
                if (k == 0 && _signs.Count < MaxSigns)
                {
                    var kind = isArterial ? StreetSignKind.HighwayExit
                        : ((roadIdx + _signs.Count) % 2 == 0 ? StreetSignKind.SpeedLimit : StreetSignKind.OneWay);
                    var pos = a + dir * MathF.Min(10f, len * 0.5f) + right * (halfW + 1.8f);
                    TryAddGuardedSign(kind, pos, right, MathF.Atan2(dir.X, dir.Y), roadIdx + k);
                }
                if (_guardrails.Count < MaxGuardrails && IsBendOrSlope(pts, k, a, b, dir, right, halfW))
                    TryAddGuardedGuardrail(a + right * (halfW + 1.15f), b + right * (halfW + 1.15f));
            }
        }

        private bool IsBendOrSlope(Vector2[] pts, int k, Vector2 a, Vector2 b, Vector2 dir, Vector2 right, float halfW)
        {
            if (k + 2 < pts.Length)
            {
                var next = pts[k + 2] - b;
                if (next.LengthSquared() > 16f && dir.Dot(next.Normalized()) < 0.965f) return true;
            }
            var mid = (a + b) * 0.5f;
            var yCenter = SampleGroundY(mid.X, mid.Y);
            var yEdge = SampleGroundY(mid.X + right.X * (halfW + 4f), mid.Y + right.Y * (halfW + 4f));
            return MathF.Abs(yEdge - yCenter) >= 0.75f;
        }

        private void BuildStreetLamps()
        {
            for (var r = 0; r < _urbanRoads.Count && _streetLamps.Count < MaxStreetLamps; r++)
            {
                var poly = _urbanRoads[r];
                if (poly.WidthM > 0.1f && poly.WidthM < 5.0f) continue;
                var halfW = Math.Clamp(poly.WidthM > 1f ? poly.WidthM * 0.5f : 4.2f, 3.0f, 8.0f);
                AppendRoadStreetLamps(poly.Points, halfW + 1.9f, (r & 1) == 0 ? 1f : -1f);
            }

            if (_streetLamps.Count >= 6) return;
            for (var i = 0; i < _signals.Count && _streetLamps.Count < 8; i++)
            {
                var pref = _signals[i].PosXZ + new Vector2(-7.5f, 7.5f);
                if (TryPlaceGroundedItem(pref, new Vector2(-1f, 1f), 0.35f, 26f, out var xz, out var gy))
                    _streetLamps.Add(new StreetLampRecord { PosXZ = xz, GroundY = gy, YawRad = MathF.PI * 0.25f });
            }
        }

        private void AppendRoadStreetLamps(Vector2[] pts, float offsetM, float sideSign)
        {
            var accum = 12f;
            for (var k = 0; k < pts.Length - 1 && _streetLamps.Count < MaxStreetLamps; k++)
            {
                var a = pts[k]; var b = pts[k + 1]; var seg = b - a; var len = seg.Length();
                if (len < 6f) continue;
                var dir = seg / len; var side = new Vector2(-dir.Y, dir.X) * sideSign;
                accum += len;
                while (accum >= 32f && _streetLamps.Count < MaxStreetLamps)
                {
                    accum -= 32f;
                    var t = Math.Clamp(1f - (accum / len), 0f, 1f);
                    var pref = a.Lerp(b, t) + side * offsetM;
                    if (!TryPlaceGroundedItem(pref, side, 0.38f, 26f, out var xz, out var gy)) continue;
                    _streetLamps.Add(new StreetLampRecord { PosXZ = xz, GroundY = gy, YawRad = MathF.Atan2(-side.X, -side.Y) });
                }
            }
        }

        private void BuildParksAndWildernessPois(LoadedWorldSimScene scene, Vector2 center)
        {
            var cities = scene?.Cities;
            var cityCount = cities != null && cities.Count > 0 ? Math.Min(cities.Count, 4) : 1;
            for (var c = 0; c < cityCount && _pois.Count + 4 <= MaxPois; c++)
            {
                var cx = cities != null && cities.Count > 0
                    ? new Vector2(cities[c].Settlement.CenterX, cities[c].Settlement.CenterZ) : center;
                for (var p = 0; p < 4; p++)
                {
                    var ang = p * (MathF.PI * 0.5f) + c * 0.4f;
                    var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                    var kind = (p & 1) == 0 ? ParkWildernessPoiKind.CityParkBench : ParkWildernessPoiKind.PicnicShelter;
                    TryAddGuardedPoi(kind, cx + dir * (95f + p * 35f), dir, ang);
                }
            }

            for (var i = 0; i < 16 && _pois.Count < MaxPois; i++)
            {
                var ang = i * (MathF.Tau / 16f) + 0.25f;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                TryAddGuardedPoi(ParkWildernessPoiKind.FootpathTrail, center + dir * (310f + (i % 3) * 65f), dir, ang);
                if (_pois.Count >= MaxPois) break;
                var wildKind = (i % 3 == 0) ? ParkWildernessPoiKind.RangerWatchtower : ParkWildernessPoiKind.CampsiteClearing;
                TryAddGuardedPoi(wildKind, center + dir * (660f + (i % 4) * 140f), dir, ang);
            }
        }

        private void BuildOverheadPowerSpans()
        {
            for (var r = 0; r < _urbanRoads.Count && _powerSpans.Count < MaxPowerSpans; r++)
            {
                var poly = _urbanRoads[r];
                if (poly.WidthM > 0.1f && poly.WidthM < 4.8f) continue;
                var halfW = Math.Clamp(poly.WidthM > 1f ? poly.WidthM * 0.5f : 4.2f, 3.0f, 8.0f);
                AppendRoadPowerSpans(poly.Points, halfW + 2.3f);
            }

            if (_powerSpans.Count >= 4) return;
            var c = _host?.CityCenter ?? Vector2.Zero;
            Vector3? prev = null;
            for (var i = 0; i <= 6 && _powerSpans.Count < 4; i++)
                TryConnectPole(ref prev, c + new Vector2(-54f + i * PoleSpacingM, 20f), Vector2.Down);
        }

        private void AppendRoadPowerSpans(Vector2[] pts, float offsetM)
        {
            Vector3? prevPole = null;
            var accumDist = 0f;
            var lastRight = Vector2.Right;
            for (var k = 0; k < pts.Length - 1 && _powerSpans.Count < MaxPowerSpans; k++)
            {
                var a = pts[k]; var b = pts[k + 1]; var seg = b - a; var len = seg.Length();
                if (len < 4f) continue;
                var dir = seg / len; var right = new Vector2(-dir.Y, dir.X);
                lastRight = right;
                if (!prevPole.HasValue) TryConnectPole(ref prevPole, a + right * offsetM, right);
                accumDist += len;
                while (accumDist >= PoleSpacingM && _powerSpans.Count < MaxPowerSpans)
                {
                    accumDist -= PoleSpacingM;
                    var t = Math.Clamp(1f - (accumDist / len), 0f, 1f);
                    TryConnectPole(ref prevPole, a.Lerp(b, t) + right * offsetM, right);
                }
            }
            if (prevPole.HasValue && accumDist >= 16f && _powerSpans.Count < MaxPowerSpans)
                TryConnectPole(ref prevPole, pts[pts.Length - 1] + lastRight * offsetM, lastRight);
        }

        private void TryConnectPole(ref Vector3? prevPole, Vector2 pref, Vector2 pushDir)
        {
            if (!TryPlaceGroundedItem(pref, pushDir, 0.35f, 30f, out var xz, out var gy)) return;
            var top = new Vector3(xz.X, gy + PoleHeightM, xz.Y);
            _utilityPoles.Add(top);
            if (prevPole.HasValue)
                _powerSpans.Add(new OverheadPowerSpan { PoleA = prevPole.Value, PoleB = top, SagM = 0.85f, Energized = _gridPowered });
            prevPole = top;
        }

        private void TryAddGuardedSign(StreetSignKind kind, Vector2 pref, Vector2 pushDir, float yaw, int seed)
        {
            if (_signs.Count >= MaxSigns) return;
            var radius = kind == StreetSignKind.HighwayExit ? 0.95f : 0.42f;
            if (!TryPlaceGroundedItem(pref, pushDir, radius, 28f, out var xz, out var gy)) return;
            _signs.Add(new StreetSignRecord
            {
                SignKind = kind, PosXZ = xz, GroundY = gy, YawRad = yaw,
                DistrictIdx = ResolveDistrictIndex(xz, seed), StreetNameIdx = (byte)((seed + _signs.Count) & 0xFF)
            });
            if (kind == StreetSignKind.DistrictStreetName) DistrictSignCount++;
        }

        private void TryAddGuardedGuardrail(Vector2 a, Vector2 b)
        {
            var mid = (a + b) * 0.5f;
            if (!_roadGuard.IsClearOfRoads(a.X, a.Y, 0.25f)
                || !_roadGuard.IsClearOfRoads(mid.X, mid.Y, 0.25f)
                || !_roadGuard.IsClearOfRoads(b.X, b.Y, 0.25f))
                return;
            _roadGuard.RegisterPlaced(mid.X, mid.Y, 0.25f);
            _guardrails.Add(new GuardrailSegmentRecord
            {
                StartPos = new Vector3(a.X, SampleGroundY(a.X, a.Y) + 0.65f, a.Y),
                EndPos = new Vector3(b.X, SampleGroundY(b.X, b.Y) + 0.65f, b.Y)
            });
        }

        private void TryAddGuardedPoi(ParkWildernessPoiKind kind, Vector2 pref, Vector2 pushDir, float yaw)
        {
            if (_pois.Count >= MaxPois) return;
            var radius = kind switch
            {
                ParkWildernessPoiKind.RangerWatchtower => 2.6f,
                ParkWildernessPoiKind.PicnicShelter => 2.2f,
                ParkWildernessPoiKind.CampsiteClearing => 1.8f,
                _ => 1.2f
            };
            if (!TryPlaceGroundedItem(pref, pushDir, radius, 24f, out var xz, out var gy, maxNudgeM: 9.2f)) return;
            _pois.Add(new ParkAndWildernessPoiRecord { PoiKind = kind, PosXZ = xz, GroundY = gy, YawRad = yaw });
        }

        private bool TryPlaceGroundedItem(
            Vector2 preferredXZ, Vector2 pushDir, float radiusM, float maxSlopeDeg,
            out Vector2 resolvedXZ, out float groundedY, float maxNudgeM = 9.0f, bool checkBuildings = true)
        {
            resolvedXZ = preferredXZ;
            groundedY = 0f;
            if (!_roadGuard.TryFindClearSpot(preferredXZ, pushDir, radiusM, out var clearXZ, maxNudgeM, checkBuildings, checkPlaced: true))
                return false;
            if (!TrySampleGroundedPlacementY(clearXZ.X, clearXZ.Y, radiusM, maxSlopeDeg, out groundedY))
                return false;
            _roadGuard.RegisterPlaced(clearXZ.X, clearXZ.Y, radiusM);
            resolvedXZ = clearXZ;
            return true;
        }

        private float SampleGroundY(float x, float z)
        {
            var terrain = _host?.WorldScene?.Terrain;
            if (_walkableSurface != null && _walkableSurface.IndexedTerrainTileCount > 0)
                return _walkableSurface.SampleActorGroundY(terrain, x, z);
            if (terrain != null) return terrain.SampleSurfaceMax(x, z);
            return 0f;
        }

        private bool TrySampleGroundedPlacementY(float x, float z, float radiusM, float maxSlopeDeg, out float groundedY)
        {
            var cY = SampleGroundY(x, z);
            var r = Math.Clamp(radiusM, 0.35f, 2.2f);
            var yPx = SampleGroundY(x + r, z);
            var yNx = SampleGroundY(x - r, z);
            var yPz = SampleGroundY(x, z + r);
            var yNz = SampleGroundY(x, z - r);
            var maxDelta = MathF.Max(MathF.Max(MathF.Abs(yPx - cY), MathF.Abs(yNx - cY)),
                MathF.Max(MathF.Abs(yPz - cY), MathF.Abs(yNz - cY)));
            var maxAllowed = r * MathF.Tan(maxSlopeDeg * (MathF.PI / 180f));
            if (maxDelta > maxAllowed + 0.05f) { groundedY = cY; return false; }

            var minCornerY = MathF.Min(MathF.Min(yPx, yNx), MathF.Min(yPz, yNz));
            groundedY = MathF.Max(cY - 0.10f, minCornerY) - 0.015f;
            return true;
        }

        private static bool TryFindJunctionPoint(Vector2[] aPts, Vector2[] bPts, out Vector2 hitXZ)
        {
            var a0 = aPts[0]; var a1 = aPts[aPts.Length - 1]; var b0 = bPts[0]; var b1 = bPts[bPts.Length - 1];
            if (a0.DistanceSquaredTo(b0) <= 196f) { hitXZ = (a0 + b0) * 0.5f; return true; }
            if (a0.DistanceSquaredTo(b1) <= 196f) { hitXZ = (a0 + b1) * 0.5f; return true; }
            if (a1.DistanceSquaredTo(b0) <= 196f) { hitXZ = (a1 + b0) * 0.5f; return true; }
            if (a1.DistanceSquaredTo(b1) <= 196f) { hitXZ = (a1 + b1) * 0.5f; return true; }
            var stepA = Math.Max(1, aPts.Length / 6); var stepB = Math.Max(1, bPts.Length / 6);
            for (var ia = 0; ia < aPts.Length; ia += stepA)
                for (var ib = 0; ib < bPts.Length; ib += stepB)
                    if (aPts[ia].DistanceSquaredTo(bPts[ib]) <= 144f) { hitXZ = (aPts[ia] + bPts[ib]) * 0.5f; return true; }
            hitXZ = Vector2.Zero;
            return false;
        }
    }
}
