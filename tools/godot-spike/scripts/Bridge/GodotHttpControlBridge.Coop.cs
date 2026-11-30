// GodotHttpControlBridge.Coop.cs — G9 Co-op networking HTTP control endpoints
// (GET /coop/status, POST /coop/host, POST /coop/join, POST /coop/leave, POST /coop/self-test)
// marshaled safely onto Godot's main thread.

using System;
using System.Text.Json;
using Zombera.GodotSpike.Networking;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private static readonly JsonSerializerOptions CoopJsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private bool TryHandleCoopRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/coop/", StringComparison.Ordinal))
                return false;

            var coop = _host?.CoopSession;
            if (coop == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"coop session unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/coop/status")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(coop.GetStatus(), CoopJsonOpts));
                return true;
            }
            if (req.Method == "POST" && req.Path == "/coop/host")
            {
                HandleCoopHost(req, coop);
                return true;
            }
            if (req.Method == "POST" && req.Path == "/coop/join")
            {
                HandleCoopJoin(req, coop);
                return true;
            }
            if (req.Method == "POST" && req.Path == "/coop/leave")
            {
                coop.Leave();
                req.CompleteJson(200, JsonSerializer.Serialize(coop.GetStatus(), CoopJsonOpts));
                return true;
            }
            if (req.Method == "POST" && req.Path == "/coop/self-test")
            {
                var result = coop.RunLoopbackSelfTest(_host.LastFrame);
                req.CompleteJson(result.Ok ? 200 : 500, JsonSerializer.Serialize(result, CoopJsonOpts));
                return true;
            }
            if (req.Method == "POST" && req.Path == "/coop/stress-test")
            {
                var result = coop.RunMultiClientStressTest(_host.LastFrame);
                req.CompleteJson(result.Ok ? 200 : 500, JsonSerializer.Serialize(result, CoopJsonOpts));
                return true;
            }
            if (req.Method == "GET" && req.Path == "/coop/mods")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(coop.ScanMods(), CoopJsonOpts));
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown coop endpoint\"}");
            return true;
        }

        private void HandleCoopHost(PendingRequest req, GodotCoopSessionManager coop)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var opts = new CoopHostOptions
            {
                BindAddress = ReadString(root, "bindAddress") ?? "0.0.0.0",
                Port = ReadInt(root, "port", 24777),
                MaxPlayers = ReadInt(root, "maxPlayers", 4),
                LobbyName = ReadString(root, "lobbyName") ?? "Zombera Co-op",
                SeedLabel = _host.AssetPaths?.SeedLabel ?? "",
                DayNumber = _host.LastFrame?.DayNumber ?? 1,
                OutbreakPhase = _host.LastFrame?.OutbreakPhase ?? "incipient",
                FriendsOnly = ReadBool(root, "friendsOnly", true)
            };
            var preferSteam = ReadBool(root, "preferSteam", true);
            var res = coop.HostAsync(opts, preferSteam).GetAwaiter().GetResult();
            req.CompleteJson(res.Ok ? 200 : 400, JsonSerializer.Serialize(new
            {
                ok = res.Ok,
                backend = res.Backend,
                endpoint = res.Endpoint,
                error = res.Error,
                status = coop.GetStatus()
            }, CoopJsonOpts));
        }

        private static void HandleCoopJoin(PendingRequest req, GodotCoopSessionManager coop)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var opts = new CoopJoinOptions
            {
                Address = ReadString(root, "address") ?? "127.0.0.1",
                Port = ReadInt(root, "port", 24777),
                SteamLobbyId = ReadUInt64(root, "steamLobbyId", 0UL)
            };
            var preferSteam = ReadBool(root, "preferSteam", true);
            var res = coop.JoinAsync(opts, preferSteam).GetAwaiter().GetResult();
            req.CompleteJson(res.Ok ? 200 : 400, JsonSerializer.Serialize(new
            {
                ok = res.Ok,
                backend = res.Backend,
                endpoint = res.Endpoint,
                error = res.Error,
                status = coop.GetStatus()
            }, CoopJsonOpts));
        }

        private static int ReadInt(JsonElement r, string k, int def) =>
            r.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v) ? v : def;

        private static ulong ReadUInt64(JsonElement r, string k, ulong def) =>
            r.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetUInt64(out var v) ? v : def;

        private static bool ReadBool(JsonElement r, string k, bool def) =>
            r.TryGetProperty(k, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
                ? el.GetBoolean()
                : def;
    }
}
