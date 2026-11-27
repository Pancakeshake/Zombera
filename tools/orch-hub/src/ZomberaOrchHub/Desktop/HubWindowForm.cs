using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Desktop;

public sealed class HubWindowForm : Form
{
    private const int SwShowNormal = 1;
    private const int SwShowMaximized = 3;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly HubOptions _options;
    private readonly Action _onHiddenToTray;
    private readonly WebView2 _webView;
    private readonly Panel _statusPanel;
    private readonly Label _statusLabel;
    private readonly Button _openBrowserBtn;
    private bool _allowClose;
    private bool _initialized;

    public HubWindowForm(HubOptions options, Icon appIcon, Action onHiddenToTray)
    {
        _options = options;
        _onHiddenToTray = onHiddenToTray;

        Text = "Zombera Grand Orchestrator Hub";
        Icon = appIcon;
        BackColor = Color.FromArgb(12, 14, 20);
        ForeColor = Color.FromArgb(238, 241, 248);
        MinimumSize = new Size(960, 620);
        RestoreBoundsFromConfig();

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(12, 14, 20),
            Visible = false
        };

        _statusPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(12, 14, 20)
        };
        _statusLabel = new Label
        {
            Text = "Starting Zombera Grand Orchestrator Hub...",
            ForeColor = Color.FromArgb(196, 181, 253),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill
        };
        _openBrowserBtn = new Button
        {
            Text = "Open in Default Browser",
            Size = new Size(210, 38),
            BackColor = Color.FromArgb(109, 40, 217),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Visible = false
        };
        _openBrowserBtn.FlatAppearance.BorderSize = 0;
        _openBrowserBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo($"http://127.0.0.1:{_options.Config.Port}/#chat") { UseShellExecute = true }); }
            catch { }
        };
        _statusPanel.Controls.Add(_openBrowserBtn);
        _statusPanel.Controls.Add(_statusLabel);
        _statusPanel.Resize += (_, _) => CenterBrowserButton();

        Controls.Add(_webView);
        Controls.Add(_statusPanel);

        Load += async (_, _) => await InitializeWebViewAsync();
        Shown += (_, _) => ForceVisibleForeground();
        FormClosing += OnFormClosing;
        ResizeEnd += (_, _) => PersistBounds();
        Move += (_, _) => { if (WindowState == FormWindowState.Normal) PersistBounds(); };
    }

    public void BringToFrontAndFocus()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        ForceVisibleForeground();
    }

    private void ForceVisibleForeground()
    {
        try
        {
            if (IsHandleCreated)
            {
                ShowWindow(Handle, WindowState == FormWindowState.Maximized ? SwShowMaximized : SwShowNormal);
                SetForegroundWindow(Handle);
            }
            Activate();
            BringToFront();
        }
        catch { /* non-fatal */ }
    }

    public void ForceClose()
    {
        _allowClose = true;
        PersistBounds();
        Close();
    }

    private async Task InitializeWebViewAsync()
    {
        if (_initialized) return;
        _initialized = true;
        LogWindow("webview2 init start");
        try
        {
            // Keep WebView2 user-data inside hub data dir to avoid LocalAppData Temp ACL blocks.
            var userData = Path.Combine(_options.HubDataDir, "webview2-profile");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await _webView.EnsureCoreWebView2Async(env);
            LogWindow("webview2 core ready");

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.Settings.IsWebMessageEnabled = true;
            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _webView.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                LogWindow($"webview2 navigation completed ok={e.IsSuccess} status={e.WebErrorStatus}");
                if (e.IsSuccess)
                {
                    _webView.Visible = true;
                    _statusPanel.Visible = false;
                }
                else
                {
                    ShowErrorPanel($"Page failed to load ({e.WebErrorStatus}). Server URL: http://127.0.0.1:{_options.Config.Port}/#chat");
                }
            };
            _webView.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    e.Handled = true;
                    _webView.CoreWebView2.Navigate(e.Uri);
                }
            };

            var url = $"http://127.0.0.1:{_options.Config.Port}/#chat";
            LogWindow($"webview2 navigating to {url}");
            _webView.Visible = true;
            _webView.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            LogWindow($"webview2 init failed: {ex}");
            ShowErrorPanel($"Embedded WebView2 could not initialize:\n{ex.Message}\n\nThe LAN Hub server is still running at http://127.0.0.1:{_options.Config.Port}/#chat");
        }
    }

    private void ShowErrorPanel(string message)
    {
        _webView.Visible = false;
        _statusPanel.Visible = true;
        _statusLabel.ForeColor = Color.FromArgb(248, 113, 113);
        _statusLabel.Text = message;
        _openBrowserBtn.Visible = true;
        CenterBrowserButton();
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string requestId;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            var msgType = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (!string.Equals(msgType, "orch-capture-ui", StringComparison.Ordinal)) return;
            requestId = root.TryGetProperty("requestId", out var r) ? (r.GetString() ?? "") : "";
            if (string.IsNullOrWhiteSpace(requestId)) return;
        }
        catch { return; }

        _ = CaptureUiPreviewAsync(requestId);
    }

    private async Task CaptureUiPreviewAsync(string requestId)
    {
        var core = _webView.CoreWebView2;
        if (core is null) return;
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            var dataUrl = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            var json = JsonSerializer.Serialize(new { type = "orch-capture-ui-result", requestId, ok = true, dataUrl });
            core.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            LogWindow($"capture-ui failed: {ex.Message}");
            try
            {
                var json = JsonSerializer.Serialize(new { type = "orch-capture-ui-result", requestId, ok = false, error = ex.Message });
                core.PostWebMessageAsJson(json);
            }
            catch { }
        }
    }

    private void CenterBrowserButton()
    {
        _openBrowserBtn.Location = new Point(
            Math.Max(20, (_statusPanel.ClientSize.Width - _openBrowserBtn.Width) / 2),
            Math.Max(20, (_statusPanel.ClientSize.Height / 2) + 56));
    }

    private void LogWindow(string msg)
    {
        try
        {
            var path = Path.Combine(_options.HubDataDir, "hub-boot.log");
            File.AppendAllText(path, $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [win] {msg}\n");
        }
        catch { }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            PersistBounds();
            Hide();
            _onHiddenToTray();
        }
    }

    private void RestoreBoundsFromConfig()
    {
        var c = _options.Config;
        Width = Math.Clamp(c.WindowWidth, 960, 3840);
        Height = Math.Clamp(c.WindowHeight, 620, 2160);
        if (c.WindowX >= 0 && c.WindowY >= 0)
        {
            var rect = new Rectangle(c.WindowX, c.WindowY, Width, Height);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(c.WindowX, c.WindowY);
            }
            else
            {
                StartPosition = FormStartPosition.CenterScreen;
            }
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
        }
        if (c.WindowMaximized) WindowState = FormWindowState.Maximized;
    }

    private void PersistBounds()
    {
        try
        {
            var max = WindowState == FormWindowState.Maximized;
            var b = max ? RestoreBounds : Bounds;
            _options.UpdateConfig(c =>
            {
                c.WindowMaximized = max;
                c.WindowX = b.X;
                c.WindowY = b.Y;
                c.WindowWidth = Math.Max(960, b.Width);
                c.WindowHeight = Math.Max(620, b.Height);
            });
        }
        catch { /* non-fatal */ }
    }
}
