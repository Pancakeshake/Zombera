using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Web;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Tests;

public sealed class FakeActionBridge : IOrchActionBridge
{
    public Func<string, JsonNode?, string, CancellationToken, Task<BridgeResponse>>? Handler { get; set; }

    public async Task<BridgeResponse> InvokeActionAsync(string action, JsonNode? body, string actorDisplayName, CancellationToken ct)
    {
        if (Handler is not null) return await Handler(action, body, actorDisplayName, ct);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { ok = true, action, actor = actorDisplayName }));
        return new BridgeResponse(true, 200, doc.RootElement.Clone());
    }

    public Task<BridgeResponse> InvokeQueryAsync(string query, object? body, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { ok = true, query }));
        return Task.FromResult(new BridgeResponse(true, 200, doc.RootElement.Clone()));
    }
}

public sealed class TestHubHost : IAsyncDisposable
{
    public string TempRoot { get; }
    public string StateRoot { get; }
    public HubOptions Options { get; }
    public FakeActionBridge FakeBridge { get; }
    public WebApplication App { get; }
    public HttpClient Client { get; }

    private TestHubHost(string tempRoot, string stateRoot, HubOptions options, FakeActionBridge fakeBridge, WebApplication app, HttpClient client)
    {
        TempRoot = tempRoot;
        StateRoot = stateRoot;
        Options = options;
        FakeBridge = fakeBridge;
        App = app;
        Client = client;
    }

    public static async Task<TestHubHost> CreateAsync(string passcode = "ZMB777")
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "orch-hub-test-" + Guid.NewGuid().ToString("N")[..10]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        Directory.CreateDirectory(Path.Combine(stateRoot, "usage"));
        Directory.CreateDirectory(Path.Combine(stateRoot, "threads"));

        File.WriteAllText(Path.Combine(stateRoot, "usage", "index.html"),
            "<!doctype html><html><head><title>ORCH</title></head><body><div class=\"top-right\"></div><script>/*\"serverMode\":false*/</script></body></html>");
        File.WriteAllText(Path.Combine(stateRoot, "usage", "serve-state.json"),
            "{\"ok\":true,\"holds\":[],\"inbox\":[]}");
        File.WriteAllText(Path.Combine(stateRoot, "state.json"),
            "{\"decisions\":[{\"id\":\"ask-test-1\",\"state\":\"open\",\"question\":\"Ship hub?\"}]}");

        var options = HubOptions.LoadOrCreate(tempRoot, stateRoot, portOverride: 8790, lanOverride: true, httpsOverride: false);
        options.SetPasscode(passcode);
        options.DisableCollectors = true;
        options.DisableActionWorker = true;

        var fakeBridge = new FakeActionBridge();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        var tls = new LocalTlsCertService(options);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(tls);
        builder.Services.AddSingleton<HubAuthService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Storage.HubAuditStore>();
        builder.Services.AddSingleton<ZomberaOrchHub.Hub.HubEventBroadcaster>();
        builder.Services.AddSingleton<ZomberaOrchHub.Services.OrchMediaService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Services.OrchThreadReaderService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Services.ClaudeSessionReaderService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Services.RemoteAgentRegistryService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Services.OrchFileCacheService>();
        builder.Services.AddSingleton<ZomberaOrchHub.Hub.PresenceAndLockService>();
        builder.Services.AddSingleton<IOrchActionBridge>(fakeBridge);

        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Remote-Ip", out var ipHeader)
                && IPAddress.TryParse(ipHeader.ToString(), out var parsedIp))
            {
                ctx.Connection.RemoteIpAddress = parsedIp;
            }
            else
            {
                ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
            }
            await next();
        });
        app.UseMiddleware<HubAuthMiddleware>();
        ZomberaOrchHub.Web.Endpoints.HubEndpoints.Map(app);
        ZomberaOrchHub.Web.Endpoints.RemoteAgentEndpoints.Map(app);
        ZomberaOrchHub.Web.Endpoints.OrchApiEndpoints.Map(app);
        ZomberaOrchHub.Web.Endpoints.GodotSpikeEndpoints.MapGodotSpikeEndpoints(app);

        await app.StartAsync();
        var client = app.GetTestClient();
        return new TestHubHost(tempRoot, stateRoot, options, fakeBridge, app, client);
    }

    public async Task<(string Cookie, string CsrfToken)> LoginLanUserAsync(string ip, string displayName, string passcode = "ZMB777")
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/auth/login")
        {
            Content = JsonContent.Create(new { displayName, passcode })
        };
        req.Headers.Add("X-Test-Remote-Ip", ip);
        var res = await Client.SendAsync(req);
        res.EnsureSuccessStatusCode();
        var setCookie = res.Headers.GetValues("Set-Cookie").First();
        var cookiePair = setCookie.Split(';')[0];

        using var pageReq = new HttpRequestMessage(HttpMethod.Get, "http://192.168.1.10:8790/");
        pageReq.Headers.Add("X-Test-Remote-Ip", ip);
        pageReq.Headers.Add("Cookie", cookiePair);
        var pageRes = await Client.SendAsync(pageReq);
        pageRes.EnsureSuccessStatusCode();
        var html = await pageRes.Content.ReadAsStringAsync();

        var m = System.Text.RegularExpressions.Regex.Match(html, @"""token"":""([a-f0-9]+)""");
        return (cookiePair, m.Success ? m.Groups[1].Value : "");
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
        try { Directory.Delete(TempRoot, recursive: true); } catch { }
    }
}
