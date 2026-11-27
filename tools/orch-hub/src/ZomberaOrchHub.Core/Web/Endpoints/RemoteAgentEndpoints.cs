using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Web.Endpoints;

public static class RemoteAgentEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/remote-agents", (
            RemoteAgentRegistryService registry,
            ClaudeSessionReaderService claude) =>
        {
            var localTrees = claude.GetSessionTrees(12, 5);
            var localRunning = localTrees.Count(t => t.Running || t.Children.Any(c => c.Running));
            return Results.Json(new
            {
                ok = true,
                utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                hostOwner = registry.HostOwner,
                hostMachine = registry.HostMachine,
                peers = registry.GetPeers(localTrees.Count, localRunning)
            });
        });

        app.MapPost("/api/remote-agents/report", async (
            HttpContext ctx,
            RemoteAgentRegistryService registry,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            RemoteAgentReportRequest? req;
            try
            {
                req = await ctx.Request.ReadFromJsonAsync<RemoteAgentReportRequest>(ct);
            }
            catch
            {
                return Results.Json(new { ok = false, error = "invalid remote agent report JSON" }, statusCode: 400);
            }
            if (req is null)
                return Results.Json(new { ok = false, error = "missing report payload" }, statusCode: 400);

            var (nodeId, treeCount, sessionCount) = registry.UpsertReport(req, session.DisplayName, session.RemoteIp);
            broadcaster.Publish("remote-agents-updated", new
            {
                nodeId,
                owner = string.IsNullOrWhiteSpace(req.Owner) ? session.DisplayName : req.Owner,
                machine = req.MachineName ?? session.RemoteIp,
                treeCount,
                sessionCount
            });
            return Results.Json(new
            {
                ok = true,
                nodeId,
                acceptedTrees = treeCount,
                acceptedSessions = sessionCount,
                utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
            });
        });

        app.MapDelete("/api/remote-agents/{nodeId}", (
            string nodeId,
            RemoteAgentRegistryService registry,
            HubEventBroadcaster broadcaster) =>
        {
            var removed = registry.RemovePeer(nodeId);
            if (!removed)
                return Results.Json(new { ok = false, error = "peer not found" }, statusCode: 404);
            broadcaster.Publish("remote-agents-updated", new { nodeId, removed = true });
            return Results.Json(new { ok = true, nodeId });
        });
    }
}
