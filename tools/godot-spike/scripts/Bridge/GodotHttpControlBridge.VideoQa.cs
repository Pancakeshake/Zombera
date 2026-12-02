// GodotHttpControlBridge.VideoQa.cs — Wave 1 Lane AF-1 Video QA & Autonomous Flow HTTP routes:
// POST /qa/record_clip, GET /qa/record_status, GET /qa/landmarks, POST /qa/camera-mode, POST /qa/ui-screen.
// Shared contract with Run-GodotVideoQaSweep.ps1 (AF-2); zero GPU locks, zero edits to QaShots.cs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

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
            return false;
        }

        private void HandleQaRecordClip(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"started\":false,\"error\":\"clip recorder unavailable\"}"); return; }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var durationSec = Math.Clamp(ReadFloat(root, "durationSec", 3.0f), 0.5f, 30.0f);
            var outDir = ReadString(root, "outDir");
            var probeId = ReadString(root, "probeId");

            var started = rec.StartRecording(durationSec, outDir, probeId, silentQaMode: true);
            var resolvedOut = !string.IsNullOrWhiteSpace(outDir) ? outDir : GodotRedPenExporter.DefaultInboxDir;
            req.CompleteJson(started ? 200 : 409, JsonSerializer.Serialize(new
            {
                ok = started, started, durationSec = MathF.Round(durationSec, 2), outDir = resolvedOut,
                error = started ? "" : "recorder busy"
            }));
        }

        private void HandleQaRecordStatus(PendingRequest req)
        {
            var rec = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen?.ClipRecorder;
            if (rec == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"clip recorder unavailable\"}"); return; }

            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                recording = rec.IsRecording,
                encoding = rec.IsEncoding,
                done = rec.IsDone,
                clipPath = rec.LastClipPath,
                contactSheetPath = rec.LastContactSheetPath,
                telemetryPath = rec.LastTelemetryPath,
                lastError = rec.LastError
            }));
        }

        private void HandleQaLandmarks(PendingRequest req)
        {
            var scene = _host?.WorldScene;
            var buildings = scene?.Buildings;
            var center = _host?.CityCenter ?? Vector2.Zero;

            var house78 = ResolveHouse78Landmark(buildings, center);
            var fencedYard = ResolveFencedYardLandmark(buildings, center);
            var boulevard = ResolveBoulevardLandmark(scene, buildings, center);
            var commercial = ResolveCommercialLandmark(buildings, center);
            var shoreline = ResolveShorelineLandmark(scene?.Terrain, center);

            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, house78, fencedYard, boulevard, commercial, shoreline
            }));
        }

        private void HandleQaCameraMode(PendingRequest req)
        {
            var cam = _host?.CameraController;
            if (cam == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"camera controller unavailable\"}"); return; }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var rawMode = (ReadString(doc.RootElement, "mode") ?? "").Trim().ToLowerInvariant();
            if (!TryParseCameraMode(rawMode, out var targetMode))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "unknown camera mode (use 3rd|1st|rts)", mode = rawMode }));
                return;
            }

            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (pt != null)
            {
                pt.TrySwitchUiScreen("hud");
                if (targetMode == GodotCameraControlMode.FirstPerson)
                    pt.HandleInput(new InputEventKey { Keycode = Key.Key1, Pressed = true });
                for (var attempt = 0; attempt < 3 && cam.ControlMode != targetMode; attempt++)
                    pt.HandleInput(new InputEventKey { Keycode = Key.V, Pressed = true });
            }

            if (cam.ControlMode != targetMode)
                cam.SetControlMode(targetMode, ResolvePlayerAnchorXZ());
            if (targetMode == GodotCameraControlMode.FirstPerson)
                cam.SetFirstPersonMouseCapture(false);

            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                mode = FormatCameraModeShort(cam.ControlMode),
                controlMode = cam.ControlMode.ToString()
            }));
        }

        private void HandleQaUiScreen(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var screen = (ReadString(doc.RootElement, "screen") ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(screen))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing screen\"}");
                return;
            }
            if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"gameplay controller unavailable\"}");
                return;
            }

            pt.RedPen?.Close();
            _host.KeybindsPanel?.Close();

            bool ok;
            if (screen == "build")
            {
                pt.TrySwitchUiScreen("hud");
                if (!pt.IsBuildModeActive)
                    pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true });
                ok = pt.IsBuildModeActive;
            }
            else if (screen is "hud" or "close")
            {
                if (pt.IsBuildModeActive)
                    pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true });
                ok = pt.TrySwitchUiScreen("hud");
            }
            else
            {
                if (pt.IsBuildModeActive)
                    pt.HandleInput(new InputEventKey { Keycode = Key.B, Pressed = true });
                ok = pt.TrySwitchUiScreen(screen);
            }

            req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, screen, error = ok ? "" : "unknown screen" }));
        }

        private object ResolveHouse78Landmark(List<WorldSimBuildingMeta> buildings, Vector2 center)
        {
            var anchor = new Vector2(10088.76f, 667.99f);
            var idx = FindPreferredHouseIndex(buildings, anchor, preferIndex: 78, fallbackCenter: center);
            if (idx < 0 || buildings == null)
                return new { x = R2(anchor.X), z = R2(anchor.Y), camX = R2(anchor.X), camZ = R2(anchor.Y - 12f), yaw = 180f, building = 78 };

            var b = buildings[idx];
            var (camPos, yaw) = ComputeClearFacadeCamera(buildings, idx, standoffFromFacadeM: 12f);
            return new { x = R2(b.X), z = R2(b.Z), camX = R2(camPos.X), camZ = R2(camPos.Y), yaw = R2(yaw), building = idx };
        }

        private object ResolveFencedYardLandmark(List<WorldSimBuildingMeta> buildings, Vector2 center)
        {
            var anchor = new Vector2(10115f, 639f);
            var idx = FindPreferredHouseIndex(buildings, anchor, preferIndex: -1, fallbackCenter: center);
            if (idx < 0 || buildings == null)
                return new { x = R2(anchor.X), z = R2(anchor.Y), yaw = 35f };

            var b = buildings[idx];
            var (_, yaw) = ComputeClearFacadeCamera(buildings, idx, standoffFromFacadeM: 11f);
            return new { x = R2(b.X), z = R2(b.Z), yaw = R2(yaw) };
        }

        private object ResolveBoulevardLandmark(LoadedWorldSimScene scene, List<WorldSimBuildingMeta> buildings, Vector2 center)
        {
            var roads = scene?.QueryPolylinesNear(center.X, center.Y, 320f);
            if (roads == null || roads.Count == 0) roads = scene?.Polylines;
            if (roads == null || roads.Count == 0)
                return new { x = R2(center.X), z = R2(center.Y), yaw = 0f };

            var bestPos = center;
            var bestDir = Vector2.Down;
            var bestScore = -1f;

            for (var i = 0; i < roads.Count; i++)
            {
                var r = roads[i];
                if (r?.pointsXZ == null || r.pointsXZ.Count < 2 || r.isServiceLane) continue;
                for (var k = 0; k < r.pointsXZ.Count - 1; k++)
                {
                    var a = new Vector2(r.pointsXZ[k].x, r.pointsXZ[k].y);
                    var b = new Vector2(r.pointsXZ[k + 1].x, r.pointsXZ[k + 1].y);
                    var seg = b - a;
                    var len = seg.Length();
                    if (len < 14f) continue;
                    var mid = (a + b) * 0.5f;
                    var dir = seg / len;
                    var distFromCenter = mid.DistanceTo(center);
                    if (distFromCenter > 360f) continue;

                    var camProbe = mid - dir * 18f;
                    var clear = !IsInsideAnyBuilding(buildings, camProbe, marginM: 2.5f);
                    var score = (clear ? 1000f : 0f) + r.widthMeters * 18f + MathF.Min(len, 60f) - distFromCenter * 0.35f;
                    if (score > bestScore) { bestScore = score; bestPos = mid; bestDir = dir; }
                }
            }

            var yaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-bestDir.X, -bestDir.Y)));
            return new { x = R2(bestPos.X), z = R2(bestPos.Y), yaw = R2(yaw) };
        }

        private object ResolveCommercialLandmark(List<WorldSimBuildingMeta> buildings, Vector2 center)
        {
            if (buildings == null || buildings.Count == 0)
                return new { x = R2(center.X), z = R2(center.Y), building = -1 };

            var bestIdx = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var d = new Vector2(b.X - center.X, b.Z - center.Y).Length();
                if (d > 520f) continue;
                var isComm = IsCommercialUse(b.Use);
                var score = (isComm ? 2000f : 0f) + MathF.Min(b.Width * b.Depth, 400f) - d * 1.4f;
                if (score > bestScore) { bestScore = score; bestIdx = i; }
            }

            var picked = bestIdx >= 0 ? buildings[bestIdx] : buildings[0];
            return new { x = R2(picked.X), z = R2(picked.Z), building = bestIdx >= 0 ? bestIdx : 0 };
        }

        private object ResolveShorelineLandmark(WorldTerrainSampler terrain, Vector2 center)
        {
            if (terrain == null)
                return new { x = R2(center.X), z = R2(center.Y), yaw = 180f };

            var bestPos = center;
            var bestSeaDir = Vector2.Down;
            var bestScore = float.MinValue;

            for (var step = 0; step < 36; step++)
            {
                var ang = step * (MathF.Tau / 36f);
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                for (var dist = 120f; dist <= 1800f; dist += 65f)
                {
                    var p = center + dir * dist;
                    var y = terrain.Sample(p.X, p.Y);
                    if (y < 3.0f || y > 14.0f) continue;
                    var seaY = terrain.Sample(p.X + dir.X * 80f, p.Y + dir.Y * 80f);
                    if (seaY > 0.5f) continue;
                    var score = 2000f - dist - MathF.Abs(y - 7.5f) * 25f;
                    if (score > bestScore) { bestScore = score; bestPos = p; bestSeaDir = dir; }
                    break;
                }
            }

            var yaw = NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(-bestSeaDir.X, -bestSeaDir.Y)));
            return new { x = R2(bestPos.X), z = R2(bestPos.Y), yaw = R2(yaw) };
        }

        private static int FindPreferredHouseIndex(
            List<WorldSimBuildingMeta> buildings, Vector2 anchor, int preferIndex, Vector2 fallbackCenter)
        {
            if (buildings == null || buildings.Count == 0) return -1;
            if (preferIndex >= 0 && preferIndex < buildings.Count && IsResidentialUse(buildings[preferIndex].Use))
            {
                var p = buildings[preferIndex];
                if (new Vector2(p.X - anchor.X, p.Z - anchor.Y).LengthSquared() <= 90f * 90f)
                    return preferIndex;
            }

            var bestIdx = FindNearestHouseTo(buildings, anchor, maxDistM: 180f);
            if (bestIdx >= 0) return bestIdx;
            bestIdx = FindNearestHouseTo(buildings, fallbackCenter, maxDistM: 900f);
            return bestIdx >= 0 ? bestIdx : 0;
        }

        private static int FindNearestHouseTo(List<WorldSimBuildingMeta> buildings, Vector2 pos, float maxDistM)
        {
            var bestIdx = -1;
            var bestD2 = maxDistM * maxDistM;
            for (var i = 0; i < buildings.Count; i++)
            {
                if (!IsResidentialUse(buildings[i].Use)) continue;
                var dx = buildings[i].X - pos.X; var dz = buildings[i].Z - pos.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            return bestIdx;
        }

        private static (Vector2 camPos, float yawDeg) ComputeClearFacadeCamera(
            List<WorldSimBuildingMeta> buildings, int idx, float standoffFromFacadeM)
        {
            var b = buildings[idx];
            var origin = new Vector2(b.X, b.Z);
            var rot = Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f));
            Vector3[] localDirs = { Vector3.Forward, Vector3.Back, Vector3.Right, Vector3.Left };
            float[] halfSpans = { b.Depth * 0.5f, b.Depth * 0.5f, b.Width * 0.5f, b.Width * 0.5f };
            float[] standoffs = { standoffFromFacadeM, standoffFromFacadeM - 2f, standoffFromFacadeM + 3f, 8f };

            for (var d = 0; d < localDirs.Length; d++)
            {
                var wDir3 = rot * localDirs[d];
                var dir2 = new Vector2(wDir3.X, wDir3.Z).Normalized();
                for (var s = 0; s < standoffs.Length; s++)
                {
                    var cand = origin + dir2 * (halfSpans[d] + standoffs[s]);
                    if (!IsInsideAnyBuilding(buildings, cand, marginM: 2.5f))
                        return (cand, NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(dir2.X, dir2.Y))));
                }
            }

            var fallbackDir3 = rot * Vector3.Forward;
            var fb2 = new Vector2(fallbackDir3.X, fallbackDir3.Z).Normalized();
            var fbCam = origin + fb2 * (b.Depth * 0.5f + standoffFromFacadeM);
            return (fbCam, NormalizeYawDeg(Mathf.RadToDeg(MathF.Atan2(fb2.X, fb2.Y))));
        }

        private static bool IsInsideAnyBuilding(List<WorldSimBuildingMeta> buildings, Vector2 pt, float marginM)
        {
            if (buildings == null) return false;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dx = pt.X - b.X; var dz = pt.Y - b.Z;
                var maxR = MathF.Max(b.Width, b.Depth) * 0.6f + marginM;
                if (dx * dx + dz * dz > maxR * maxR) continue;
                var inv = Basis.FromEuler(new Vector3(0f, b.YawRad, 0f));
                var local = inv * new Vector3(dx, 0f, dz);
                if (MathF.Abs(local.X) <= b.Width * 0.5f + marginM && MathF.Abs(local.Z) <= b.Depth * 0.5f + marginM)
                    return true;
            }
            return false;
        }

        private Vector2 ResolvePlayerAnchorXZ()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr))
                return new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z);
            return _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
        }

        private static bool TryParseCameraMode(string raw, out GodotCameraControlMode mode)
        {
            switch (raw)
            {
                case "3rd": case "third": case "directthirdperson":
                    mode = GodotCameraControlMode.DirectThirdPerson; return true;
                case "1st": case "first": case "firstperson":
                    mode = GodotCameraControlMode.FirstPerson; return true;
                case "rts": case "tactical": case "rtstactical":
                    mode = GodotCameraControlMode.RtsTactical; return true;
                default:
                    mode = GodotCameraControlMode.RtsTactical; return false;
            }
        }

        private static string FormatCameraModeShort(GodotCameraControlMode mode) => mode switch
        {
            GodotCameraControlMode.DirectThirdPerson => "3rd",
            GodotCameraControlMode.FirstPerson => "1st",
            _ => "rts"
        };

        private static bool IsResidentialUse(string use) =>
            string.IsNullOrEmpty(use)
            || use.Contains("house", StringComparison.OrdinalIgnoreCase)
            || use.Contains("resid", StringComparison.OrdinalIgnoreCase)
            || use.Contains("home", StringComparison.OrdinalIgnoreCase);

        private static bool IsCommercialUse(string use) =>
            !string.IsNullOrEmpty(use)
            && (use.Contains("commerc", StringComparison.OrdinalIgnoreCase)
                || use.Contains("retail", StringComparison.OrdinalIgnoreCase)
                || use.Contains("shop", StringComparison.OrdinalIgnoreCase)
                || use.Contains("clinic", StringComparison.OrdinalIgnoreCase)
                || use.Contains("market", StringComparison.OrdinalIgnoreCase));

        private static float NormalizeYawDeg(float deg) { var m = deg % 360f; return m < 0f ? m + 360f : m; }
        private static float R2(float v) => MathF.Round(v, 2);
    }
}
