// GodotHttpControlBridge.VideoQa.cs — Video QA & Autonomous Flow HTTP routes (AF-1..W10-A1):
// POST /qa/record_clip, GET /qa/record_status, GET /qa/landmarks, POST /qa/camera-mode, POST /qa/cam,
// POST /qa/drive-chase, POST /qa/reset-outbreak (clears zombies + blood pools + corpses/ragdolls + restores peds/HUD),
// POST /qa/traffic-rehome, POST /qa/traffic-clear, POST /qa/ui-screen, POST /qa/creator-yaw,
// POST /qa/creator-focus, POST /qa/stage-player, POST /qa/spawn-target, POST /qa/spawn-horde-lane, POST /qa/vault.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private static readonly string[] TreeTokens = { "tree", "pine", "broadleaf", "euc", "gum", "conifer", "canopy", "oak", "birch", "maple", "cedar", "spruce", "foliage", "veg", "bush", "shrub", "hedge", "woodland" };
        private static readonly string[] PoleTokens = { "pole", "lamp", "mast", "signal", "trafficlight", "streetlight", "power" };
        private static readonly string[] TreePlacementPats = { "placements-city-trees.json", "placements-city-garden-*.json", "placements-parks.json", "placements-wilderness-nature-*.json" };
        private static readonly string[] PolePlacementPats = { "placements-power-lines.json", "placements-street-lamps.json", "placements-traffic-lights.json", "placements-street-signs.json" };
        private static MethodInfo _clearTrafficNearMethod, _ballisticsClearGoreMethod, _goreClearMethod, _spawnTargetZombieMethod;
        private static bool _clearTrafficNearProbed, _goreMethodsProbed, _directFieldsProbed, _spawnTargetZombieProbed;
        private static FieldInfo _fDirectPos, _fDirectInit, _fDirectTarget, _fDirectYaw, _fDirectMoving, _fDirectSpeed;
        private static int _savedMaxPedestrians = -1;

        private bool TryHandleVideoQaRoute(PendingRequest req)
        {
            if (req.Method == "GET" && req.Path == "/qa/record_status") { HandleQaRecordStatus(req); return true; }
            if (req.Method == "GET" && req.Path == "/qa/landmarks") { HandleQaLandmarks(req); return true; }
            if (req.Method != "POST") return false;
            switch (req.Path)
            {
                case "/qa/record_clip": HandleQaRecordClip(req); return true;
                case "/qa/camera-mode": HandleQaCameraMode(req); return true;
                case "/qa/cam": HandleQaCam(req); return true;
                case "/qa/drive-chase": HandleQaDriveChase(req); return true;
                case "/qa/reset-outbreak": HandleQaResetOutbreak(req); return true;
                case "/qa/traffic-rehome": HandleQaTrafficRehome(req); return true;
                case "/qa/traffic-clear": HandleQaTrafficClear(req); return true;
                case "/qa/ui-screen": HandleQaUiScreen(req); return true;
                case "/qa/creator-yaw": HandleQaCreatorYaw(req); return true;
                case "/qa/creator-focus": HandleQaCreatorFocus(req); return true;
                case "/qa/stage-player": HandleQaStagePlayer(req); return true;
                case "/qa/spawn-target": HandleQaSpawnTarget(req); return true;
                case "/qa/spawn-horde-lane": HandleQaSpawnHordeLane(req); return true;
                case "/qa/vault": HandleQaVault(req); return true;
                default: return false;
            }
        }
        private void HandleQaRecordClip(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"started\":false,\"error\":\"clip recorder unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement; var dur = Math.Clamp(ReadFloat(root, "durationSec", 3.0f), 0.5f, 30.0f); var outDir = ReadString(root, "outDir");
            var ok = rec.StartRecording(dur, outDir, ReadString(root, "probeId"), silentQaMode: true);
            req.CompleteJson(ok ? 200 : 409, JsonSerializer.Serialize(new { ok, started = ok, durationSec = R2(dur), outDir = !string.IsNullOrWhiteSpace(outDir) ? outDir : GodotRedPenExporter.DefaultInboxDir, error = ok ? "" : "recorder busy" }));
        }
        private void HandleQaRecordStatus(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"clip recorder unavailable\"}"); return; }
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, recording = rec.IsRecording, encoding = rec.IsEncoding, done = rec.IsDone, clipPath = rec.LastClipPath, contactSheetPath = rec.LastContactSheetPath, telemetryPath = rec.LastTelemetryPath, lastError = rec.LastError }));
        }
        private void HandleQaCam(PendingRequest req)
        {
            var cam = _host?.CameraController; if (cam == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"camera controller unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            cam.ApplyCameraSpec(ReadFloat(r, "x", cam.TargetXZ.X), ReadFloat(r, "z", cam.TargetXZ.Y), ReadFloat(r, "yaw", Mathf.RadToDeg(cam.YawRad)), ReadFloat(r, "pitch", cam.PitchDeg), ReadFloat(r, "dist", cam.Distance), ReadNullableFloat(r, "pivotY"));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, dist = R2(cam.Distance), pitch = R2(cam.PitchDeg), yaw = R2(Mathf.RadToDeg(cam.YawRad)) }));
        }
        private void HandleQaDriveChase(PendingRequest req)
        {
            var cam = _host?.CameraController; if (cam == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"camera controller unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            var drv = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            float dist = ReadFloat(r, "dist", 8.2f), pitch = ReadFloat(r, "pitch", 16.0f), pivotY = ReadNullableFloat(r, "pivotY") ?? 1.65f;
            var fbYaw = ReadNullableFloat(r, "fallbackYawDeg"); Vector2 posXZ = (drv != null && drv.IsActive) ? new Vector2(drv.Position.X, drv.Position.Z) : ResolvePlayerAnchorXZ();
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            float headingRad = (drv != null && drv.IsActive) ? drv.YawRad : (fbYaw.HasValue ? Mathf.DegToRad(fbYaw.Value) : (pr != null && GodotObject.IsInstanceValid(pr) ? pr.Rotation.Y : 0f));
            var chaseYawDeg = NormalizeYawDeg(Mathf.RadToDeg(headingRad + MathF.PI));
            cam.SetDriveChaseLock(posXZ, chaseYawDeg, pitch, dist, pivotY);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, driving = drv?.IsActive ?? false, x = R2(posXZ.X), z = R2(posXZ.Y), chaseYawDeg = R2(chaseYawDeg), dist = R2(cam.Distance), pitch = R2(cam.PitchDeg) }));
        }
        private void HandleQaResetOutbreak(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            _host?.SetAtmosphereControl(ReadFloat(r, "hour", 11.5f), ParseWeather(ReadString(r, "weather")) ?? WeatherPreset.Clear, 0.0f); _host?.SetHordeCount(0); _host?.SetHudVisible(true);
            var anchor = ResolvePlayerAnchorXZ();
            if (_host?.SimHost != null) { ClearCollectionField(_host.SimHost, "_zombies", BindingFlags.Instance | BindingFlags.NonPublic); if (_savedMaxPedestrians >= 0) { SetSimPedestriansCap(_host.SimHost, _savedMaxPedestrians); _savedMaxPedestrians = -1; } }
            _host?.SimHost?.Step(new GameSimStepRequest { Ticks = 2, Outbreak = 0.0f, FocusMode = "player", FocusX = anchor.X, FocusZ = anchor.Y });
            if (_host?.LastFrame != null) { _host.LastFrame.Zombies?.Clear(); _host.LastFrame.Outbreak = 0.0f; _host.LastFrame.OutbreakPhase = "incipient"; }
            ClearAllCorpsesAndBloodPools();
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, goreCleared = true, zombies = _host?.LastFrame?.Zombies?.Count ?? 0, extraHorde = _host?.Subsystems?.ActorSystem?.ExtraStressZombies ?? 0 }));
        }
        private void ClearAllCorpsesAndBloodPools()
        {
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var bal = _host?.Ballistics; var gore = _host?.GoreSystem;
            if (!_goreMethodsProbed)
            {
                _goreMethodsProbed = true;
                _ballisticsClearGoreMethod = bal?.GetType().GetMethod("ClearCorpseAndBloodPools", Type.EmptyTypes) ?? bal?.GetType().GetMethod("ClearBloodAndCorpses", Type.EmptyTypes);
                _goreClearMethod = gore?.GetType().GetMethod("ClearCorpseAndBloodPools", Type.EmptyTypes) ?? gore?.GetType().GetMethod("ClearAll", Type.EmptyTypes);
            }
            if (bal != null)
            {
                try { _ballisticsClearGoreMethod?.Invoke(bal, null); } catch { }
                ClearArrayField(bal, "_bloodPools", bf); ClearArrayField(bal, "_bloodSprays", bf); ClearArrayField(bal, "_corpses", bf);
                ClearCollectionField(bal, "_visualZombieHp", bf); ClearCollectionField(bal, "_visualDeadZombieIds", bf);
                ZeroMultiMeshField(bal, "_bloodPoolMm", bf); ZeroMultiMeshField(bal, "_bloodSprayMm", bf); ZeroMultiMeshField(bal, "_corpseMm", bf);
            }
            if (gore != null)
            {
                try { _goreClearMethod?.Invoke(gore, null); } catch { }
                ClearArrayField(gore, "_sprays", bf); ClearArrayField(gore, "_stumps", bf); ClearArrayField(gore, "_decals", bf);
                DeactivateElementsField(gore, "_limbs", bf); DeactivateElementsField(gore, "_ragdolls", bf);
                ZeroMultiMeshField(gore, "_limbMm", bf); ZeroMultiMeshField(gore, "_stumpMm", bf); ZeroMultiMeshField(gore, "_stumpBoneMm", bf);
                ZeroMultiMeshField(gore, "_decalMm", bf); ZeroMultiMeshField(gore, "_sprayMm", bf); ZeroMultiMeshField(gore, "_ragdollMm", bf);
                gore.GetType().GetField("_activeDecalCount", bf)?.SetValue(gore, 0); gore.GetType().GetField("_activeStumpCount", bf)?.SetValue(gore, 0);
            }
        }
        private static void ClearArrayField(object o, string name, BindingFlags bf) { if (o.GetType().GetField(name, bf)?.GetValue(o) is Array a) Array.Clear(a, 0, a.Length); }
        private static void ClearCollectionField(object o, string name, BindingFlags bf) { var v = o.GetType().GetField(name, bf)?.GetValue(o); if (v is IDictionary d) d.Clear(); else v?.GetType().GetMethod("Clear", Type.EmptyTypes)?.Invoke(v, null); }
        private static void ZeroMultiMeshField(object o, string name, BindingFlags bf) { if (o.GetType().GetField(name, bf)?.GetValue(o) is MultiMesh mm) mm.VisibleInstanceCount = 0; }
        private static void DeactivateElementsField(object o, string name, BindingFlags bf) { if (o.GetType().GetField(name, bf)?.GetValue(o) is not Array a) return; foreach (var el in a) { if (el == null) continue; el.GetType().GetField("Active", bf)?.SetValue(el, false); el.GetType().GetProperty("Active", bf)?.SetValue(el, false); } }
        private void HandleQaTrafficRehome(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            var anchor = ResolvePlayerAnchorXZ(); float x = ReadFloat(r, "x", anchor.X), z = ReadFloat(r, "z", anchor.Y);
            _host?.AutonomousTraffic?.RehomeNearPoint(new Vector2(x, z), _host?.WorldScene?.Terrain, _host?.LastFrame);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = _host?.AutonomousTraffic != null, x = R2(x), z = R2(z) }));
        }
        private void HandleQaTrafficClear(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            var anchor = ResolvePlayerAnchorXZ(); float x = ReadFloat(r, "x", anchor.X), z = ReadFloat(r, "z", anchor.Y);
            float radiusM = Math.Clamp(ReadFloat(r, "radiusM", 55.0f), 10.0f, 180.0f), suppressSec = Math.Clamp(ReadFloat(r, "suppressSec", 6.0f), 0.5f, 30.0f);
            var traffic = _host?.AutonomousTraffic; var cleared = 0; var supported = false;
            if (traffic != null)
            {
                if (!_clearTrafficNearProbed) { _clearTrafficNearProbed = true; _clearTrafficNearMethod = traffic.GetType().GetMethod("ClearTrafficNear", new[] { typeof(Vector2), typeof(float), typeof(float) }); }
                if (_clearTrafficNearMethod != null) { supported = true; if (_clearTrafficNearMethod.Invoke(traffic, new object[] { new Vector2(x, z), radiusM, suppressSec }) is int n) cleared = n; }
            }
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, supported, cleared, x = R2(x), z = R2(z), radiusM = R2(radiusM), suppressSec = R2(suppressSec) }));
        }
        private void HandleQaLandmarks(PendingRequest req)
        {
            var scene = _host?.WorldScene; var buildings = scene?.Buildings;
            var center = _host?.CityCenter ?? Vector2.Zero; var downtown = FindDensestCluster(buildings, center);
            var h78Anchor = new Vector2(10088.76f, 667.99f); var h78Idx = FindPreferredHouseIndex(buildings, h78Anchor, 78, center);
            var h78Pos = (h78Idx >= 0 && buildings != null) ? new Vector2(buildings[h78Idx].X, buildings[h78Idx].Z) : h78Anchor;
            var scenePath = _host?.AssetPaths?.SceneJsonPath; CollectNearbyTreesAndPoles(_host, scenePath, h78Pos, 260f, out var trees, out var poles);
            var fences = LoadNearbyWoodenFences(scenePath, h78Pos, 200f);
            var house78 = ResolveHouse78Landmark(scene, buildings, trees, poles, h78Idx, h78Pos, out var h78Cam);
            var fencedYard = ResolveFencedYardLandmark(buildings, trees, h78Idx, h78Cam, center);
            var vaultFence = ResolveVaultFenceLandmark(buildings, trees, fences, h78Pos, h78Cam);
            var hillsideFence = ResolveHillsideFenceLandmark(scene, buildings, trees, fences, h78Pos, h78Cam);
            var boulevard = ResolveBoulevardLandmark(scene, buildings, downtown, center);
            var commercial = ResolveCommercialLandmark(buildings, downtown);
            var shoreline = ResolveShorelineLandmark(scene?.Terrain, downtown);
            var buildSpot = ResolveBuildSpotLandmark(scene, buildings, trees, poles, h78Cam, downtown, out var bsVec);
            var openWalk = ResolveOpenWalkLandmark(buildings, trees, bsVec);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, house78, fencedYard, vaultFence, hillsideFence, openWalk, boulevard, commercial, shoreline, buildSpot, treesScanned = trees.Count, polesScanned = poles.Count, fencesScanned = fences.Count }));
        }
        private void HandleQaCameraMode(PendingRequest req)
        {
            var cam = _host?.CameraController; if (cam == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"camera controller unavailable\"}"); return; }
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement; var rawMode = (ReadString(root, "mode") ?? "").Trim().ToLowerInvariant();
            if (!TryParseCameraMode(rawMode, out var targetMode)) { req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "unknown camera mode (use 3rd|1st|rts)", mode = rawMode })); return; }
            ApplyCameraModeInternal(cam, targetMode, ResolvePlayerAnchorXZ(), ReadNullableFloat(root, "dist"), ReadNullableFloat(root, "pitch"), ReadNullableFloat(root, "yawDeg"));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, mode = FormatCameraModeShort(cam.ControlMode), controlMode = cam.ControlMode.ToString() }));
        }
        private void HandleQaCreatorYaw(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var view = GodotGlbMeshExtractor.FindFirst<GodotCharacterCreatorView>(_host);
            if (view == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"creator view unavailable\"}"); return; }
            var r = doc.RootElement; view.EnsurePreviewLoaded();
            var focus = ReadString(r, "focus"); if (!string.IsNullOrWhiteSpace(focus)) GodotCharacterCreatorBridge.SetCreatorCameraFocus(_host, focus);
            view.SetPreviewYawDeg(ReadFloat(r, "yawDeg", view.PreviewYawDeg));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, yawDeg = R2(view.PreviewYawDeg), focus = view.CameraFocus }));
        }
        private void HandleQaCreatorFocus(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var view = GodotGlbMeshExtractor.FindFirst<GodotCharacterCreatorView>(_host);
            if (view == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"creator view unavailable\"}"); return; }
            var r = doc.RootElement; view.EnsurePreviewLoaded();
            var mode = GodotCharacterCreatorBridge.SetCreatorCameraFocus(_host, ReadString(r, "focus") ?? "full");
            var yawDeg = ReadNullableFloat(r, "yawDeg"); if (yawDeg.HasValue) view.SetPreviewYawDeg(yawDeg.Value);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, focus = mode, yawDeg = R2(view.PreviewYawDeg) }));
        }
        private void HandleQaVault(PendingRequest req)
        {
            if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"gameplay controller unavailable\"}"); return; }
            if (!string.IsNullOrWhiteSpace(req.Body))
            {
                using var doc = JsonDocument.Parse(req.Body); var r = doc.RootElement;
                float? fx = ReadNullableFloat(r, "faceX"), fz = ReadNullableFloat(r, "faceZ"); var pr = _host.Subsystems?.ActorSystem?.PlayerRoot;
                if (fx.HasValue && fz.HasValue && pr != null && GodotObject.IsInstanceValid(pr)) { var yaw = MathF.Atan2(fx.Value - pr.GlobalPosition.X, fz.Value - pr.GlobalPosition.Z); pr.Rotation = new Vector3(0f, yaw, 0f); if (_host.LastFrame?.Player != null) _host.LastFrame.Player.Yaw = -yaw; }
            }
            pt.HandleInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, vaulting = pt.IsPlayerVaulting, jumpOffsetY = R2(pt.PlayerJumpOffsetY) }));
        }
        private static void SyncPlaytestDirectPose(GodotPlaytestController pt, Vector2 xz, float yawRad)
        {
            if (pt == null) return;
            if (!_directFieldsProbed)
            {
                _directFieldsProbed = true; var t = typeof(GodotPlaytestController); const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic;
                _fDirectPos = t.GetField("_directPosXZ", bf); _fDirectInit = t.GetField("_directPoseInitialized", bf); _fDirectTarget = t.GetField("_directMoveTargetXZ", bf);
                _fDirectYaw = t.GetField("_directVisualYaw", bf); _fDirectMoving = t.GetField("_directMoving", bf); _fDirectSpeed = t.GetField("_directSpeedMps", bf);
            }
            _fDirectPos?.SetValue(pt, xz); _fDirectInit?.SetValue(pt, true); _fDirectTarget?.SetValue(pt, null);
            _fDirectYaw?.SetValue(pt, yawRad); _fDirectMoving?.SetValue(pt, false); _fDirectSpeed?.SetValue(pt, 0f);
        }
        private void HandleQaStagePlayer(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement; var anchor = ResolvePlayerAnchorXZ();
            float x = ReadFloat(r, "x", anchor.X), z = ReadFloat(r, "z", anchor.Y);
            float? yawDeg = ReadNullableFloat(r, "yawDeg"), camYawDeg = ReadNullableFloat(r, "camYawDeg"), dist = ReadNullableFloat(r, "dist"), pitch = ReadNullableFloat(r, "pitch"), pivotY = ReadNullableFloat(r, "pivotY");
            var modeStr = (ReadString(r, "mode") ?? "").Trim().ToLowerInvariant();
            var realActors = _host?.Subsystems?.ActorSystem as GodotRealActorSystem;
            var y = realActors?.WalkableSurface != null ? realActors.WalkableSurface.SampleGroundY(_host?.WorldScene?.Terrain, x, z) : (_host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f);
            var yawRad = yawDeg.HasValue ? Mathf.DegToRad(yawDeg.Value) : (realActors?.PlayerRoot?.Rotation.Y ?? 0f);
            _host?.SimHost?.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = x, FocusZ = z, TeleportPlayerX = x, TeleportPlayerZ = z });
            if (realActors?.PlayerRoot != null && GodotObject.IsInstanceValid(realActors.PlayerRoot)) { realActors.PlayerRoot.GlobalPosition = new Vector3(x, y, z); realActors.PlayerRoot.Rotation = new Vector3(0f, yawRad, 0f); realActors.PlayerRoot.Visible = true; }
            if (_host?.LastFrame?.Player is { } p) { p.X = x; p.Y = y; p.Z = z; p.Yaw = -yawRad; p.Moving = false; p.Speed = 0f; }
            SyncPlaytestDirectPose(_host?.Subsystems?.GameplaySystem as GodotPlaytestController, new Vector2(x, z), yawRad);
            var cam = _host?.CameraController;
            if (cam != null && TryParseCameraMode(modeStr, out var targetMode))
            {
                ApplyCameraModeInternal(cam, targetMode, new Vector2(x, z), dist, pitch, camYawDeg);
                if (targetMode == GodotCameraControlMode.RtsTactical) cam.ApplyCameraSpec(x, z, camYawDeg ?? yawDeg ?? Mathf.RadToDeg(cam.YawRad), pitch ?? cam.PitchDeg, dist ?? cam.Distance, pivotY);
            }
            else if (cam != null) cam.ApplyCameraSpec(x, z, camYawDeg ?? yawDeg ?? Mathf.RadToDeg(cam.YawRad), pitch ?? cam.PitchDeg, dist ?? cam.Distance, pivotY);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, x = R2(x), y = R2(y), z = R2(z), yawDeg = R2(Mathf.RadToDeg(yawRad)) }));
        }
        private void HandleQaSpawnTarget(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var distM = Math.Clamp(ReadFloat(doc.RootElement, "distM", 5.5f), 1.4f, 20.0f);
            var anchor = ResolvePlayerAnchorXZ(); var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var yaw = (pr != null && GodotObject.IsInstanceValid(pr)) ? pr.Rotation.Y : 0f;
            float wantX = anchor.X + MathF.Sin(yaw) * distM, wantZ = anchor.Y + MathF.Cos(yaw) * distM, tx = wantX, tz = wantZ; var targetId = -1;
            if (_host?.SimHost != null)
            {
                _host.SimHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.spawn_target", Args = new Dictionary<string, JsonElement> { ["distance"] = JsonSerializer.SerializeToElement(distM) } });
                var zombies = (_host.SimHost.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = anchor.X, FocusZ = anchor.Y }))?.Zombies ?? _host.LastFrame?.Zombies;
                if (zombies != null && zombies.Count > 0)
                {
                    var best = zombies[zombies.Count - 1]; var bestD2 = float.MaxValue;
                    for (var i = 0; i < zombies.Count; i++) { float dx = zombies[i].X - anchor.X, dz = zombies[i].Z - anchor.Y, d2 = dx * dx + dz * dz; if (d2 < bestD2) { bestD2 = d2; best = zombies[i]; } }
                    if (MathF.Abs(MathF.Sqrt(bestD2) - distM) > 2.5f) { best.X = wantX; best.Z = wantZ; best.Y = _host?.WorldScene?.Terrain?.Sample(wantX, wantZ) ?? best.Y; }
                    tx = best.X; tz = best.Z; targetId = best.Id;
                }
            }
            var faceYaw = MathF.Atan2(tx - anchor.X, tz - anchor.Y);
            if (pr != null && GodotObject.IsInstanceValid(pr)) pr.Rotation = new Vector3(0f, faceYaw, 0f);
            if (_host?.LastFrame?.Player != null) _host.LastFrame.Player.Yaw = -faceYaw;
            SyncPlaytestDirectPose(_host?.Subsystems?.GameplaySystem as GodotPlaytestController, anchor, faceYaw);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, x = R2(tx), z = R2(tz), targetId, aimYaw = R2(faceYaw), aimYawDeg = R2(NormalizeYawDeg(Mathf.RadToDeg(faceYaw))), distM = R2(MathF.Sqrt((tx - anchor.X) * (tx - anchor.X) + (tz - anchor.Y) * (tz - anchor.Y))) }));
        }
        private void HandleQaSpawnHordeLane(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body); var r = doc.RootElement;
            var sim = _host?.SimHost; if (sim == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"sim host unavailable\"}"); return; }
            var anchor = ResolvePlayerAnchorXZ();
            float cx = ReadFloat(r, "x", anchor.X), cz = ReadFloat(r, "z", anchor.Y), lx = ReadFloat(r, "lureX", cx + 40f), lz = ReadFloat(r, "lureZ", cz);
            var fwd = new Vector2(ReadFloat(r, "fwdX", lx - cx), ReadFloat(r, "fwdZ", lz - cz));
            fwd = fwd.LengthSquared() > 1e-4f ? fwd.Normalized() : Vector2.Down;
            var right = new Vector2(-fwd.Y, fwd.X); var count = Math.Clamp((int)MathF.Round(ReadFloat(r, "count", 8f)), 4, 14);
            var outbreak = Math.Clamp(ReadFloat(r, "outbreak", 0.56f), 0.55f, 1.0f);
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic;
            ClearCollectionField(sim, "_zombies", bf); SetSimPedestriansCap(sim, 0);
            _host.SetAtmosphereControl(ReadFloat(r, "hour", 11.5f), ParseWeather(ReadString(r, "weather")) ?? WeatherPreset.Clear, outbreak);
            _host.SetHordeCount(0);
            if (!r.TryGetProperty("hud", out var hp) || hp.ValueKind != JsonValueKind.True) _host.SetHudVisible(false);
            if (!_spawnTargetZombieProbed) { _spawnTargetZombieProbed = true; _spawnTargetZombieMethod = sim.GetType().GetMethod("SpawnTargetZombieAt", bf); }
            var buildings = _host?.WorldScene?.Buildings; var spawned = 0;
            for (var i = 0; i < count && _spawnTargetZombieMethod != null; i++) { var pt = ComputeStaggeredLanePoint(new Vector2(cx, cz), fwd, right, i, count, buildings); _spawnTargetZombieMethod.Invoke(sim, new object[] { pt.X, pt.Y }); spawned++; }
            var frame = sim.Step(new GameSimStepRequest { Ticks = 1, Outbreak = outbreak, FocusMode = "camera", FocusX = cx, FocusZ = cz });
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = spawned > 0, spawned, zombies = frame?.Zombies?.Count ?? spawned }));
        }
        private static void SetSimPedestriansCap(object sim, int maxPeds)
        {
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var t = sim.GetType(); var tuning = t.GetField("_tuning", bf)?.GetValue(sim) as GameSimTuning;
            if (tuning != null) { if (maxPeds <= 0 && _savedMaxPedestrians < 0) _savedMaxPedestrians = tuning.MaxPedestrians; tuning.MaxPedestrians = Math.Max(0, maxPeds); }
            var crowd = t.GetField("_crowd", bf)?.GetValue(sim);
            if (crowd != null && maxPeds <= 0) { crowd.GetType().GetProperty("DesiredCount", bf)?.SetValue(crowd, 0); ClearCollectionField(crowd, "_civilians", bf); }
        }
        private static Vector2 ComputeStaggeredLanePoint(Vector2 center, Vector2 fwd, Vector2 right, int idx, int count, List<WorldSimBuildingMeta> buildings)
        {
            int cols = Math.Max(2, (count + 1) / 2), row = idx & 1, col = idx >> 1;
            float t = cols > 1 ? col / (float)(cols - 1) : 0f, along = -5.5f + t * 7.5f + row * 0.85f;
            float across = (row == 0 ? -1.65f : 1.65f) + ((col & 1) == 0 ? -0.15f : 0.15f);
            var cand = center + fwd * along + right * across;
            return MinBuildingFootprintClearance(buildings, cand) >= 2.0f ? cand : center + fwd * along;
        }
        private void HandleQaUiScreen(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var screen = (ReadString(doc.RootElement, "screen") ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(screen)) { req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing screen\"}"); return; }
            if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"gameplay controller unavailable\"}"); return; }
            pt.RedPen?.Close(); _host.KeybindsPanel?.Close(); bool ok;
            if (screen == "build") { pt.TrySwitchUiScreen("hud"); if (!pt.IsBuildModeActive) pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true }); ok = pt.IsBuildModeActive; }
            else { if (pt.IsBuildModeActive) pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true }); ok = pt.TrySwitchUiScreen(screen == "close" ? "hud" : screen); }
            req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, screen, error = ok ? "" : "unknown screen" }));
        }
        private void ApplyCameraModeInternal(ZomberaCameraController cam, GodotCameraControlMode targetMode, Vector2 snapXZ, float? dist, float? pitch, float? yawDeg = null)
        {
            if (_host?.Subsystems?.GameplaySystem is GodotPlaytestController pt)
            { pt.TrySwitchUiScreen("hud"); if (targetMode == GodotCameraControlMode.FirstPerson) pt.HandleInput(new InputEventKey { Keycode = Key.Key1, Pressed = true }); for (var attempt = 0; attempt < 3 && cam.ControlMode != targetMode; attempt++) pt.HandleInput(new InputEventKey { Keycode = Key.V, Pressed = true }); }
            cam.SetControlMode(targetMode, snapXZ, dist, pitch, yawDeg);
            if (targetMode == GodotCameraControlMode.FirstPerson) cam.SetFirstPersonMouseCapture(false);
        }
        private object ResolveHouse78Landmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, int idx, Vector2 anchor, out Vector2 resolvedCam)
        {
            if (idx < 0 || buildings == null) { resolvedCam = new Vector2(anchor.X, anchor.Y - 11.0f); return new { x = R2(anchor.X), z = R2(anchor.Y), camX = R2(resolvedCam.X), camZ = R2(resolvedCam.Y), targetX = R2(anchor.X), targetZ = R2(anchor.Y), doorX = R2(anchor.X), doorZ = R2(anchor.Y - 4f), doorOutX = 0f, doorOutZ = -1f, doorYaw = 180f, yaw = 180f, building = 78, sightTreeClearM = 99f }; }
            var b = buildings[idx]; var origin = new Vector2(b.X, b.Z); var roadPt = FindNearestRoadPoint(scene, origin);
            var toRoad = (roadPt - origin).LengthSquared() > 1f ? (roadPt - origin).Normalized() : Vector2.Down;
            var best = PickClearHouseSightline(buildings, trees, poles, b, origin, toRoad); resolvedCam = best.Cam;
            var (doorXZ, doorOut) = ResolveBuildingFrontDoor(idx, b, best.Target, toRoad); var doorYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(doorOut.X, doorOut.Y)));
            return new { x = R2(b.X), z = R2(b.Z), camX = R2(best.Cam.X), camZ = R2(best.Cam.Y), targetX = R2(best.Target.X), targetZ = R2(best.Target.Y), doorX = R2(doorXZ.X), doorZ = R2(doorXZ.Y), doorOutX = R2(doorOut.X), doorOutZ = R2(doorOut.Y), doorYaw = R2(doorYaw), yaw = R2(best.Yaw), building = idx, sightTreeClearM = R2(best.SightClear) };
        }
        private (Vector2 DoorXZ, Vector2 OutXZ) ResolveBuildingFrontDoor(int idx, WorldSimBuildingMeta b, Vector2 fallbackTgt, Vector2 fallbackOut)
        {
            var ent = _host?.EnterableBuildings;
            if (ent != null)
            {
                EnterableBuildingProxy proxy = null;
                for (var i = 0; i < ent.ActiveProxies.Count; i++) if (ent.ActiveProxies[i].BuildingIndex == idx) { proxy = ent.ActiveProxies[i]; break; }
                if (proxy == null) { ent.RefreshProximity(new Vector3(b.X, 0f, b.Z)); for (var i = 0; i < ent.ActiveProxies.Count; i++) if (ent.ActiveProxies[i].BuildingIndex == idx) { proxy = ent.ActiveProxies[i]; break; } }
                if (proxy != null && proxy.Doors.Count > 0)
                { var d = proxy.Doors[0]; var loc = d.LocalPos; var locOut = MathF.Abs(loc.X) > MathF.Abs(loc.Z) ? new Vector3(MathF.Sign(loc.X), 0f, 0f) : new Vector3(0f, 0f, MathF.Sign(loc.Z) == 0f ? 1f : MathF.Sign(loc.Z)); var wOut3 = Basis.FromEuler(new Vector3(0f, proxy.YawRad, 0f)) * locOut; return (new Vector2(d.WorldPos.X, d.WorldPos.Z), new Vector2(wOut3.X, wOut3.Z).Normalized()); }
            }
            return (fallbackTgt, fallbackOut.LengthSquared() > 0.01f ? fallbackOut.Normalized() : Vector2.Down);
        }
        private static (Vector2 Cam, Vector2 Target, float Yaw, float SightClear) PickClearHouseSightline(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, WorldSimBuildingMeta b, Vector2 origin, Vector2 toRoad)
        {
            float halfSpan = MathF.Max(b.Width, b.Depth) * 0.42f, horiz = 11.0f * MathF.Cos(Mathf.DegToRad(15f));
            Vector2 bestCam = origin + toRoad * (halfSpan + horiz), bestTarget = origin + toRoad * halfSpan;
            float bestYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(toRoad.X, toRoad.Y))), bestSight = 0f, bestScore = float.MinValue;
            for (var step = 0; step < 24; step++)
            {
                var ang = step * (MathF.Tau / 24f); var dir = new Vector2(MathF.Sin(ang), MathF.Cos(ang)); var tgt = origin + dir * halfSpan; var cam = tgt + dir * horiz;
                if (MinBuildingFootprintClearance(buildings, cam) < 3.5f) continue;
                float camT = MinPointDist(trees, cam), sightT = MinSegmentPointDist(trees, cam, tgt);
                Vector2 ld = new(MathF.Sin(ang - 0.105f), MathF.Cos(ang - 0.105f)), rd = new(MathF.Sin(ang + 0.105f), MathF.Cos(ang + 0.105f));
                sightT = MathF.Min(sightT, MathF.Min(MinSegmentPointDist(trees, tgt + ld * horiz, tgt), MinSegmentPointDist(trees, tgt + rd * horiz, tgt)));
                var leftFrustEnd = cam - new Vector2(MathF.Sin(ang + 0.36f), MathF.Cos(ang + 0.36f)) * horiz;
                float poleT = MathF.Min(MinSegmentPointDist(poles, cam, tgt), MinSegmentPointDist(poles, cam, leftFrustEnd));
                var score = (sightT >= 4.0f && camT >= 5.5f ? 5000f : 0f) + dir.Dot(toRoad) * 750f + MathF.Min(sightT, 14f) * 140f + MathF.Min(camT, 14f) * 55f + MathF.Min(poleT, 10f) * 65f;
                if (score > bestScore) { bestScore = score; bestCam = cam; bestTarget = tgt; bestYaw = NormalizeYawDeg(Mathf.RadToDeg(ang)); bestSight = sightT; }
            }
            return (bestCam, bestTarget, bestYaw, bestSight);
        }
        private object ResolveFencedYardLandmark(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, int house78Idx, Vector2 house78Cam, Vector2 center)
        {
            if (house78Idx < 0 || buildings == null || house78Idx >= buildings.Count) return new { x = R2(house78Cam.X), z = R2(house78Cam.Y), camX = R2(house78Cam.X), camZ = R2(house78Cam.Y), yaw = 35f, targetX = R2(center.X), targetZ = R2(center.Y) };
            var b = buildings[house78Idx]; var yardPos = house78Cam; var yaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(yardPos.X - b.X, yardPos.Y - b.Z)));
            if (MinBuildingFootprintClearance(buildings, yardPos) < 5.5f || MinPointDist(trees, yardPos) < 5.0f) (yardPos, yaw) = ComputeClearFacadeCamera(buildings, trees, house78Idx, 11f, 5.5f, 5.0f);
            if (MinBuildingFootprintClearance(buildings, yardPos) < 5.5f) yardPos = FindOpenGroundPoint(buildings, trees, null, null, null, yardPos, 6.0f, 0f, 5.0f, 0f, 48f);
            return new { x = R2(yardPos.X), z = R2(yardPos.Y), camX = R2(yardPos.X), camZ = R2(yardPos.Y), yaw = R2(yaw), targetX = R2(b.X), targetZ = R2(b.Z) };
        }
        private struct VaultFenceBest { public bool Found; public float Score, FenceYaw, FaceYaw, CamYaw, TreeClear; public Vector2 Mid, App, Acr, Cam; }
        private object ResolveVaultFenceLandmark(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<(Vector2 A, Vector2 B, bool IsWood)> fences, Vector2 house78Pos, Vector2 fallback)
        {
            var best = new VaultFenceBest { Score = float.MinValue, Mid = fallback, App = fallback, Acr = fallback + new Vector2(0f, 3.2f), Cam = fallback + new Vector2(5f, -4f), CamYaw = 35f, TreeClear = 99f };
            for (var i = 0; i < fences.Count; i++) EvaluateVaultFenceSegment(buildings, trees, fences[i], house78Pos, ref best);
            return new { ok = best.Found, x = R2(best.Mid.X), z = R2(best.Mid.Y), approachX = R2(best.App.X), approachZ = R2(best.App.Y), acrossX = R2(best.Acr.X), acrossZ = R2(best.Acr.Y), fenceYaw = R2(best.FenceYaw), faceYaw = R2(best.FaceYaw), camX = R2(best.Cam.X), camZ = R2(best.Cam.Y), camYaw = R2(best.CamYaw), treeClearM = R2(best.TreeClear) };
        }
        private static void EvaluateVaultFenceSegment(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, (Vector2 A, Vector2 B, bool IsWood) segInfo, Vector2 house78Pos, ref VaultFenceBest best)
        {
            var seg = segInfo.B - segInfo.A; var len = seg.Length(); if (len < 2.6f) return;
            var m = (segInfo.A + segInfo.B) * 0.5f; var t = seg / len; var nBase = new Vector2(-t.Y, t.X); var treeM = MinPointDist(trees, m); if (treeM < 5.0f) return; var distH78 = m.DistanceTo(house78Pos);
            for (var side = -1; side <= 1; side += 2) { var n = nBase * side; var app = m - n * 1.6f; var acr = m + n * 1.6f; if (MinBuildingFootprintClearance(buildings, app) < 2.2f || MinBuildingFootprintClearance(buildings, acr) < 2.2f) continue; var minPairT = MathF.Min(treeM, MathF.Min(MinPointDist(trees, app), MinPointDist(trees, acr))); if (minPairT < 5.0f) continue; TryScoreVaultCamera(buildings, trees, segInfo.IsWood, len, distH78, m, t, n, app, acr, minPairT, 1, ref best); TryScoreVaultCamera(buildings, trees, segInfo.IsWood, len, distH78, m, t, n, app, acr, minPairT, -1, ref best); }
        }
        private static void TryScoreVaultCamera(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, bool isWood, float len, float distH78, Vector2 m, Vector2 t, Vector2 n, Vector2 app, Vector2 acr, float minPairT, int ts, ref VaultFenceBest best)
        {
            var camPos = m + (t * (0.80f * ts) - n * 0.60f) * 6.8f; if (MinBuildingFootprintClearance(buildings, camPos) < 3.5f) return;
            float treeCam = MinPointDist(trees, camPos), sightT = MathF.Min(MinSegmentPointDist(trees, camPos, app), MinSegmentPointDist(trees, camPos, acr)); if (treeCam < 5.2f || sightT < 3.5f) return;
            var minT = MathF.Min(minPairT, MathF.Min(treeCam, sightT)); var score = (isWood ? 800f : 200f) + MathF.Min(minT, 18f) * 45f + MathF.Min(len, 10f) * 18f - distH78 * 2.4f; if (score <= best.Score) return;
            best.Found = true; best.Score = score; best.Mid = m; best.App = app; best.Acr = acr; best.Cam = camPos; best.TreeClear = minT;
            best.FenceYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(t.X, t.Y))); best.FaceYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(n.X, n.Y))); best.CamYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(camPos.X - m.X, camPos.Y - m.Y)));
        }
        private object ResolveHillsideFenceLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<(Vector2 A, Vector2 B, bool IsWood)> fences, Vector2 house78Pos, Vector2 fallback)
        {
            var bestPos = fallback; var bestYaw = 42f; var bestScore = float.MinValue;
            for (var i = 0; i < fences.Count; i++)
            {
                var (a, b, isWood) = fences[i]; var seg = b - a; if (seg.Length() < 3.0f) continue; var m = (a + b) * 0.5f; var t = seg.Normalized(); var n = new Vector2(-t.Y, t.X);
                for (var side = -1; side <= 1; side += 2) { var cam = m + n * (11.0f * side); if (MinBuildingFootprintClearance(buildings, cam) < 4.5f) continue; float tc = MinPointDist(trees, cam), sight = MinSegmentPointDist(trees, cam, m); if (tc < 5.2f || sight < 3.5f) continue; float midTree = MinPointDist(trees, m), roadBonus = IsNearAnyRoad(scene, m, 20f) && !IsNearAnyRoad(scene, m, 3.0f) ? 450f : 0f; var score = (isWood ? 420f : 150f) + roadBonus + (midTree >= 6f && midTree <= 22f ? 500f : 0f) + MathF.Min(tc, 14f) * 25f - m.DistanceTo(house78Pos) * 1.1f; if (score > bestScore) { bestScore = score; bestPos = m; bestYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(cam.X - m.X, cam.Y - m.Y))); } }
            }
            return new { x = R2(bestPos.X), z = R2(bestPos.Y), yaw = R2(bestYaw) };
        }
        private static object ResolveOpenWalkLandmark(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, Vector2 origin)
        {
            Vector2 bestEnd = origin + new Vector2(10f, 4f); float bestCamYaw = 38f, bestScore = float.MinValue;
            for (var s = 0; s < 12; s++) { var ang = s * (MathF.Tau / 12f); var dir = new Vector2(MathF.Sin(ang), MathF.Cos(ang)); var end = origin + dir * 14f; float bldC = MathF.Min(MinBuildingFootprintClearance(buildings, end), MinBuildingFootprintClearance(buildings, origin + dir * 7f)); if (bldC < 4.5f) continue; var camDir = (-dir * 0.85f + new Vector2(-dir.Y, dir.X) * 0.52f).Normalized(); Vector2 camPos = end + camDir * 7.5f, rtsCam = origin + camDir * 16f; float runT = MinSegmentPointDist(trees, origin, end), camT = MathF.Min(MinPointDist(trees, camPos), MinSegmentPointDist(trees, camPos, end)), rtsT = MathF.Min(MinPointDist(trees, rtsCam), MinSegmentPointDist(trees, rtsCam, origin)); var score = MathF.Min(runT, 16f) * 85f + MathF.Min(camT, 16f) * 100f + MathF.Min(rtsT, 16f) * 110f + MathF.Min(bldC, 12f) * 25f; if (score > bestScore) { bestScore = score; bestEnd = end; bestCamYaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(camDir.X, camDir.Y))); } }
            return new { x = R2(origin.X), z = R2(origin.Y), endX = R2(bestEnd.X), endZ = R2(bestEnd.Y), camYaw = R2(bestCamYaw) };
        }
        private object ResolveBoulevardLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 downtown, Vector2 center)
        {
            var ok = TryPickClearBoulevard(scene, buildings, downtown, 360f, 3, 6.0f, false, out var pos, out var dir, out var clearM, out var urban) || TryPickClearBoulevard(scene, buildings, downtown, 520f, 1, 6.0f, false, out pos, out dir, out clearM, out urban) || TryPickClearBoulevard(scene, buildings, center, -1f, 0, 6.0f, true, out pos, out dir, out clearM, out urban);
            if (!ok) { pos = FindNearestRoadPoint(scene, downtown); clearM = MinBuildingFootprintClearance(buildings, pos); if (clearM < 6.0f) { pos = FindOpenGroundPoint(buildings, null, null, null, scene?.Terrain, pos, 6.5f, 0f, 0f, 0f, 64f); clearM = MinBuildingFootprintClearance(buildings, pos); } dir = Vector2.Down; urban = CountNearbyUrbanBuildings(buildings, pos, 45f); }
            return new { x = R2(pos.X), z = R2(pos.Y), yaw = R2(NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-dir.X, -dir.Y)))), clearM = R2(clearM), urbanCount = urban };
        }
        private static bool TryPickClearBoulevard(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 anchor, float radiusM, int minUrban, float minClearM, bool allowService, out Vector2 bestPos, out Vector2 bestDir, out float bestClear, out int bestUrban)
        {
            bestPos = anchor; bestDir = Vector2.Down; bestClear = 0f; bestUrban = 0;
            var roads = radiusM > 0f ? scene?.QueryPolylinesNear(anchor.X, anchor.Y, radiusM) : scene?.Polylines; if (roads == null || roads.Count == 0) return false;
            var bestScore = float.MinValue; var found = false;
            for (var i = 0; i < roads.Count; i++)
            {
                var r = roads[i]; if (r?.pointsXZ == null || r.pointsXZ.Count < 2 || (!allowService && r.isServiceLane)) continue; var pts = r.pointsXZ;
                for (var k = 0; k < pts.Count - 1; k++)
                {
                    var a = new Vector2(pts[k].x, pts[k].y); var b = new Vector2(pts[k + 1].x, pts[k + 1].y); var seg = b - a; if (seg.LengthSquared() < 4.0f) continue;
                    var mid = (a + b) * 0.5f; var distDt = mid.DistanceTo(anchor); if (radiusM > 0f && distDt > radiusM) continue;
                    var clearMid = MinBuildingFootprintClearance(buildings, mid); if (clearMid < minClearM) continue;
                    var urban = CountNearbyUrbanBuildings(buildings, mid, 45f); if (urban < minUrban) continue;
                    int k0 = Math.Max(0, k - 2), k1 = Math.Min(pts.Count - 1, k + 2); var span = new Vector2(pts[k1].x - pts[k0].x, pts[k1].y - pts[k0].y); var dir = span.LengthSquared() > 1f ? span.Normalized() : seg.Normalized();
                    float cBack = MinBuildingFootprintClearance(buildings, mid - dir * 14f), cFwd = MinBuildingFootprintClearance(buildings, mid + dir * 14f);
                    var minC = MathF.Min(clearMid, MathF.Min(cBack, cFwd)); if (minC < minClearM) continue; if (cFwd > cBack) dir = -dir;
                    var score = urban * 120f + r.widthMeters * 40f + MathF.Min(minC, 18f) * 35f - distDt * 1.2f - (r.isServiceLane ? 500f : 0f);
                    if (score > bestScore) { found = true; bestScore = score; bestPos = mid; bestDir = dir; bestClear = minC; bestUrban = urban; }
                }
            }
            return found;
        }
        private object ResolveBuildSpotLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, Vector2 house78Cam, Vector2 fallback, out Vector2 resolvedSpot)
        { resolvedSpot = FindOpenGroundPoint(buildings, trees, poles, scene, scene?.Terrain, house78Cam.LengthSquared() > 1f ? house78Cam : fallback, 10.0f, 10.0f, 6.0f, 5.5f, 90f); return new { x = R2(resolvedSpot.X), z = R2(resolvedSpot.Y), yaw = 38f, treeClearM = R2(MinPointDist(trees, resolvedSpot)), poleClearM = R2(MinPointDist(poles, resolvedSpot)) }; }
        private object ResolveCommercialLandmark(List<WorldSimBuildingMeta> buildings, Vector2 downtown)
        { if (buildings == null || buildings.Count == 0) return new { x = R2(downtown.X), z = R2(downtown.Y), building = -1 }; var bestIdx = -1; var bestScore = float.MinValue; for (var i = 0; i < buildings.Count; i++) { var b = buildings[i]; var d = new Vector2(b.X - downtown.X, b.Z - downtown.Y).Length(); if (d > 520f) continue; var s = (IsCommercialUse(b.Use) ? 2000f : 0f) + MathF.Min(b.Width * b.Depth, 400f) - d * 1.4f; if (s > bestScore) { bestScore = s; bestIdx = i; } } var picked = bestIdx >= 0 ? buildings[bestIdx] : buildings[0]; return new { x = R2(picked.X), z = R2(picked.Z), building = bestIdx >= 0 ? bestIdx : 0 }; }
        private object ResolveShorelineLandmark(WorldTerrainSampler terrain, Vector2 center)
        {
            if (terrain == null) return new { x = R2(center.X), z = R2(center.Y), yaw = 180f };
            var bestPos = center; var bestSeaDir = Vector2.Down; var bestScore = float.MinValue;
            for (var step = 0; step < 36; step++)
            {
                var ang = step * (MathF.Tau / 36f); Vector2 dir = new(MathF.Cos(ang), MathF.Sin(ang)), left = new(dir.Y, -dir.X);
                for (var dist = 120f; dist <= 1800f; dist += 65f)
                {
                    var p = center + dir * dist; var y = terrain.Sample(p.X, p.Y); if (y < 3.0f || y > 11.0f || terrain.Sample(p.X + dir.X * 65f, p.Y + dir.Y * 65f) > 0.2f) continue;
                    var viewDir = (dir * 0.866f + left * 0.50f).Normalized(); var vLeft = new Vector2(viewDir.Y, -viewDir.X); var wt = p + viewDir * 16f;
                    float yBluffLeft = terrain.Sample(wt.X + vLeft.X * 16f, wt.Y + vLeft.Y * 16f), yOceanAhead = terrain.Sample(wt.X + viewDir.X * 36f, wt.Y + viewDir.Y * 36f), yOceanRight = terrain.Sample(wt.X - vLeft.X * 18f, wt.Y - vLeft.Y * 18f);
                    var score = (yBluffLeft >= 2.2f && yOceanAhead < 0.2f && yOceanRight < 0.3f ? 2200f : (yOceanAhead < 0.2f ? 900f : 0f)) + 2000f - dist - MathF.Abs(y - 6.2f) * 25f;
                    if (score > bestScore) { bestScore = score; bestPos = wt; bestSeaDir = viewDir; }
                    break;
                }
            }
            return new { x = R2(bestPos.X), z = R2(bestPos.Y), yaw = R2(NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-bestSeaDir.X, -bestSeaDir.Y)))) };
        }
        private static void CollectNearbyTreesAndPoles(Node host, string sceneJsonPath, Vector2 center, float radiusM, out List<Vector2> trees, out List<Vector2> poles)
        { trees = new List<Vector2>(512); poles = new List<Vector2>(256); var r2 = radiusM * radiusM; var walkRoot = host?.GetTree()?.Root ?? host; if (walkRoot != null) WalkTreeAndPoleMultiMeshes(walkRoot, center, r2, trees, poles); var pDir = string.IsNullOrWhiteSpace(sceneJsonPath) ? "" : Path.Combine(Path.GetDirectoryName(sceneJsonPath) ?? "", "placements"); if (Directory.Exists(pDir)) { LoadPlacementItemsNear(pDir, TreePlacementPats, center, r2, trees); LoadPlacementItemsNear(pDir, PolePlacementPats, center, r2, poles); } }
        private static void WalkTreeAndPoleMultiMeshes(Node node, Vector2 center, float r2, List<Vector2> trees, List<Vector2> poles)
        { if (node is MultiMeshInstance3D mmi && mmi.Multimesh != null) { var n = mmi.Name.ToString(); var dest = MatchesAnyToken(n, TreeTokens) ? trees : (MatchesAnyToken(n, PoleTokens) ? poles : null); if (dest != null) AppendMultiMeshOrigins(mmi, center, r2, dest); } for (var i = 0; i < node.GetChildCount(); i++) WalkTreeAndPoleMultiMeshes(node.GetChild(i), center, r2, trees, poles); }
        private static void AppendMultiMeshOrigins(MultiMeshInstance3D mmi, Vector2 center, float r2, List<Vector2> dest)
        { var mm = mmi.Multimesh; var count = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount; if (count <= 0) return; var gt = mmi.GlobalTransform; var buf = mm.Buffer; var useBuf = buf != null && buf.Length >= count * 12; for (var i = 0; i < count; i++) { var wp = gt * (useBuf ? new Vector3(buf[i * 12 + 3], buf[i * 12 + 7], buf[i * 12 + 11]) : mm.GetInstanceTransform(i).Origin); float dx = wp.X - center.X, dz = wp.Z - center.Y; if (dx * dx + dz * dz <= r2) dest.Add(new Vector2(wp.X, wp.Z)); } }
        private static void LoadPlacementItemsNear(string pDir, string[] patterns, Vector2 center, float r2, List<Vector2> dest)
        { foreach (var pat in patterns) foreach (var fp in Directory.GetFiles(pDir, pat)) try { using var doc = JsonDocument.Parse(File.ReadAllBytes(fp)); if (!doc.RootElement.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array) continue; foreach (var e in arr.EnumerateArray()) { if (!e.TryGetProperty("x", out var xe) || !e.TryGetProperty("z", out var ze)) continue; float x = xe.GetSingle(), z = ze.GetSingle(), dx = x - center.X, dz = z - center.Y; if (dx * dx + dz * dz <= r2) dest.Add(new Vector2(x, z)); } } catch { } }
        private static bool MatchesAnyToken(string name, string[] tokens) { if (string.IsNullOrEmpty(name)) return false; for (var i = 0; i < tokens.Length; i++) if (name.Contains(tokens[i], StringComparison.OrdinalIgnoreCase)) return true; return false; }
        private static List<(Vector2 A, Vector2 B, bool IsWood)> LoadNearbyWoodenFences(string sceneJsonPath, Vector2 center, float radiusM)
        {
            var list = new List<(Vector2, Vector2, bool)>(256); var fp = string.IsNullOrWhiteSpace(sceneJsonPath) ? "" : Path.Combine(Path.GetDirectoryName(sceneJsonPath) ?? "", "placements", "placements-fences.json");
            if (!File.Exists(fp)) return list; var r2 = radiusM * radiusM;
            try { using var doc = JsonDocument.Parse(File.ReadAllBytes(fp)); if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return list; foreach (var line in lines.EnumerateArray()) { if (!line.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue; var pf = line.TryGetProperty("prefab", out var pEl) && pEl.ValueKind == JsonValueKind.String ? (pEl.GetString() ?? "") : ""; var isWood = !pf.Contains("chain", StringComparison.OrdinalIgnoreCase) && !pf.Contains("metal", StringComparison.OrdinalIgnoreCase); bool hasPrev = false; Vector2 prev = Vector2.Zero; foreach (var pt in pts.EnumerateArray()) { if (pt.GetArrayLength() < 3) continue; var cur = new Vector2(pt[0].GetSingle(), pt[2].GetSingle()); if (hasPrev && (((prev + cur) * 0.5f) - center).LengthSquared() <= r2 && (cur - prev).LengthSquared() >= 2.25f) list.Add((prev, cur, isWood)); prev = cur; hasPrev = true; } } } catch { }
            return list;
        }
        private static float MinPointDist(List<Vector2> pts, Vector2 q) { if (pts == null || pts.Count == 0) return 99f; var best2 = 9801f; for (var i = 0; i < pts.Count; i++) { var d2 = (pts[i] - q).LengthSquared(); if (d2 < best2) best2 = d2; } return MathF.Sqrt(best2); }
        private static float MinSegmentPointDist(List<Vector2> pts, Vector2 a, Vector2 b) { if (pts == null || pts.Count == 0) return 99f; var best2 = 9801f; for (var i = 0; i < pts.Count; i++) { var d2 = (ClosestPointOnSeg(a.X, a.Y, b.X, b.Y, pts[i].X, pts[i].Y) - pts[i]).LengthSquared(); if (d2 < best2) best2 = d2; } return MathF.Sqrt(best2); }
        private static int FindPreferredHouseIndex(List<WorldSimBuildingMeta> buildings, Vector2 anchor, int preferIndex, Vector2 fallbackCenter) { if (buildings == null || buildings.Count == 0) return -1; if (preferIndex >= 0 && preferIndex < buildings.Count && IsResidentialUse(buildings[preferIndex].Use) && new Vector2(buildings[preferIndex].X - anchor.X, buildings[preferIndex].Z - anchor.Y).LengthSquared() <= 8100f) return preferIndex; var bestIdx = FindNearestHouseTo(buildings, anchor, 180f); return bestIdx >= 0 ? bestIdx : Math.Max(0, FindNearestHouseTo(buildings, fallbackCenter, 900f)); }
        private static int FindNearestHouseTo(List<WorldSimBuildingMeta> buildings, Vector2 pos, float maxDistM) { var bestIdx = -1; var bestD2 = maxDistM * maxDistM; for (var i = 0; i < buildings.Count; i++) { if (!IsResidentialUse(buildings[i].Use)) continue; float dx = buildings[i].X - pos.X, dz = buildings[i].Z - pos.Y, d2 = dx * dx + dz * dz; if (d2 < bestD2) { bestD2 = d2; bestIdx = i; } } return bestIdx; }
        private static (Vector2 camPos, float yawDeg) ComputeClearFacadeCamera(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, int idx, float standoff, float minClearM, float minTreeM) { if (TryFindFacadeCam(buildings, trees, idx, standoff, minClearM, minTreeM, out var hit) || TryFindFacadeCam(buildings, trees, idx, standoff, minClearM, 0f, out hit)) return hit; var b = buildings[idx]; var fb3 = Basis.FromEuler(new Vector3(0f, b.YawRad, 0f)) * Vector3.Forward; var fb2 = new Vector2(fb3.X, fb3.Z).Normalized(); return (new Vector2(b.X, b.Z) + fb2 * (b.Depth * 0.5f + standoff), NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(fb2.X, fb2.Y)))); }
        private static bool TryFindFacadeCam(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, int idx, float standoff, float minClearM, float minTreeM, out (Vector2, float) result) { result = default; var b = buildings[idx]; var origin = new Vector2(b.X, b.Z); var rot = Basis.FromEuler(new Vector3(0f, b.YawRad, 0f)); Vector3[] dirs = { Vector3.Forward, Vector3.Right, Vector3.Back, Vector3.Left }; float[] spans = { b.Depth * 0.5f, b.Width * 0.5f, b.Depth * 0.5f, b.Width * 0.5f }; float[] dists = { standoff, standoff + 2.5f, standoff - 1.5f, 15f }; for (var d = 0; d < dirs.Length; d++) { var w3 = rot * dirs[d]; var dir2 = new Vector2(w3.X, w3.Z).Normalized(); for (var s = 0; s < dists.Length; s++) { var cand = origin + dir2 * (spans[d] + dists[s]); if (MinBuildingFootprintClearance(buildings, cand) < minClearM || (minTreeM > 0f && MinPointDist(trees, cand) < minTreeM)) continue; result = (cand, NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(dir2.X, dir2.Y)))); return true; } } return false; }
        private static Vector2 FindOpenGroundPoint(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, LoadedWorldSimScene scene, WorldTerrainSampler terrain, Vector2 origin, float minBldM, float minRoadM, float minTreeM, float minPoleM, float maxR) { if (TrySearchOpenGround(buildings, trees, poles, scene, terrain, origin, minBldM, minRoadM, minTreeM, minPoleM, maxR, out var pt)) return pt; if ((minTreeM > 0f || minPoleM > 0f) && TrySearchOpenGround(buildings, trees, poles, scene, terrain, origin, minBldM, minRoadM, minTreeM * 0.6f, 0f, maxR, out pt)) return pt; return TrySearchOpenGround(buildings, trees, poles, scene, terrain, origin, minBldM, minRoadM, 0f, 0f, maxR, out pt) ? pt : origin + new Vector2(14f, 10f); }
        private static bool TrySearchOpenGround(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, LoadedWorldSimScene scene, WorldTerrainSampler terrain, Vector2 origin, float minBldM, float minRoadM, float minTreeM, float minPoleM, float maxR, out Vector2 found) { found = origin; for (var r = 12f; r <= maxR; r += 6f) for (var step = 0; step < 24; step++) { var pt = origin + new Vector2(MathF.Cos(step * (MathF.Tau / 24f)) * r, MathF.Sin(step * (MathF.Tau / 24f)) * r); if (IsValidOpenGround(buildings, trees, poles, scene, terrain, pt, minBldM, minRoadM, minTreeM, minPoleM)) { found = pt; return true; } } return false; }
        private static bool IsValidOpenGround(List<WorldSimBuildingMeta> buildings, List<Vector2> trees, List<Vector2> poles, LoadedWorldSimScene scene, WorldTerrainSampler terrain, Vector2 pt, float minBldM, float minRoadM, float minTreeM, float minPoleM) { if (MinBuildingFootprintClearance(buildings, pt) < minBldM || (minTreeM > 0f && MinPointDist(trees, pt) < minTreeM) || (minPoleM > 0f && MinPointDist(poles, pt) < minPoleM) || (minRoadM > 0f && IsNearAnyRoad(scene, pt, minRoadM))) return false; if (terrain == null) return true; var y = terrain.Sample(pt.X, pt.Y); return y >= 2.5f && MathF.Max(MathF.Abs(terrain.Sample(pt.X + 4f, pt.Y) - y), MathF.Abs(terrain.Sample(pt.X, pt.Y + 4f) - y)) * 0.25f <= 0.18f; }
        private static bool IsNearAnyRoad(LoadedWorldSimScene scene, Vector2 pt, float minDistM) { var roads = scene?.QueryPolylinesNear(pt.X, pt.Y, minDistM + 32f); if (roads == null || roads.Count == 0) return false; var r2 = minDistM * minDistM; for (var i = 0; i < roads.Count; i++) { var pts = roads[i]?.pointsXZ; if (pts == null || pts.Count < 2) continue; for (var k = 0; k < pts.Count - 1; k++) if ((ClosestPointOnSeg(pts[k].x, pts[k].y, pts[k + 1].x, pts[k + 1].y, pt.X, pt.Y) - pt).LengthSquared() < r2) return true; } return false; }
        private static float MinBuildingFootprintClearance(List<WorldSimBuildingMeta> buildings, Vector2 pt) { if (buildings == null || buildings.Count == 0) return 99f; var minDist = 99f; for (var i = 0; i < buildings.Count; i++) { var b = buildings[i]; float dx = pt.X - b.X, dz = pt.Y - b.Z; if (dx * dx + dz * dz > 4096f) continue; var loc = Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)) * new Vector3(dx, 0f, dz); float ox = MathF.Max(0f, MathF.Abs(loc.X) - b.Width * 0.5f), oz = MathF.Max(0f, MathF.Abs(loc.Z) - b.Depth * 0.5f); var d = (ox == 0f && oz == 0f) ? -1f : MathF.Sqrt(ox * ox + oz * oz); if (d < minDist) minDist = d; } return minDist; }
        private static int CountNearbyUrbanBuildings(List<WorldSimBuildingMeta> buildings, Vector2 pt, float radiusM) { if (buildings == null) return 0; var count = 0; var r2 = radiusM * radiusM; for (var i = 0; i < buildings.Count; i++) { float dx = buildings[i].X - pt.X, dz = buildings[i].Z - pt.Y; if (dx * dx + dz * dz <= r2) count += IsCommercialUse(buildings[i].Use) ? 2 : 1; } return count; }
        private Vector2 ResolvePlayerAnchorXZ() { var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot; return (pr != null && GodotObject.IsInstanceValid(pr)) ? new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z) : (_host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero); }
        private static bool TryParseCameraMode(string raw, out GodotCameraControlMode mode) { if (raw is "3rd" or "third" or "directthirdperson") { mode = GodotCameraControlMode.DirectThirdPerson; return true; } if (raw is "1st" or "first" or "firstperson") { mode = GodotCameraControlMode.FirstPerson; return true; } if (raw is "rts" or "tactical" or "rtstactical") { mode = GodotCameraControlMode.RtsTactical; return true; } mode = GodotCameraControlMode.RtsTactical; return false; }
        private static string FormatCameraModeShort(GodotCameraControlMode mode) => mode == GodotCameraControlMode.DirectThirdPerson ? "3rd" : (mode == GodotCameraControlMode.FirstPerson ? "1st" : "rts");
        private static bool IsResidentialUse(string use) => string.IsNullOrEmpty(use) || use.Contains("house", StringComparison.OrdinalIgnoreCase) || use.Contains("resid", StringComparison.OrdinalIgnoreCase) || use.Contains("home", StringComparison.OrdinalIgnoreCase);
        private static bool IsCommercialUse(string use) => !string.IsNullOrEmpty(use) && (use.Contains("commerc", StringComparison.OrdinalIgnoreCase) || use.Contains("retail", StringComparison.OrdinalIgnoreCase) || use.Contains("shop", StringComparison.OrdinalIgnoreCase) || use.Contains("clinic", StringComparison.OrdinalIgnoreCase) || use.Contains("market", StringComparison.OrdinalIgnoreCase));
        private static float NormalizeYawDeg(float deg) { var m = deg % 360f; return m < 0f ? m + 360f : m; }
        private static float R2(float v) => MathF.Round(v, 2);
    }
}
