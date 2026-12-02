// GodotHttpControlBridge.VideoQa.cs — Video QA & Autonomous Flow HTTP routes (AF-1 + W2-4 + W3-C3):
// POST /qa/record_clip, GET /qa/record_status, GET /qa/landmarks (house78, fencedYard, boulevard
// with hard >=6m OBB clearance, commercial, shoreline, buildSpot), POST /qa/camera-mode,
// POST /qa/ui-screen, POST /qa/creator-yaw, POST /qa/stage-player, POST /qa/spawn-target. Strictly < 450L.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleVideoQaRoute(PendingRequest req)
        {
            if (req.Method == "POST" && req.Path == "/qa/record_clip") { HandleQaRecordClip(req); return true; }
            if (req.Method == "GET" && req.Path == "/qa/record_status") { HandleQaRecordStatus(req); return true; }
            if (req.Method == "GET" && req.Path == "/qa/landmarks") { HandleQaLandmarks(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/camera-mode") { HandleQaCameraMode(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/ui-screen") { HandleQaUiScreen(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/creator-yaw") { HandleQaCreatorYaw(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/stage-player") { HandleQaStagePlayer(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/spawn-target") { HandleQaSpawnTarget(req); return true; }
            return false;
        }

        private void HandleQaRecordClip(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"started\":false,\"error\":\"clip recorder unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var dur = Math.Clamp(ReadFloat(root, "durationSec", 3.0f), 0.5f, 30.0f);
            var outDir = ReadString(root, "outDir");
            var ok = rec.StartRecording(dur, outDir, ReadString(root, "probeId"), silentQaMode: true);
            req.CompleteJson(ok ? 200 : 409, JsonSerializer.Serialize(new { ok, started = ok, durationSec = R2(dur), outDir = !string.IsNullOrWhiteSpace(outDir) ? outDir : GodotRedPenExporter.DefaultInboxDir, error = ok ? "" : "recorder busy" }));
        }

        private void HandleQaRecordStatus(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"clip recorder unavailable\"}"); return; }
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, recording = rec.IsRecording, encoding = rec.IsEncoding, done = rec.IsDone, clipPath = rec.LastClipPath, contactSheetPath = rec.LastContactSheetPath, telemetryPath = rec.LastTelemetryPath, lastError = rec.LastError }));
        }

        private void HandleQaLandmarks(PendingRequest req)
        {
            var scene = _host?.WorldScene; var buildings = scene?.Buildings;
            var center = _host?.CityCenter ?? Vector2.Zero;
            var downtown = FindDensestCluster(buildings, center);
            var house78 = ResolveHouse78Landmark(buildings, center, out var h78Idx, out var h78Cam);
            var fencedYard = ResolveFencedYardLandmark(buildings, h78Idx, h78Cam, center);
            var boulevard = ResolveBoulevardLandmark(scene, buildings, downtown, center);
            var commercial = ResolveCommercialLandmark(buildings, downtown);
            var shoreline = ResolveShorelineLandmark(scene?.Terrain, downtown);
            var buildSpot = ResolveBuildSpotLandmark(scene, buildings, h78Cam, downtown);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, house78, fencedYard, boulevard, commercial, shoreline, buildSpot }));
        }

        private void HandleQaCameraMode(PendingRequest req)
        {
            var cam = _host?.CameraController;
            if (cam == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"camera controller unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var rawMode = (ReadString(root, "mode") ?? "").Trim().ToLowerInvariant();
            if (!TryParseCameraMode(rawMode, out var targetMode)) { req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "unknown camera mode (use 3rd|1st|rts)", mode = rawMode })); return; }
            ApplyCameraModeInternal(cam, targetMode, ResolvePlayerAnchorXZ(), ReadNullableFloat(root, "dist"), ReadNullableFloat(root, "pitch"));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, mode = FormatCameraModeShort(cam.ControlMode), controlMode = cam.ControlMode.ToString() }));
        }

        private void HandleQaCreatorYaw(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var yawDeg = ReadFloat(doc.RootElement, "yawDeg", 0f);
            var view = GodotGlbMeshExtractor.FindFirst<GodotCharacterCreatorView>(_host);
            if (view == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"creator view unavailable\"}"); return; }
            view.EnsurePreviewLoaded();
            view.SetPreviewYawDeg(yawDeg);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, yawDeg = R2(view.PreviewYawDeg) }));
        }

        private void HandleQaStagePlayer(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement; var anchor = ResolvePlayerAnchorXZ();
            var x = ReadFloat(r, "x", anchor.X); var z = ReadFloat(r, "z", anchor.Y);
            var yawDeg = ReadNullableFloat(r, "yawDeg");
            var modeStr = (ReadString(r, "mode") ?? "").Trim().ToLowerInvariant();
            var dist = ReadNullableFloat(r, "dist"); var pitch = ReadNullableFloat(r, "pitch");

            var realActors = _host?.Subsystems?.ActorSystem as GodotRealActorSystem;
            var y = realActors?.WalkableSurface != null
                ? realActors.WalkableSurface.SampleGroundY(_host?.WorldScene?.Terrain, x, z)
                : (_host?.WorldScene?.Terrain != null ? _host.WorldScene.Terrain.Sample(x, z) : 0f);
            var yawRad = yawDeg.HasValue ? Mathf.DegToRad(yawDeg.Value) : (realActors?.PlayerRoot?.Rotation.Y ?? 0f);

            _host?.SimHost?.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = x, FocusZ = z, TeleportPlayerX = x, TeleportPlayerZ = z });
            if (realActors?.PlayerRoot != null && GodotObject.IsInstanceValid(realActors.PlayerRoot))
            {
                realActors.PlayerRoot.GlobalPosition = new Vector3(x, y, z);
                realActors.PlayerRoot.Rotation = new Vector3(0f, yawRad, 0f);
                realActors.PlayerRoot.Visible = true;
            }
            if (_host?.LastFrame?.Player != null)
            {
                _host.LastFrame.Player.X = x; _host.LastFrame.Player.Y = y; _host.LastFrame.Player.Z = z;
                _host.LastFrame.Player.Yaw = -yawRad; _host.LastFrame.Player.Moving = false; _host.LastFrame.Player.Speed = 0f;
            }
            var cam = _host?.CameraController;
            if (cam != null && TryParseCameraMode(modeStr, out var targetMode)) ApplyCameraModeInternal(cam, targetMode, new Vector2(x, z), dist, pitch);
            else if (cam != null) _host.SetCameraControl(x, z, yawDeg ?? Mathf.RadToDeg(cam.YawRad), pitch ?? cam.PitchDeg, dist ?? cam.Distance);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, x = R2(x), y = R2(y), z = R2(z), yawDeg = R2(Mathf.RadToDeg(yawRad)) }));
        }

        private void HandleQaSpawnTarget(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var distM = Math.Clamp(ReadFloat(doc.RootElement, "distM", 5.5f), 2.5f, 20.0f);
            var anchor = ResolvePlayerAnchorXZ();
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var yaw = (pr != null && GodotObject.IsInstanceValid(pr)) ? pr.Rotation.Y : 0f;
            var tx = anchor.X + MathF.Sin(yaw) * distM; var tz = anchor.Y + MathF.Cos(yaw) * distM; var targetId = -1;

            // Spawn real sim zombie via PlaytestHost combat.spawn_target and read back exact world coords!
            if (_host?.SimHost != null)
            {
                var spawnArgs = new Dictionary<string, JsonElement> { ["distance"] = JsonSerializer.SerializeToElement(distM) };
                _host.SimHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.spawn_target", Args = spawnArgs });
                var stepFrame = _host.SimHost.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = anchor.X, FocusZ = anchor.Y });
                var zombies = stepFrame?.Zombies ?? _host.LastFrame?.Zombies;
                if (zombies != null && zombies.Count > 0)
                {
                    var best = zombies[zombies.Count - 1]; var bestD2 = float.MaxValue;
                    for (var i = 0; i < zombies.Count; i++)
                    {
                        float dx = zombies[i].X - anchor.X, dz = zombies[i].Z - anchor.Y, d2 = dx * dx + dz * dz;
                        if (d2 < bestD2) { bestD2 = d2; best = zombies[i]; }
                    }
                    tx = best.X; tz = best.Z; targetId = best.Id;
                }
            }
            var faceYaw = MathF.Atan2(tx - anchor.X, tz - anchor.Y);
            if (pr != null && GodotObject.IsInstanceValid(pr)) pr.Rotation = new Vector3(0f, faceYaw, 0f);
            if (_host?.LastFrame?.Player != null) _host.LastFrame.Player.Yaw = -faceYaw;
            var actualDist = MathF.Sqrt((tx - anchor.X) * (tx - anchor.X) + (tz - anchor.Y) * (tz - anchor.Y));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, x = R2(tx), z = R2(tz), targetId, aimYaw = R2(faceYaw), distM = R2(actualDist) }));
        }

        private void HandleQaUiScreen(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var screen = (ReadString(doc.RootElement, "screen") ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(screen)) { req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing screen\"}"); return; }
            if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"gameplay controller unavailable\"}"); return; }
            pt.RedPen?.Close(); _host.KeybindsPanel?.Close();

            bool ok;
            if (screen == "build")
            {
                pt.TrySwitchUiScreen("hud");
                if (!pt.IsBuildModeActive) pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true });
                ok = pt.IsBuildModeActive;
            }
            else
            {
                if (pt.IsBuildModeActive) pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true });
                ok = pt.TrySwitchUiScreen(screen == "close" ? "hud" : screen);
            }
            req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, screen, error = ok ? "" : "unknown screen" }));
        }

        private void ApplyCameraModeInternal(ZomberaCameraController cam, GodotCameraControlMode targetMode, Vector2 snapXZ, float? dist, float? pitch)
        {
            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (pt != null)
            {
                pt.TrySwitchUiScreen("hud");
                if (targetMode == GodotCameraControlMode.FirstPerson) pt.HandleInput(new InputEventKey { Keycode = Key.Key1, Pressed = true });
                for (var attempt = 0; attempt < 3 && cam.ControlMode != targetMode; attempt++) pt.HandleInput(new InputEventKey { Keycode = Key.V, Pressed = true });
            }
            cam.SetControlMode(targetMode, snapXZ, dist, pitch);
            if (targetMode == GodotCameraControlMode.FirstPerson) cam.SetFirstPersonMouseCapture(false);
        }

        private object ResolveHouse78Landmark(List<WorldSimBuildingMeta> buildings, Vector2 center, out int resolvedIdx, out Vector2 resolvedCam)
        {
            var anchor = new Vector2(10088.76f, 667.99f);
            resolvedIdx = FindPreferredHouseIndex(buildings, anchor, preferIndex: 78, fallbackCenter: center);
            if (resolvedIdx < 0 || buildings == null)
            {
                resolvedCam = new Vector2(anchor.X, anchor.Y - 12f);
                return new { x = R2(anchor.X), z = R2(anchor.Y), camX = R2(resolvedCam.X), camZ = R2(resolvedCam.Y), yaw = 180f, building = 78 };
            }
            var b = buildings[resolvedIdx];
            var (camPos, yaw) = ComputeClearFacadeCamera(buildings, resolvedIdx, standoffFromFacadeM: 12f, minClearanceM: 4.5f);
            resolvedCam = camPos;
            return new { x = R2(b.X), z = R2(b.Z), camX = R2(camPos.X), camZ = R2(camPos.Y), yaw = R2(yaw), building = resolvedIdx };
        }

        private object ResolveFencedYardLandmark(List<WorldSimBuildingMeta> buildings, int house78Idx, Vector2 house78Cam, Vector2 center)
        {
            if (house78Idx < 0 || buildings == null || house78Idx >= buildings.Count)
                return new { x = R2(house78Cam.X), z = R2(house78Cam.Y), camX = R2(house78Cam.X), camZ = R2(house78Cam.Y), yaw = 35f, targetX = R2(center.X), targetZ = R2(center.Y) };

            var b = buildings[house78Idx]; var yardPos = house78Cam;
            var yaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(yardPos.X - b.X, yardPos.Y - b.Z)));
            if (MinBuildingFootprintClearance(buildings, yardPos) < 5.5f) (yardPos, yaw) = ComputeClearFacadeCamera(buildings, house78Idx, 11f, 5.5f);
            if (MinBuildingFootprintClearance(buildings, yardPos) < 5.5f) yardPos = FindOpenGroundPoint(buildings, null, null, yardPos, 6.0f, 0f, 48f);
            return new { x = R2(yardPos.X), z = R2(yardPos.Y), camX = R2(yardPos.X), camZ = R2(yardPos.Y), yaw = R2(yaw), targetX = R2(b.X), targetZ = R2(b.Z) };
        }

        private object ResolveBoulevardLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 downtown, Vector2 center)
        {
            // Hard 3-tier clearance ladder: require mid, camPos (-14m) & ahead (+14m) ALL >= 6.0m outside every building OBB!
            var ok = TryPickClearBoulevard(scene, buildings, downtown, 360f, 3, 6.0f, false, out var pos, out var dir, out var clearM, out var urban);
            if (!ok) ok = TryPickClearBoulevard(scene, buildings, downtown, 520f, 1, 6.0f, false, out pos, out dir, out clearM, out urban);
            if (!ok) ok = TryPickClearBoulevard(scene, buildings, center, -1f, 0, 6.0f, true, out pos, out dir, out clearM, out urban);
            if (!ok)
            {
                pos = FindNearestRoadPoint(scene, downtown); clearM = MinBuildingFootprintClearance(buildings, pos);
                if (clearM < 6.0f) { pos = FindOpenGroundPoint(buildings, null, scene?.Terrain, pos, 6.5f, 0f, 64f); clearM = MinBuildingFootprintClearance(buildings, pos); }
                dir = Vector2.Down; urban = CountNearbyUrbanBuildings(buildings, pos, 45f);
            }
            return new { x = R2(pos.X), z = R2(pos.Y), yaw = R2(NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-dir.X, -dir.Y)))), clearM = R2(clearM), urbanCount = urban };
        }

        private static bool TryPickClearBoulevard(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 anchor, float radiusM, int minUrban, float minClearM, bool allowService, out Vector2 bestPos, out Vector2 bestDir, out float bestClear, out int bestUrban)
        {
            bestPos = anchor; bestDir = Vector2.Down; bestClear = 0f; bestUrban = 0;
            var roads = radiusM > 0f ? scene?.QueryPolylinesNear(anchor.X, anchor.Y, radiusM) : scene?.Polylines;
            if (roads == null || roads.Count == 0) return false;
            var bestScore = float.MinValue; var found = false;
            for (var i = 0; i < roads.Count; i++)
            {
                var r = roads[i]; if (r?.pointsXZ == null || r.pointsXZ.Count < 2 || (!allowService && r.isServiceLane)) continue;
                var pts = r.pointsXZ;
                for (var k = 0; k < pts.Count - 1; k++)
                {
                    var a = new Vector2(pts[k].x, pts[k].y); var b = new Vector2(pts[k + 1].x, pts[k + 1].y);
                    var seg = b - a; if (seg.LengthSquared() < 4.0f) continue;
                    var mid = (a + b) * 0.5f; var distDt = mid.DistanceTo(anchor);
                    if (radiusM > 0f && distDt > radiusM) continue;
                    var clearMid = MinBuildingFootprintClearance(buildings, mid);
                    if (clearMid < minClearM) continue;
                    var urban = CountNearbyUrbanBuildings(buildings, mid, 45f);
                    if (urban < minUrban) continue;
                    int k0 = Math.Max(0, k - 2), k1 = Math.Min(pts.Count - 1, k + 2);
                    var span = new Vector2(pts[k1].x - pts[k0].x, pts[k1].y - pts[k0].y);
                    var dir = span.LengthSquared() > 1f ? span.Normalized() : seg.Normalized();
                    var cBack = MinBuildingFootprintClearance(buildings, mid - dir * 14f);
                    var cFwd = MinBuildingFootprintClearance(buildings, mid + dir * 14f);
                    var minC = MathF.Min(clearMid, MathF.Min(cBack, cFwd));
                    if (minC < minClearM) continue;
                    if (cFwd > cBack) dir = -dir;
                    var score = urban * 120f + r.widthMeters * 30f + MathF.Min(minC, 18f) * 35f - distDt * 1.2f - (r.isServiceLane ? 500f : 0f);
                    if (score > bestScore) { found = true; bestScore = score; bestPos = mid; bestDir = dir; bestClear = minC; bestUrban = urban; }
                }
            }
            return found;
        }

        private object ResolveBuildSpotLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 house78Cam, Vector2 fallback)
        {
            var spot = FindOpenGroundPoint(buildings, scene, scene?.Terrain, house78Cam.LengthSquared() > 1f ? house78Cam : fallback, 10.0f, 10.0f, 84f);
            return new { x = R2(spot.X), z = R2(spot.Y), yaw = 38f };
        }

        private object ResolveCommercialLandmark(List<WorldSimBuildingMeta> buildings, Vector2 downtown)
        {
            if (buildings == null || buildings.Count == 0) return new { x = R2(downtown.X), z = R2(downtown.Y), building = -1 };
            var bestIdx = -1; var bestScore = float.MinValue;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i]; var d = new Vector2(b.X - downtown.X, b.Z - downtown.Y).Length(); if (d > 520f) continue;
                var score = (IsCommercialUse(b.Use) ? 2000f : 0f) + MathF.Min(b.Width * b.Depth, 400f) - d * 1.4f;
                if (score > bestScore) { bestScore = score; bestIdx = i; }
            }
            var picked = bestIdx >= 0 ? buildings[bestIdx] : buildings[0];
            return new { x = R2(picked.X), z = R2(picked.Z), building = bestIdx >= 0 ? bestIdx : 0 };
        }

        private object ResolveShorelineLandmark(WorldTerrainSampler terrain, Vector2 center)
        {
            if (terrain == null) return new { x = R2(center.X), z = R2(center.Y), yaw = 180f };
            var bestPos = center; var bestSeaDir = Vector2.Down; var bestScore = float.MinValue;
            for (var step = 0; step < 36; step++)
            {
                var ang = step * (MathF.Tau / 36f); var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                for (var dist = 120f; dist <= 1800f; dist += 65f)
                {
                    var p = center + dir * dist; var y = terrain.Sample(p.X, p.Y);
                    if (y < 3.0f || y > 14.0f || terrain.Sample(p.X + dir.X * 80f, p.Y + dir.Y * 80f) > 0.5f) continue;
                    var score = 2000f - dist - MathF.Abs(y - 7.5f) * 25f;
                    if (score > bestScore) { bestScore = score; bestPos = p; bestSeaDir = dir; }
                    break;
                }
            }
            return new { x = R2(bestPos.X), z = R2(bestPos.Y), yaw = R2(NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-bestSeaDir.X, -bestSeaDir.Y)))) };
        }

        private static int FindPreferredHouseIndex(List<WorldSimBuildingMeta> buildings, Vector2 anchor, int preferIndex, Vector2 fallbackCenter)
        {
            if (buildings == null || buildings.Count == 0) return -1;
            if (preferIndex >= 0 && preferIndex < buildings.Count && IsResidentialUse(buildings[preferIndex].Use))
            {
                var p = buildings[preferIndex];
                if (new Vector2(p.X - anchor.X, p.Z - anchor.Y).LengthSquared() <= 90f * 90f) return preferIndex;
            }
            var bestIdx = FindNearestHouseTo(buildings, anchor, 180f);
            if (bestIdx >= 0) return bestIdx;
            bestIdx = FindNearestHouseTo(buildings, fallbackCenter, 900f);
            return bestIdx >= 0 ? bestIdx : 0;
        }

        private static int FindNearestHouseTo(List<WorldSimBuildingMeta> buildings, Vector2 pos, float maxDistM)
        {
            var bestIdx = -1; var bestD2 = maxDistM * maxDistM;
            for (var i = 0; i < buildings.Count; i++)
            {
                if (!IsResidentialUse(buildings[i].Use)) continue;
                float dx = buildings[i].X - pos.X, dz = buildings[i].Z - pos.Y, d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            return bestIdx;
        }

        private static (Vector2 camPos, float yawDeg) ComputeClearFacadeCamera(List<WorldSimBuildingMeta> buildings, int idx, float standoffFromFacadeM, float minClearanceM)
        {
            var b = buildings[idx]; var origin = new Vector2(b.X, b.Z);
            var rot = Basis.FromEuler(new Vector3(0f, b.YawRad, 0f));
            Vector3[] localDirs = { Vector3.Forward, Vector3.Back, Vector3.Right, Vector3.Left };
            float[] halfSpans = { b.Depth * 0.5f, b.Depth * 0.5f, b.Width * 0.5f, b.Width * 0.5f };
            float[] standoffs = { standoffFromFacadeM, standoffFromFacadeM + 3f, standoffFromFacadeM - 2f, 16f };
            for (var d = 0; d < localDirs.Length; d++)
            {
                var wDir3 = rot * localDirs[d]; var dir2 = new Vector2(wDir3.X, wDir3.Z).Normalized();
                for (var s = 0; s < standoffs.Length; s++)
                {
                    var cand = origin + dir2 * (halfSpans[d] + standoffs[s]);
                    if (MinBuildingFootprintClearance(buildings, cand) >= minClearanceM)
                        return (cand, NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(dir2.X, dir2.Y))));
                }
            }
            var fb3 = rot * Vector3.Forward; var fb2 = new Vector2(fb3.X, fb3.Z).Normalized();
            return (origin + fb2 * (b.Depth * 0.5f + standoffFromFacadeM), NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(fb2.X, fb2.Y))));
        }

        private static Vector2 FindOpenGroundPoint(List<WorldSimBuildingMeta> buildings, LoadedWorldSimScene scene, WorldTerrainSampler terrain, Vector2 origin, float minBuildingM, float minRoadM, float maxRadiusM)
        {
            for (var r = 12f; r <= maxRadiusM; r += 6f)
            {
                for (var step = 0; step < 24; step++)
                {
                    var ang = step * (MathF.Tau / 24f); var pt = origin + new Vector2(MathF.Cos(ang) * r, MathF.Sin(ang) * r);
                    if (MinBuildingFootprintClearance(buildings, pt) < minBuildingM) continue;
                    if (minRoadM > 0f && IsNearAnyRoad(scene, pt, minRoadM)) continue;
                    if (terrain != null)
                    {
                        var y = terrain.Sample(pt.X, pt.Y); if (y < 2.5f) continue;
                        if (MathF.Max(MathF.Abs(terrain.Sample(pt.X + 4f, pt.Y) - y), MathF.Abs(terrain.Sample(pt.X, pt.Y + 4f) - y)) * 0.25f > 0.18f) continue;
                    }
                    return pt;
                }
            }
            return origin + new Vector2(14f, 10f);
        }

        private static bool IsNearAnyRoad(LoadedWorldSimScene scene, Vector2 pt, float minDistM)
        {
            var roads = scene?.QueryPolylinesNear(pt.X, pt.Y, minDistM + 32f);
            if (roads == null || roads.Count == 0) return false;
            var r2 = minDistM * minDistM;
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i]?.pointsXZ; if (pts == null || pts.Count < 2) continue;
                for (var k = 0; k < pts.Count - 1; k++)
                    if ((ClosestPointOnSeg(pts[k].x, pts[k].y, pts[k + 1].x, pts[k + 1].y, pt.X, pt.Y) - pt).LengthSquared() < r2) return true;
            }
            return false;
        }

        private static float MinBuildingFootprintClearance(List<WorldSimBuildingMeta> buildings, Vector2 pt)
        {
            if (buildings == null || buildings.Count == 0) return 99f;
            var minDist = 99f;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i]; float dx = pt.X - b.X, dz = pt.Y - b.Z; if (dx * dx + dz * dz > 64f * 64f) continue;
                var loc = Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)) * new Vector3(dx, 0f, dz);
                float ox = MathF.Max(0f, MathF.Abs(loc.X) - b.Width * 0.5f), oz = MathF.Max(0f, MathF.Abs(loc.Z) - b.Depth * 0.5f);
                var d = (ox == 0f && oz == 0f) ? -1f : MathF.Sqrt(ox * ox + oz * oz);
                if (d < minDist) minDist = d;
            }
            return minDist;
        }

        private static int CountNearbyUrbanBuildings(List<WorldSimBuildingMeta> buildings, Vector2 pt, float radiusM)
        {
            if (buildings == null) return 0;
            var count = 0; var r2 = radiusM * radiusM;
            for (var i = 0; i < buildings.Count; i++)
            {
                float dx = buildings[i].X - pt.X, dz = buildings[i].Z - pt.Y;
                if (dx * dx + dz * dz <= r2) count += IsCommercialUse(buildings[i].Use) ? 2 : 1;
            }
            return count;
        }

        private Vector2 ResolvePlayerAnchorXZ()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            return (pr != null && GodotObject.IsInstanceValid(pr)) ? new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z) : (_host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero);
        }

        private static bool TryParseCameraMode(string raw, out GodotCameraControlMode mode)
        {
            switch (raw)
            {
                case "3rd": case "third": case "directthirdperson": mode = GodotCameraControlMode.DirectThirdPerson; return true;
                case "1st": case "first": case "firstperson": mode = GodotCameraControlMode.FirstPerson; return true;
                case "rts": case "tactical": case "rtstactical": mode = GodotCameraControlMode.RtsTactical; return true;
                default: mode = GodotCameraControlMode.RtsTactical; return false;
            }
        }

        private static string FormatCameraModeShort(GodotCameraControlMode mode) =>
            mode == GodotCameraControlMode.DirectThirdPerson ? "3rd" : (mode == GodotCameraControlMode.FirstPerson ? "1st" : "rts");

        private static bool IsResidentialUse(string use) =>
            string.IsNullOrEmpty(use) || use.Contains("house", StringComparison.OrdinalIgnoreCase) || use.Contains("resid", StringComparison.OrdinalIgnoreCase) || use.Contains("home", StringComparison.OrdinalIgnoreCase);

        private static bool IsCommercialUse(string use) =>
            !string.IsNullOrEmpty(use) && (use.Contains("commerc", StringComparison.OrdinalIgnoreCase) || use.Contains("retail", StringComparison.OrdinalIgnoreCase) || use.Contains("shop", StringComparison.OrdinalIgnoreCase) || use.Contains("clinic", StringComparison.OrdinalIgnoreCase) || use.Contains("market", StringComparison.OrdinalIgnoreCase));

        private static float NormalizeYawDeg(float deg) { var m = deg % 360f; return m < 0f ? m + 360f : m; }
        private static float R2(float v) => MathF.Round(v, 2);
    }
}
