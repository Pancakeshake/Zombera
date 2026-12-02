// GodotHttpControlBridge.Playtest.cs — Tier-1 PlaytestHost live HTTP verification endpoints
// (GET /playtest/state, POST /playtest/action, POST /playtest/probe) marshaled on Godot's
// main thread to exercise all linked UnityCore & SimCore subsystems live inside Godot.

using System;
using System.Text.Json;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private static readonly JsonSerializerOptions PlaytestJsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private bool TryHandlePlaytestRoute(PendingRequest req)
        {
            if (TryHandleVideoQaRoute(req))
                return true;
            if (req.Method == "GET" && req.Path == "/audio/status")
            {
                HandleAudioStatus(req);
                return true;
            }
            if (req.Path.StartsWith("/redpen/", StringComparison.Ordinal))
            {
                HandleRedPenRoute(req);
                return true;
            }
            if (!req.Path.StartsWith("/playtest/", StringComparison.Ordinal))
                return false;

            var simHost = _host?.SimHost;
            if (simHost == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"simHost unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/playtest/state")
            {
                HandlePlaytestState(req, simHost);
                return true;
            }
            if (req.Method == "GET" && req.Path == "/playtest/world-visuals")
            {
                HandlePlaytestWorldVisuals(req);
                return true;
            }
            if (req.Method == "POST" && req.Path == "/playtest/action")
            {
                HandlePlaytestAction(req, simHost);
                return true;
            }
            if (req.Method == "POST" && req.Path == "/playtest/probe")
            {
                HandlePlaytestProbe(req, simHost);
                return true;
            }
            if (req.Path == "/playtest/game-start" && (req.Method == "GET" || req.Method == "POST"))
            {
                HandlePlaytestGameStart(req);
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown playtest endpoint\"}");
            return true;
        }

        private void HandleRedPenRoute(PendingRequest req)
        {
            var rp = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.RedPen;
            if (rp == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"redPen unavailable\"}"); return; }
            if (req.Method == "POST" && req.Path == "/redpen/open")
            {
                rp.Open();
                req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, open = rp.IsOpen, f9Direct = rp.F9DirectMode }, PlaytestJsonOpts));
                return;
            }
            if (req.Method == "POST" && req.Path == "/redpen/close")
            {
                rp.Close();
                req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, open = rp.IsOpen }, PlaytestJsonOpts));
                return;
            }
            if (req.Method == "GET" && req.Path == "/redpen/status")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, open = rp.IsOpen, boxes = rp.BoxCount, lastSavedFolder = rp.LastSavedFolder, f9Direct = rp.F9DirectMode }, PlaytestJsonOpts));
                return;
            }
            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown redpen endpoint\"}");
        }

        private void HandlePlaytestGameStart(PendingRequest req)
        {
            if (req.Method == "GET")
            {
                var active = _host?.GameStartApplier?.ActiveGameStart;
                req.CompleteJson(200, JsonSerializer.Serialize(new { ok = active != null, gameStart = active }, PlaytestJsonOpts));
                return;
            }

            try
            {
                var cfg = new GodotNewWorldConfig();
                if (!string.IsNullOrWhiteSpace(req.Body))
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var r = doc.RootElement;
                    if (r.TryGetProperty("scenario", out var s)) cfg.ScenarioId = s.ValueKind == JsonValueKind.String ? s.GetString() : s.ToString();
                    if (r.TryGetProperty("wealth", out var w)) cfg.WealthTier = w.ValueKind == JsonValueKind.String ? w.GetString() : w.ToString();
                    if (r.TryGetProperty("location", out var l)) cfg.LivingLocation = l.ValueKind == JsonValueKind.String ? l.GetString() : l.ToString();
                }
                var applied = _host?.ApplyNewWorldGameStart(cfg);
                req.CompleteJson(applied != null ? 200 : 500, JsonSerializer.Serialize(new { ok = applied != null, gameStart = applied }, PlaytestJsonOpts));
            }
            catch (Exception ex)
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = ex.Message }, PlaytestJsonOpts));
            }
        }

        private static void HandlePlaytestState(PendingRequest req, GameSimWorldHost simHost)
        {
            var state = simHost.GetPlaytestState();
            req.CompleteJson(200, JsonSerializer.Serialize(state, PlaytestJsonOpts));
        }

        private void HandleAudioStatus(PendingRequest req)
        {
            var ctrl = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var audio = ctrl?.AudioBridge;
            if (audio == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"audioBridge unavailable\"}");
                return;
            }
            req.CompleteJson(200, JsonSerializer.Serialize(audio.BuildStatusDto(), PlaytestJsonOpts));
        }

        private void HandlePlaytestWorldVisuals(PendingRequest req)
        {
            var ctrl = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var wr = ctrl?.WorldRenderer;
            if (wr == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"worldRenderer unavailable\"}");
                return;
            }

            var realActors = _host?.Subsystems?.ActorSystem as GodotRealActorSystem;
            var profile = realActors?.ActiveAppearanceProfile;
            var rts = ctrl.RtsOverlay;
            var drv = ctrl.DriveController;
            var pRoot = realActors?.PlayerRoot;
            var pFrame = _host?.LastFrame?.Player;
            var px = pRoot != null ? pRoot.GlobalPosition.X : (pFrame?.X ?? 0f);
            var py = pRoot != null ? pRoot.GlobalPosition.Y : (pFrame?.Y ?? 0f);
            var pz = pRoot != null ? pRoot.GlobalPosition.Z : (pFrame?.Z ?? 0f);
            var pYaw = pRoot != null ? pRoot.Rotation.Y : (pFrame != null ? -pFrame.Yaw : 0f);
            var terrY = realActors?.WalkableSurface != null
                ? realActors.WalkableSurface.SampleGroundY(_host?.WorldScene?.Terrain, px, pz)
                : (_host?.WorldScene?.Terrain != null ? _host.WorldScene.Terrain.Sample(px, pz) : py);
            var dto = new
            {
                ok = true,
                playerX = Math.Round(px, 2),
                playerY = Math.Round(py, 3),
                playerZ = Math.Round(pz, 2),
                playerYaw = Math.Round(pYaw, 3),
                terrainY = Math.Round(terrY, 3),
                equippedWeaponKey = realActors?.ActiveEquippedWeaponKey ?? "",
                cameraMode = _host?.CameraController?.ControlMode.ToString() ?? "RtsTactical",
                pieces = wr.RenderedPieceCount,
                powerNodes = wr.RenderedPowerNodeCount,
                powerLines = wr.RenderedPowerLineCount,
                farmPlots = wr.RenderedFarmPlotCount,
                fires = wr.RenderedFireCount,
                litFires = wr.RenderedLitFireCount,
                containerOpen = wr.IsLootContainerOpen,
                containerLootCount = wr.RenderedContainerLootCount,
                surfaceSamplerTriangles = wr.SurfaceSamplerTriangles,
                rtsMarkerActive = rts?.MarkerActive ?? false,
                rtsTargetX = rts != null ? Math.Round(rts.ActiveTargetXZ.X, 2) : 0.0,
                rtsTargetZ = rts != null ? Math.Round(rts.ActiveTargetXZ.Y, 2) : 0.0,
                activeProfileName = profile?.Name ?? "",
                activeProfileGender = profile?.Gender ?? "",
                attachedPlayerGarments = realActors?.AttachedPlayerGarmentCount ?? 0,
                driveActive = drv?.IsActive ?? false,
                driveSpeedKmh = drv != null ? Math.Round(drv.SpeedKmh, 1) : 0.0,
                driveHeadlightsOn = drv?.HeadlightsOn ?? false,
                drivePosX = drv != null ? Math.Round(drv.Position.X, 2) : 0.0,
                drivePosZ = drv != null ? Math.Round(drv.Position.Z, 2) : 0.0,
                activeCombatPopups = ctrl.CombatFeedback?.ActivePopupCount ?? 0,
                totalCombatPopups = ctrl.CombatFeedback?.TotalPopupsSpawned ?? 0,
                squadRingsVisible = ctrl.SquadVisuals?.VisibleRingCount ?? 0,
                formationPreviewActive = ctrl.SquadVisuals?.FormationPreviewActive ?? false,
                activeFormation = ctrl.SquadVisuals?.ActiveFormation ?? "",
                squadBarsVisible = ctrl.UnitBars?.ActiveSquadBarCount ?? 0,
                enemyBarsVisible = ctrl.UnitBars?.ActiveEnemyBarCount ?? 0,
                actionBarActive = ctrl.UnitBars?.ActionBarActive ?? false,
                showUnitBars = ctrl.UnitBars?.ShowUnitBars ?? false
            };
            req.CompleteJson(200, JsonSerializer.Serialize(dto, PlaytestJsonOpts));
        }

        private void HandlePlaytestAction(PendingRequest req, GameSimWorldHost simHost)
        {
            if (string.IsNullOrWhiteSpace(req.Body))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing action payload\"}");
                return;
            }

            PlaytestActionRequest actionReq;
            try
            {
                actionReq = ParsePlaytestActionPayload(req.Body);
            }
            catch (JsonException ex)
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "invalid json: " + ex.Message }));
                return;
            }

            if (actionReq == null || string.IsNullOrWhiteSpace(actionReq.Action))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing action name\"}");
                return;
            }

            var ctrl = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var result = ctrl != null
                ? ctrl.ExecuteBridgePlaytestAction(actionReq)
                : simHost.ExecutePlaytestAction(actionReq);
            req.CompleteJson(result.Ok ? 200 : 400, JsonSerializer.Serialize(result, PlaytestJsonOpts));
        }

        private static PlaytestActionRequest ParsePlaytestActionPayload(string body)
        {
            var actionReq = JsonSerializer.Deserialize<PlaytestActionRequest>(body, PlaytestJsonOpts);
            if (actionReq == null) return null;
            actionReq.Args ??= new System.Collections.Generic.Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return actionReq;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "action", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(prop.Name, "args", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!actionReq.Args.ContainsKey(prop.Name))
                    actionReq.Args[prop.Name] = prop.Value.Clone();
            }
            return actionReq;
        }

        private static void HandlePlaytestProbe(PendingRequest req, GameSimWorldHost simHost)
        {
            PlaytestProbeRequest probeReq;
            if (string.IsNullOrWhiteSpace(req.Body))
            {
                probeReq = new PlaytestProbeRequest { Probe = "full_suite" };
            }
            else
            {
                try
                {
                    probeReq = JsonSerializer.Deserialize<PlaytestProbeRequest>(req.Body, PlaytestJsonOpts)
                        ?? new PlaytestProbeRequest { Probe = "full_suite" };
                }
                catch (JsonException ex)
                {
                    req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "invalid json: " + ex.Message }));
                    return;
                }
            }

            if (string.IsNullOrWhiteSpace(probeReq.Probe))
                probeReq.Probe = "full_suite";

            var result = simHost.RunPlaytestProbe(probeReq);
            req.CompleteJson(result.Ok ? 200 : 500, JsonSerializer.Serialize(result, PlaytestJsonOpts));
        }
    }
}
