// GodotHttpControlBridge.Coop.cs — G9/L19 Co-op networking HTTP control endpoints
// (GET /coop/status, GET /coop/sync-status, POST /coop/host, POST /coop/join, POST /coop/leave,
// POST /coop/self-test, POST /coop/stress-test, POST /coop/endurance-test, GET /coop/mods)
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

            if (req.Method == "GET" && req.Path == "/coop/status") { req.CompleteJson(200, JsonSerializer.Serialize(coop.GetStatus(), CoopJsonOpts)); return true; }
            if (req.Method == "GET" && req.Path == "/coop/sync-status") { HandleCoopSyncStatus(req, coop); return true; }
            if (req.Method == "POST" && req.Path == "/coop/host") { HandleCoopHost(req, coop); return true; }
            if (req.Method == "POST" && req.Path == "/coop/join") { HandleCoopJoin(req, coop); return true; }
            if (req.Method == "POST" && req.Path == "/coop/leave") { coop.Leave(); req.CompleteJson(200, JsonSerializer.Serialize(coop.GetStatus(), CoopJsonOpts)); return true; }
            if (req.Method == "POST" && req.Path == "/coop/self-test") { var r = coop.RunLoopbackSelfTest(_host.LastFrame); req.CompleteJson(r.Ok ? 200 : 500, JsonSerializer.Serialize(r, CoopJsonOpts)); return true; }
            if (req.Method == "POST" && req.Path == "/coop/stress-test") { var r = coop.RunMultiClientStressTest(_host.LastFrame); req.CompleteJson(r.Ok ? 200 : 500, JsonSerializer.Serialize(r, CoopJsonOpts)); return true; }
            if (req.Method == "POST" && req.Path == "/coop/endurance-test") { HandleCoopEnduranceTest(req, coop); return true; }
            if (req.Method == "GET" && req.Path == "/coop/mods") { req.CompleteJson(200, JsonSerializer.Serialize(coop.ScanMods(), CoopJsonOpts)); return true; }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown coop endpoint\"}");
            return true;
        }

        private void HandleCoopSyncStatus(PendingRequest req, GodotCoopSessionManager coop)
        {
            var sync = _host?.CoopWorldSync;
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                attached = sync != null,
                seq = sync?.Seq ?? 0u,
                peers = sync?.PeerCount ?? 0,
                vehicles = sync?.VehicleCount ?? 0,
                fortifications = sync?.FortificationCount ?? 0,
                zombies = sync?.ZombieCount ?? 0,
                activeLootLocks = sync?.ActiveLootLockCount ?? 0,
                lastBinaryDeltaBytes = coop.LastBinaryDeltaBytes,
                hostDisconnectRecoveries = coop.HostDisconnectRecoveryCount
            }, CoopJsonOpts));
        }

        private void HandleCoopEnduranceTest(PendingRequest req, GodotCoopSessionManager coop)
        {
            var result = coop.RunEnduranceSelfTest(_host.LastFrame, _host.WorldSaveArchive);
            req.CompleteJson(result.Ok ? 200 : 500, JsonSerializer.Serialize(new
            {
                result.Ok,
                result.ClientsTested,
                result.SharedLootNoDupOk,
                result.VehicleSyncOk,
                result.FortificationSyncOk,
                result.AoiDeltaBoundedOk,
                result.DropInSnapshotOk,
                result.ReconnectRecoveryOk,
                result.AtomicSaveRoundTripOk,
                result.DeltaBytesPerTick,
                result.Error,
                smokeLine = result.FormatSmokeLine()
            }, CoopJsonOpts));
        }

        private void HandleCoopHost(PendingRequest req, GodotCoopSessionManager coop)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }, CoopJsonOpts));
                return;
            }
            using (doc)
            {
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
                    ok = res.Ok, backend = res.Backend, endpoint = res.Endpoint, error = res.Error, status = coop.GetStatus()
                }, CoopJsonOpts));
            }
        }

        private static void HandleCoopJoin(PendingRequest req, GodotCoopSessionManager coop)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }, CoopJsonOpts));
                return;
            }
            using (doc)
            {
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
                    ok = res.Ok, backend = res.Backend, endpoint = res.Endpoint, error = res.Error, status = coop.GetStatus()
                }, CoopJsonOpts));
            }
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
