using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Desktop;

public sealed class HubTrayContext : ApplicationContext
{
    private readonly WebApplication _app;
    private readonly HubOptions _options;
    private readonly PresenceAndLockService _presence;
    private readonly LocalTlsCertService _tls;
    private readonly IOrchActionBridge _bridge;
    private readonly EventWaitHandle _activateSignal;
    private readonly CancellationTokenSource _signalCts = new();

    private readonly Icon _appIcon;
    private readonly NotifyIcon _trayIcon;
    private readonly HubWindowForm _window;
    private readonly System.Windows.Forms.Timer _tooltipTimer;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private bool _shownHideBalloon;
    private bool _quitting;

    public HubTrayContext(WebApplication app, HubOptions options, EventWaitHandle activateSignal, bool startMinimized)
    {
        _app = app;
        _options = options;
        _activateSignal = activateSignal;
        _presence = app.Services.GetRequiredService<PresenceAndLockService>();
        _tls = app.Services.GetRequiredService<LocalTlsCertService>();
        _bridge = app.Services.GetRequiredService<IOrchActionBridge>();

        _appIcon = HubIconFactory.CreateAppIcon();
        _window = new HubWindowForm(_options, _appIcon, OnWindowHiddenToTray);

        var menu = BuildContextMenu(out _startWithWindowsItem);
        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = BuildTooltipText(),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => _window.BringToFrontAndFocus();

        _tooltipTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _tooltipTimer.Tick += (_, _) => _trayIcon.Text = BuildTooltipText();
        _tooltipTimer.Start();

        StartActivateListener();

        if (!startMinimized)
        {
            _window.Show();
        }
        else
        {
            _trayIcon.ShowBalloonTip(2500, "Zombera Orch Hub", $"Running in tray at {_options.GetPrimaryLanUrl()}", ToolTipIcon.Info);
        }
    }

    private ContextMenuStrip BuildContextMenu(out ToolStripMenuItem startWinItem)
    {
        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Open Orchestrator Hub", null, (_, _) => _window.BringToFrontAndFocus())
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        var browserItem = new ToolStripMenuItem("Open in Default Browser", null, (_, _) => OpenInBrowser());
        var lanItem = new ToolStripMenuItem("LAN Access & Passcode...", null, (_, _) => ShowLanSettings());
        var copyItem = new ToolStripMenuItem("Copy LAN URL", null, (_, _) => CopyLanUrl());
        var pauseItem = new ToolStripMenuItem("Pause Fleet", null, async (_, _) => await TriggerFleetAsync("pause"));
        var resumeItem = new ToolStripMenuItem("Resume Fleet", null, async (_, _) => await TriggerFleetAsync("resume"));

        startWinItem = new ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = _options.Config.StartWithWindows
        };
        startWinItem.Click += (_, _) =>
        {
            var exe = Environment.ProcessPath ?? "";
            ApplyStartWithWindows(_startWithWindowsItem.Checked, exe);
        };

        var quitItem = new ToolStripMenuItem("Quit Hub", null, async (_, _) => await QuitAsync());

        menu.Items.AddRange(new ToolStripItem[]
        {
            openItem, browserItem, new ToolStripSeparator(),
            lanItem, copyItem, new ToolStripSeparator(),
            pauseItem, resumeItem, new ToolStripSeparator(),
            startWinItem, new ToolStripSeparator(), quitItem
        });
        return menu;
    }

    private void OnWindowHiddenToTray()
    {
        if (_shownHideBalloon) return;
        _shownHideBalloon = true;
        _trayIcon.ShowBalloonTip(
            3000,
            "Zombera Orch Hub",
            $"Still running in tray for LAN teammates ({_options.GetPrimaryLanUrl()}). Right-click tray icon to quit.",
            ToolTipIcon.Info);
    }

    private void OpenInBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo($"http://127.0.0.1:{_options.Config.Port}/#chat") { UseShellExecute = true });
        }
        catch { /* ignore */ }
    }

    private void ShowLanSettings()
    {
        using var dlg = new LanSettingsForm(_options, _presence, _tls, _appIcon);
        dlg.ShowDialog();
    }

    private void CopyLanUrl()
    {
        var url = _options.GetPrimaryLanUrl();
        try
        {
            Clipboard.SetText(url);
            _trayIcon.ShowBalloonTip(2000, "LAN URL Copied", url, ToolTipIcon.Info);
        }
        catch { /* ignore */ }
    }

    private async Task TriggerFleetAsync(string action)
    {
        var res = await _bridge.InvokeActionAsync(action, new JsonObject { ["action"] = action }, _options.Config.HostDisplayName, CancellationToken.None);
        var msg = res.Ok ? $"Fleet {action} succeeded." : $"Fleet {action} failed ({res.StatusCode}).";
        _trayIcon.ShowBalloonTip(2500, "Zombera Orch Hub", msg, res.Ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    private void ApplyStartWithWindows(bool enabled, string exePath)
    {
        _options.UpdateConfig(c => c.StartWithWindows = enabled);
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true)
            ?? Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (key is null) return;
        var vbs = Path.Combine(_options.Config.RepoRoot, "tools", "orch-hub", "Launch-OrchHub.vbs");
        if (enabled && File.Exists(vbs))
        {
            var wscript = Path.Combine(Environment.SystemDirectory, "wscript.exe");
            key.SetValue("ZomberaOrchHub", $"\"{wscript}\" \"{vbs}\" --tray");
        }
        else if (enabled && File.Exists(exePath))
        {
            key.SetValue("ZomberaOrchHub", $"\"{exePath}\" --tray");
        }
        else
        {
            key.DeleteValue("ZomberaOrchHub", throwOnMissingValue: false);
        }
    }

    private string BuildTooltipText()
    {
        var online = _presence.GetOnlineTeammates().Count;
        var text = $"Zombera Orch Hub · :{ _options.Config.Port} · {online} online";
        return text.Length <= 63 ? text : text[..63];
    }

    private void StartActivateListener()
    {
        _ = Task.Run(() =>
        {
            var handles = new[] { _activateSignal, _signalCts.Token.WaitHandle };
            while (!_signalCts.IsCancellationRequested)
            {
                if (WaitHandle.WaitAny(handles) == 0 && !_window.IsDisposed)
                {
                    try { _window.BeginInvoke(() => _window.BringToFrontAndFocus()); }
                    catch { /* shutting down */ }
                }
            }
        });
    }

    private async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _signalCts.Cancel();
        _tooltipTimer.Stop();
        _trayIcon.Visible = false;
        _window.ForceClose();
        try { await _app.StopAsync(TimeSpan.FromSeconds(5)); } catch { }
        try { await _app.DisposeAsync(); } catch { }
        _trayIcon.Dispose();
        _appIcon.Dispose();
        ExitThread();
    }
}
