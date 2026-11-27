using System.Diagnostics;
using System.Net.NetworkInformation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ZomberaOrchHub.Desktop;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Web;

namespace ZomberaOrchHub;

public static class Program
{
    private const string MutexName = @"Local\ZomberaOrchHub_Singleton";
    private const string SignalName = @"Local\ZomberaOrchHub_Activate";

    [STAThread]
    public static int Main(string[] args)
    {
        var cli = ParseArgs(args);
        var options = HubOptions.LoadOrCreate(cli.RepoRoot, cli.StateRoot, cli.Port, cli.BindLan, cli.HttpsEnabled);
        options.Headless = cli.Headless;

        if (cli.Headless)
        {
            return RunHeadlessAsync(options).GetAwaiter().GetResult();
        }

        var bootLog = Path.Combine(options.HubDataDir, "hub-boot.log");
        void LogBoot(string msg)
        {
            try { File.AppendAllText(bootLog, $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {msg}\n"); } catch { }
        }

        try { File.WriteAllText(bootLog, ""); } catch { }
        LogBoot($"starting pid={Environment.ProcessId} port={options.Config.Port} lan={options.Config.BindLan}");

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirstInstance);
        using var activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        if (!isFirstInstance)
        {
            LogBoot("second instance -> signaling active window");
            activateSignal.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        TryStopLegacyOrchServeIfHoldingPort(options.Config.Port);
        LogBoot("building web app");

        var app = HubServerFactory.BuildApp(options, s =>
            s.AddSingleton<ImageResizeDelegate>(WindowsImageResizer.TryResizeToJpeg));
        try
        {
            // Run Kestrel startup off the WinForms STA thread to prevent any SynchronizationContext deadlock.
            Task.Run(() => app.StartAsync()).GetAwaiter().GetResult();
            LogBoot($"kestrel listening on port {options.Config.Port} (LAN {options.GetPrimaryLanUrl()})");
        }
        catch (Exception ex)
        {
            LogBoot($"startup failed: {ex}");
            if (Environment.UserInteractive)
            {
                MessageBox.Show(
                    $"Zombera Orch Hub could not bind port {options.Config.Port}.\n\n{ex.Message}",
                    "Zombera Orch Hub — Startup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            return 1;
        }

        LogBoot("starting tray context");
        using var ctx = new HubTrayContext(app, options, activateSignal, startMinimized: cli.StartInTray);
        Application.Run(ctx);
        return 0;
    }

    private static async Task<int> RunHeadlessAsync(HubOptions options)
    {
        TryStopLegacyOrchServeIfHoldingPort(options.Config.Port);
        var app = HubServerFactory.BuildApp(options, s =>
            s.AddSingleton<ImageResizeDelegate>(WindowsImageResizer.TryResizeToJpeg));
        await app.StartAsync();
        Console.WriteLine($"ZomberaOrchHub listening on http://127.0.0.1:{options.Config.Port} (LAN: {options.GetPrimaryLanUrl()})");
        Console.WriteLine($"Studio passcode: {options.GetStudioPasscode()}");
        await app.WaitForShutdownAsync();
        return 0;
    }

    private static void TryStopLegacyOrchServeIfHoldingPort(int port)
    {
        if (!IsPortInUse(port)) return;
        try
        {
            const string script = """
                Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
                  Where-Object { $_.CommandLine -match 'orch\.ps1["'']?\s+serve' } |
                  ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
                """;
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(12000);
            for (var i = 0; i < 30 && IsPortInUse(port); i++) Thread.Sleep(150);
        }
        catch { /* non-fatal; Kestrel will report if another app holds the port */ }
    }

    private static bool IsPortInUse(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(ep => ep.Port == port);
        }
        catch { return false; }
    }

    private static CliOptions ParseArgs(string[] args)
    {
        var cli = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.Equals("--headless", StringComparison.OrdinalIgnoreCase)) cli.Headless = true;
            else if (a.Equals("--tray", StringComparison.OrdinalIgnoreCase)) cli.StartInTray = true;
            else if (a.Equals("--https", StringComparison.OrdinalIgnoreCase)) cli.HttpsEnabled = true;
            else if (a.Equals("--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[++i], out var p)) cli.Port = p;
            else if (a.Equals("--lan", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && bool.TryParse(args[++i], out var l)) cli.BindLan = l;
            else if (a.Equals("--repo-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cli.RepoRoot = args[++i];
            else if (a.Equals("--state-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) cli.StateRoot = args[++i];
        }
        return cli;
    }

    private sealed class CliOptions
    {
        public bool Headless { get; set; }
        public bool StartInTray { get; set; }
        public bool? BindLan { get; set; }
        public bool? HttpsEnabled { get; set; }
        public int? Port { get; set; }
        public string? RepoRoot { get; set; }
        public string? StateRoot { get; set; }
    }
}
