// GodotHttpControlBridge.cs — Live loopback HTTP hot-control bridge (127.0.0.1:<port>)
// marshaling GET /health, GET /state, POST /camera, POST /atmosphere, POST /scenario, and
// GET /screenshot safely onto Godot's main thread via ConcurrentQueue (zero idle allocations).

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge : IGodotControlBridge
    {
        private const int MaxBodyBytes = 65536;
        private const int MaxRequestsPerFrame = 8;
        private const int MainThreadTimeoutMs = 4000;
        private const string JsonType = "application/json; charset=utf-8";

        private readonly ConcurrentQueue<PendingRequest> _queue = new();

        private ZomberaMain _host;
        private HttpListener _listener;
        private Thread _acceptThread;
        private int _port;
        private volatile bool _running;

        private sealed class PendingRequest
        {
            public readonly string Method;
            public readonly string Path;
            public readonly string Query;
            public readonly string Body;
            public readonly ManualResetEventSlim Done = new(false);

            public int StatusCode = 200;
            public string ContentType = JsonType;
            public byte[] Payload = Array.Empty<byte>();

            public PendingRequest(string method, string path, string query, string body) { Method = method; Path = path; Query = query; Body = body; }

            public void CompleteJson(int status, string json)
            {
                StatusCode = status;
                ContentType = JsonType;
                Payload = Encoding.UTF8.GetBytes(json);
                Done.Set();
            }

            public void CompleteBytes(int status, string contentType, byte[] bytes)
            {
                StatusCode = status;
                ContentType = contentType;
                Payload = bytes ?? Array.Empty<byte>();
                Done.Set();
            }
        }

        public void Start(ZomberaMain host, int port)
        {
            Stop();
            if (host == null || port <= 0) return;

            _host = host;
            _port = port;
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
            }
            catch (Exception ex)
            {
                GD.Print($"[GodotHttpBridge] Disabled on 127.0.0.1:{port} ({ex.Message})");
                SafeCloseListener();
                return;
            }

            _running = true;
            _acceptThread = new Thread(AcceptLoop) { Name = "GodotHttpControlBridge", IsBackground = true };
            _acceptThread.Start();
            GD.Print($"[GodotHttpBridge] Listening on http://127.0.0.1:{port}/");
        }

        public void PollMainThread()
        {
            if (!_running || _queue.IsEmpty) return;

            var processed = 0;
            while (processed < MaxRequestsPerFrame && _queue.TryDequeue(out var req))
            {
                processed++;
                ExecuteOnMainThread(req);
            }
        }

        public void Stop()
        {
            _running = false;
            SafeCloseListener();

            while (_queue.TryDequeue(out var pending))
                pending.CompleteJson(503, "{\"ok\":false,\"error\":\"bridge stopped\"}");

            if (_acceptThread != null && _acceptThread.IsAlive)
                _acceptThread.Join(250);
            _acceptThread = null;
        }

        private void AcceptLoop()
        {
            while (_running && _listener != null && _listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = _listener.GetContext(); }
                catch { if (!_running) break; continue; }
                HandleContextOnWorker(ctx);
            }
        }

        private void HandleContextOnWorker(HttpListenerContext ctx)
        {
            try
            {
                var method = ctx.Request.HttpMethod ?? "GET";
                var path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (string.IsNullOrEmpty(path)) path = "/";

                var pending = new PendingRequest(method, path, ctx.Request.Url?.Query ?? "", method == "POST" ? ReadBoundedBody(ctx.Request) : "");
                _queue.Enqueue(pending);

                if (pending.Done.Wait(MainThreadTimeoutMs))
                    WriteResponse(ctx.Response, pending.StatusCode, pending.ContentType, pending.Payload);
                else
                    WriteResponse(ctx.Response, 504, JsonType, Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"timeout\"}"));
                pending.Done.Dispose();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { /* ignore */ }
            }
        }

        private void ExecuteOnMainThread(PendingRequest req)
        {
            if (_host == null || !GodotObject.IsInstanceValid(_host))
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"host unavailable\"}");
                return;
            }
            try { RouteMainThreadRequest(req); }
            catch (Exception ex) { req.CompleteJson(500, JsonSerializer.Serialize(new { ok = false, error = ex.Message })); }
        }

        private void RouteMainThreadRequest(PendingRequest req)
        {
            if (req.Method == "GET" && req.Path == "/health") { HandleHealth(req); return; }
            if (TryHandleParityHealthRoute(req)) return;
            if (req.Method == "GET" && req.Path == "/state") { HandleState(req); return; }
            if (req.Method == "GET" && req.Path == "/screenshot") { HandleScreenshot(req); return; }
            if (req.Method == "POST" && req.Path == "/camera") { HandleCamera(req); return; }
            if (req.Method == "POST" && req.Path == "/atmosphere") { HandleAtmosphere(req); return; }
            if (req.Method == "POST" && req.Path == "/scenario") { HandleScenario(req); return; }
            if (req.Method == "POST" && req.Path == "/ui-screen") { HandleUiScreen(req); return; }
            if (TryHandlePlaytestRoute(req)) return;
            if (TryHandleTerrainRoute(req)) return;
            if (TryHandleFortificationRoute(req)) return;
            if (TryHandleCoopRoute(req)) return;
            if (TryHandleHordeBenchRoute(req)) return;
            if (TryHandleQaShotsRoute(req)) return;
            if (TryHandleSaveArchiveRoute(req)) return;
            if (TryHandleEventsRoute(req)) return;
            if (TryHandleDestructionRoute(req)) return;
            if (TryHandleLootRoute(req)) return;
            if (TryHandleWaypointRoute(req)) return;
            req.CompleteJson(404, "{\"ok\":false,\"error\":\"not found\"}");
        }

        private void HandleHealth(PendingRequest req)
        {
            var pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            var caps = new[]
            {
                "health", "state", "screenshot", "camera", "atmosphere", "scenario",
                "ui-screen", "qa/plan", "qa/cutaway", "playtest/state", "playtest/action", "playtest/probe", "audio/status",
                "terrain/edit", "terrain/state", "terrain/export", "terrain/import",
                "terrain/undo", "terrain/redo", "terrain/demo-trench", "terrain/fortify-trench",
                "terrain/dig-bunker", "terrain/bunker-roof", "terrain/tool",
                "fortification/deploy", "fortification/barricade", "fortification/toggle-power",
                "fortification/siege-test", "fortification/status",
                "coop/status", "coop/host", "coop/join", "coop/leave", "coop/self-test",
                "coop/stress-test", "coop/mods",
                "horde/stress-bench", "horde/mega-mode", "horde/lure", "horde/status",
                "outbreak/heatmap", "outbreak/noise-pulse",
                "world/save", "world/load", "world/saves", "world/delete",
                "events/feed", "events/trigger", "events/claim-drop",
                "destruction/state", "destruction/damage", "destruction/evict", "destruction/clear",
                "loot/state", "loot/open", "loot/take-all",
                "waypoint/state", "waypoint/set", "waypoint/clear", "waypoint/rally", "waypoint/quick-travel"
            };
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, engine = "godot-4.7.2", pid, port = _port, capabilities = caps }));
        }

        private void HandleState(PendingRequest req)
        {
            var s = _host.GetPerfSnapshot();
            var dto = new
            {
                ok = true,
                fps = Math.Round(s.SmoothedFps, 1),
                frameMs = Math.Round(s.FrameMs, 2),
                simStepMs = Math.Round(s.SimStepMs, 3),
                fixedTick = s.FixedTick,
                buildings = s.Buildings,
                kits = s.LoadedKits,
                roadTris = s.RoadTris,
                cars = s.Cars,
                vehicles = s.LoadedVehicleGlbs,
                peds = s.Peds,
                zombies = s.Zombies,
                squad = s.Squad,
                extraHorde = s.ExtraStressZombies,
                props = s.InteriorProps,
                sockets = s.InteriorSockets,
                joltColliders = s.JoltColliders,
                navBakeMs = Math.Round(s.LastNavBakeMs, 2),
                drawCalls = s.DrawCalls,
                vramMb = Math.Round(s.VramMb, 1),
                simHours = Math.Round(s.SimHours, 2),
                clock = s.ClockText,
                day = s.DayNumber,
                outbreakPhase = s.OutbreakPhase,
                weather = s.Weather.ToString().ToLowerInvariant(),
                highGfx = s.HighGfx,
                paused = s.Paused,
                seed = s.SeedLabel,
                playerGlbLoaded = s.PlayerGlbLoaded
            };
            req.CompleteJson(200, JsonSerializer.Serialize(dto));
        }

        private void HandleCamera(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var cam = _host.CameraController;

            var x = ReadFloat(root, "x", cam?.TargetXZ.X ?? 0f);
            var z = ReadFloat(root, "z", cam?.TargetXZ.Y ?? 0f);
            var yaw = ReadFloat(root, "yaw", cam != null ? Mathf.RadToDeg(cam.YawRad) : 37f);
            var pitch = ReadFloat(root, "pitch", cam?.PitchDeg ?? 46f);
            var dist = ReadFloat(root, "dist", cam?.Distance ?? 78f);

            _host.SetCameraControl(x, z, yaw, pitch, dist);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, x, z, yaw, pitch, dist }));
        }

        private void HandleAtmosphere(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;

            _host.SetAtmosphereControl(ReadNullableFloat(root, "hour"), ParseWeather(ReadString(root, "weather")), ReadNullableFloat(root, "outbreak"));
            if (root.TryGetProperty("horde", out var hProp) && hProp.TryGetInt32(out var horde))
                _host.SetHordeCount(horde);
            if (root.TryGetProperty("hud", out var hudProp) && (hudProp.ValueKind == JsonValueKind.True || hudProp.ValueKind == JsonValueKind.False))
                _host.SetHudVisible(hudProp.GetBoolean());

            req.CompleteJson(200, "{\"ok\":true}");
        }

        private void HandleScenario(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var name = ReadString(doc.RootElement, "name") ?? "default";
            _host.SetScenario(name);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, scenario = name }));
        }

        private void HandleUiScreen(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var screen = ReadString(doc.RootElement, "screen");
            if (string.IsNullOrWhiteSpace(screen))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing screen\"}");
                return;
            }
            if (_host.Subsystems.GameplaySystem is not GodotPlaytestController playtest)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"gameplay controller unavailable\"}");
                return;
            }
            if (!playtest.TrySwitchUiScreen(screen))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = "unknown screen", screen }));
                return;
            }
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, screen = screen.Trim().ToLowerInvariant() }));
        }

        private void HandleScreenshot(PendingRequest req)
        {
            var img = _host.GetViewport()?.GetTexture()?.GetImage();
            if (img == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"viewport unavailable\"}"); return; }

            var png = img.SavePngToBuffer();
            if (png == null || png.Length == 0) { req.CompleteJson(500, "{\"ok\":false,\"error\":\"png encode failed\"}"); return; }
            req.CompleteBytes(200, "image/png", png);
        }

        private void SafeCloseListener()
        {
            if (_listener == null) return;
            try { _listener.Stop(); } catch { /* ignore */ }
            try { _listener.Close(); } catch { /* ignore */ }
            _listener = null;
        }

        private static string ReadBoundedBody(HttpListenerRequest request)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            int read;
            while ((read = request.InputStream.Read(buf, 0, buf.Length)) > 0)
            {
                var n = Math.Min(read, MaxBodyBytes - (int)ms.Length);
                if (n > 0) ms.Write(buf, 0, n);
                if (ms.Length >= MaxBodyBytes) break;
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static void WriteResponse(HttpListenerResponse resp, int status, string contentType, byte[] bytes)
        {
            resp.StatusCode = status;
            resp.ContentType = contentType;
            resp.Headers["Cache-Control"] = "no-store";
            resp.ContentLength64 = bytes.Length;
            if (bytes.Length > 0) resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        }

        private static float ReadFloat(JsonElement r, string k, float def) =>
            r.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var v) ? v : def;

        private static float? ReadNullableFloat(JsonElement r, string k) =>
            r.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var v) ? v : null;

        private static string ReadString(JsonElement r, string k) =>
            r.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

        private static WeatherPreset? ParseWeather(string raw) =>
            string.IsNullOrWhiteSpace(raw) ? null : raw.Trim().ToLowerInvariant() switch
            {
                "clear" => WeatherPreset.Clear,
                "overcast" => WeatherPreset.Overcast,
                "storm" or "rain" => WeatherPreset.Storm,
                _ => null
            };
    }
}
