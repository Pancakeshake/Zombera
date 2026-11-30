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

    [Fact]
    public async Task PlaytestState_WhenBridgeOffline_Returns503WithStructuredJson()
    {
        var unusedPort = AllocateUnusedLoopbackPort();
        await using var host = await CreateHostAsync(unusedPort);

        using var res = await host.Client.GetAsync("/api/godot/playtest/state");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("running").GetBoolean());
        Assert.Equal(unusedPort, doc.RootElement.GetProperty("bridgePort").GetInt32());
        Assert.Equal("playtest/state", doc.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public async Task PlaytestAction_ValidatesPayload_AndReturns503WhenOffline()
    {
        var unusedPort = AllocateUnusedLoopbackPort();
        await using var host = await CreateHostAsync(unusedPort);

        using var empty = await PostRawAsync(host.Client, "/api/godot/playtest/action", "");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using var badJson = await PostRawAsync(host.Client, "/api/godot/playtest/action", "{bad");
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        using var missingAction = await PostRawAsync(host.Client, "/api/godot/playtest/action", "{\"itemId\":\"bandage\"}");
        Assert.Equal(HttpStatusCode.BadRequest, missingAction.StatusCode);

        using var offline = await PostRawAsync(host.Client, "/api/godot/playtest/action", "{\"action\":\"health.heal\",\"itemId\":\"bandage\"}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
        using var doc = JsonDocument.Parse(await offline.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("playtest/action", doc.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public async Task PlaytestProbe_ValidatesPayload_AndReturns503WhenOffline()
    {
        var unusedPort = AllocateUnusedLoopbackPort();
        await using var host = await CreateHostAsync(unusedPort);

        using var badJson = await PostRawAsync(host.Client, "/api/godot/playtest/probe", "[1,2]");
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        using var emptyBody = await PostRawAsync(host.Client, "/api/godot/playtest/probe", "");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, emptyBody.StatusCode);

        using var namedProbe = await PostRawAsync(host.Client, "/api/godot/playtest/probe", "{\"probe\":\"full_suite\"}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, namedProbe.StatusCode);
        using var doc = JsonDocument.Parse(await namedProbe.Content.ReadAsStringAsync());
        Assert.Equal("playtest/probe", doc.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public async Task PlaytestProxy_WhenBridgeOnline_ProxiesStateActionAndProbeEndToEnd()
    {
        var port = AllocateUnusedLoopbackPort();
        using var mock = StartMockGodotBridge(port);
        await using var host = await CreateHostAsync(port);

        using var stateRes = await host.Client.GetAsync("/api/godot/playtest/state");
        Assert.Equal(HttpStatusCode.OK, stateRes.StatusCode);
        using (var doc = JsonDocument.Parse(await stateRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("seed-1", doc.RootElement.GetProperty("state").GetProperty("seedId").GetString());
        }

        using var actRes = await PostRawAsync(host.Client, "/api/godot/playtest/action", "{\"action\":\"health.heal\",\"itemId\":\"bandage\"}");
        Assert.Equal(HttpStatusCode.OK, actRes.StatusCode);
        using (var doc = JsonDocument.Parse(await actRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("health.heal", doc.RootElement.GetProperty("result").GetProperty("echoAction").GetString());
        }

        using var probeRes = await PostRawAsync(host.Client, "/api/godot/playtest/probe", "{\"probe\":\"full_suite\"}");
        Assert.Equal(HttpStatusCode.OK, probeRes.StatusCode);
        using (var doc = JsonDocument.Parse(await probeRes.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(16, doc.RootElement.GetProperty("result").GetProperty("passed").GetInt32());
        }
    }

    [Fact]
    public async Task PlaytestAction_PropagatesUpstream400ErrorFromBridge()
    {
        var port = AllocateUnusedLoopbackPort();
        using var mock = StartMockGodotBridge(port);
        await using var host = await CreateHostAsync(port);

        using var res = await PostRawAsync(host.Client, "/api/godot/playtest/action", "{\"action\":\"unknown.op\"}");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("running").GetBoolean());
        Assert.Equal(400, doc.RootElement.GetProperty("bridgeStatus").GetInt32());
    }

    [Fact]
    public async Task PlaytestProbe_WithEmptyBody_DefaultsToObjectAndSucceedsOnline()
    {
        var port = AllocateUnusedLoopbackPort();
        using var mock = StartMockGodotBridge(port);
        await using var host = await CreateHostAsync(port);

        using var res = await PostRawAsync(host.Client, "/api/godot/playtest/probe", "");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("playtest/probe", doc.RootElement.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Status_WhenBridgeOnline_ReturnsRunningTrueWithState()
    {
        var port = AllocateUnusedLoopbackPort();
        using var mock = StartMockGodotBridge(port);
        await using var host = await CreateHostAsync(port);

        using var res = await host.Client.GetAsync("/api/godot/status");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("running").GetBoolean());
        Assert.Equal(90.0, doc.RootElement.GetProperty("state").GetProperty("fps").GetDouble());
    }

    [Fact]
    public async Task Launch_WhenBridgeOnline_ReturnsAlreadyRunningTrue()
    {
        var port = AllocateUnusedLoopbackPort();
        using var mock = StartMockGodotBridge(port);
        await using var host = await CreateHostAsync(port);

        using var res = await PostRawAsync(host.Client, "/api/godot/launch", "{}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("alreadyRunning").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("launched").GetBoolean());
    }

    private static IDisposable StartMockGodotBridge(int port)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch { break; }

                var path = ctx.Request.Url?.AbsolutePath ?? "";
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await sr.ReadToEndAsync();
                var (status, reply) = BuildMockBridgeReply(path, body);
                var bytes = Encoding.UTF8.GetBytes(reply);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });
        return new MockBridgeScope(listener, cts);
    }

    private static (int Status, string Json) BuildMockBridgeReply(string path, string body)
    {
        if (path == "/health") return (200, "{\"ok\":true,\"engine\":\"godot-4.7.2\"}");
        if (path == "/state") return (200, "{\"ok\":true,\"fps\":90.0}");
        if (path == "/playtest/state") return (200, "{\"seedId\":\"seed-1\",\"tick\":42}");
        if (path == "/playtest/probe") return (200, "{\"ok\":true,\"passed\":16,\"total\":16}");
        if (path == "/playtest/action")
        {
            var act = JsonDocument.Parse(body).RootElement.GetProperty("action").GetString() ?? "";
            return act == "unknown.op"
                ? (400, "{\"ok\":false,\"error\":\"unsupported action\"}")
                : (200, $"{{\"ok\":true,\"echoAction\":\"{act}\"}}");
        }
        return (404, "{\"ok\":false}");
    }

    private sealed class MockBridgeScope(HttpListener listener, CancellationTokenSource cts) : IDisposable
    {
        public void Dispose() { cts.Cancel(); try { listener.Stop(); listener.Close(); } catch { } cts.Dispose(); }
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
