using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Web.Endpoints;

namespace ZomberaOrchHub.Tests;

public sealed class GodotSpikeEndpointsTests
{
    [Fact]
    public async Task Status_WhenBridgeOffline_ReturnsOkRunningFalseAndNullState()
    {
        var unusedPort = AllocateUnusedLoopbackPort();
        await using var host = await CreateHostAsync(unusedPort);

        var res = await host.Client.GetAsync("/api/godot/status");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.False(root.GetProperty("running").GetBoolean());
        Assert.Equal(unusedPort, root.GetProperty("bridgePort").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("state").ValueKind);
        Assert.True(root.TryGetProperty("launcherAvailable", out var la) && (la.ValueKind == JsonValueKind.True || la.ValueKind == JsonValueKind.False));
    }

    [Fact]
    public async Task Command_ValidatesActionAndPayload_AndReturns503WhenOffline()
    {
        var unusedPort = AllocateUnusedLoopbackPort();
        await using var host = await CreateHostAsync(unusedPort);

        // Invalid JSON -> 400
        using var badJson = await PostRawAsync(host.Client, "/api/godot/command", "{not-json");
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        // Missing action -> 400
        using var missingAct = await PostRawAsync(host.Client, "/api/godot/command", "{\"payload\":{}}");
        Assert.Equal(HttpStatusCode.BadRequest, missingAct.StatusCode);

        // Disallowed action -> 400
        using var disallowed = await PostRawAsync(host.Client, "/api/godot/command", "{\"action\":\"../shutdown\",\"payload\":{}}");
        Assert.Equal(HttpStatusCode.BadRequest, disallowed.StatusCode);

        // Non-object payload -> 400
        using var badPayload = await PostRawAsync(host.Client, "/api/godot/command", "{\"action\":\"camera\",\"payload\":123}");
        Assert.Equal(HttpStatusCode.BadRequest, badPayload.StatusCode);

        // Valid command while bridge offline -> 503 (never throws)
        using var offline = await PostRawAsync(host.Client, "/api/godot/command", "{\"action\":\"scenario\",\"payload\":{\"name\":\"day1\"}}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
        using var doc = JsonDocument.Parse(await offline.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("scenario", doc.RootElement.GetProperty("action").GetString());
    }

    private static Task<HttpResponseMessage> PostRawAsync(HttpClient client, string path, string json) =>
        client.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));

    private static int AllocateUnusedLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<MiniHost> CreateHostAsync(int bridgePort)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "godot-spike-ep-" + Guid.NewGuid().ToString("N")[..10]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        Directory.CreateDirectory(stateRoot);
        var opts = HubOptions.LoadOrCreate(tempRoot, stateRoot, portOverride: 8790, lanOverride: false, httpsOverride: false);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(opts);

        var app = builder.Build();
        app.MapGodotSpikeEndpoints(bridgePort);
        await app.StartAsync();
        return new MiniHost(tempRoot, app, app.GetTestClient());
    }

    private sealed class MiniHost(string tempRoot, WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
