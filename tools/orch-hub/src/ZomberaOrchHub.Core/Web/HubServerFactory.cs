using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.ResponseCompression;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;
using ZomberaOrchHub.Web.Endpoints;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Web;

public static class HubServerFactory
{
    public static WebApplication BuildApp(HubOptions options, Action<IServiceCollection>? configureOverrides = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        var tlsService = new LocalTlsCertService(options);

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = 8 * 1024 * 1024;
            var bindIp = options.Config.BindLan ? IPAddress.Any : IPAddress.Loopback;
            k.Listen(bindIp, options.Config.Port);
            if (options.Config.HttpsEnabled)
            {
                var cert = tlsService.GetOrCreateCertificate();
                k.Listen(bindIp, options.Config.HttpsPort, lo => lo.UseHttps(cert));
            }
        });

        builder.Services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
            o.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat([
                "application/manifest+json",
                "image/svg+xml",
                "application/octet-stream",
                "model/gltf-binary"
            ]);
        });
        builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(tlsService);
        builder.Services.AddSingleton<HubAuthService>();
        builder.Services.AddSingleton<HubAuditStore>();
        builder.Services.AddSingleton<HubEventBroadcaster>();
        builder.Services.AddSingleton<OrchMediaService>();
        builder.Services.AddSingleton<BuildingLibraryService>();
        builder.Services.AddSingleton<WorldViewerService>();
        builder.Services.AddSingleton<WorldScenePacker>();
        builder.Services.AddSingleton<WorldSimService>();
        builder.Services.AddSingleton<GameSimService>();
        builder.Services.AddSingleton<CombatArenaService>();
        builder.Services.AddSingleton<FlowNotesService>();
        builder.Services.AddSingleton<AntigravityChatBridgeService>();
        builder.Services.AddSingleton<PrototypeGeneratorService>();
        builder.Services.AddSingleton<PropCatalogService>();
        builder.Services.AddSingleton<ImageThumbnailService>();
        builder.Services.AddSingleton<AntigravityQuotaService>();
        builder.Services.AddSingleton<OrchThreadReaderService>();
        builder.Services.AddSingleton<ClaudeSessionReaderService>();
        builder.Services.AddSingleton<DevCycleMetricsService>();
        builder.Services.AddSingleton<PromptContextService>();
        builder.Services.AddSingleton<RemoteAgentRegistryService>();
        builder.Services.AddSingleton<OrchFileCacheService>();
        builder.Services.AddSingleton<OrchFleetHoldService>();
        builder.Services.AddSingleton<PresenceAndLockService>();
        builder.Services.AddSingleton<IOrchActionBridge, OrchActionBridgeService>();
        builder.Services.AddHostedService<CollectorSupervisorService>();

        configureOverrides?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseResponseCompression();
        app.UseMiddleware<HubAuthMiddleware>();

        HubEndpoints.Map(app);
        BuildingEndpoints.Map(app);
        WorldEndpoints.Map(app);
        WorldSimEndpoints.Map(app);
        GameSimEndpoints.Map(app);
        CombatArenaEndpoints.Map(app);
        FlowNotesEndpoints.Map(app);
        AntigravityChatEndpoints.Map(app);
        PrototypeEndpoints.Map(app);
        PropCatalogEndpoints.Map(app);
        RemoteAgentEndpoints.Map(app);
        PromptContextEndpoints.Map(app);
        OrchApiEndpoints.Map(app);
        app.MapGodotSpikeEndpoints();

        return app;
    }
}
