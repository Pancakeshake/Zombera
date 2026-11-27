using System.Diagnostics;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Desktop;

public sealed class LanSettingsForm : Form
{
    private readonly HubOptions _options;
    private readonly PresenceAndLockService _presence;
    private readonly LocalTlsCertService _tls;

    private readonly TextBox _hostNameBox;
    private readonly TextBox _lanUrlBox;
    private readonly TextBox _passcodeBox;
    private readonly CheckBox _httpsCheck;
    private readonly Label _statusLabel;
    private readonly ListBox _teammatesList;

    public LanSettingsForm(HubOptions options, PresenceAndLockService presence, LocalTlsCertService tls, Icon appIcon)
    {
        _options = options;
        _presence = presence;
        _tls = tls;

        Text = "LAN Access & Studio Passcode — Zombera Orch Hub";
        Icon = appIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 470);
        BackColor = Color.FromArgb(19, 22, 32);
        ForeColor = Color.FromArgb(238, 241, 248);
        Font = new Font("Segoe UI", 9.5f);

        var y = 16;
        AddLabel("LAN Hub URL (share with teammates on same Wi-Fi/Ethernet):", 18, y);
        y += 22;
        _lanUrlBox = AddTextBox(18, y, 390, readOnly: true);
        _lanUrlBox.Text = _options.GetPrimaryLanUrl(https: false);
        var copyUrlBtn = AddButton("Copy", 418, y - 1, 84);
        copyUrlBtn.Click += (_, _) => CopyWithFeedback(_lanUrlBox.Text, "Copied LAN URL.");

        y += 40;
        AddLabel("Studio Passcode (required for teammates connecting over LAN):", 18, y);
        y += 22;
        _passcodeBox = AddTextBox(18, y, 270, readOnly: false);
        _passcodeBox.Text = _options.GetStudioPasscode();
        var copyPassBtn = AddButton("Copy", 296, y - 1, 64);
        copyPassBtn.Click += (_, _) => CopyWithFeedback(_passcodeBox.Text, "Copied studio passcode.");
        var savePassBtn = AddButton("Save", 366, y - 1, 64);
        savePassBtn.Click += (_, _) => SaveCustomPasscode();
        var regenBtn = AddButton("New", 436, y - 1, 66);
        regenBtn.Click += (_, _) =>
        {
            _passcodeBox.Text = _options.RegeneratePasscode();
            SetStatus("Generated new studio passcode.");
        };

        y += 42;
        AddLabel("Host Display Name (shown on decisions & annotations from this PC):", 18, y);
        y += 22;
        _hostNameBox = AddTextBox(18, y, 390, readOnly: false);
        _hostNameBox.Text = _options.Config.HostDisplayName;
        var saveHostBtn = AddButton("Save", 418, y - 1, 84);
        saveHostBtn.Click += (_, _) =>
        {
            var clean = HubAuthService.SanitizeDisplayName(_hostNameBox.Text);
            _hostNameBox.Text = clean;
            _options.UpdateConfig(c => c.HostDisplayName = clean);
            SetStatus($"Host display name saved: {clean}");
        };

        y += 44;
        _httpsCheck = new CheckBox
        {
            Text = $"Enable self-signed LAN HTTPS on port {_options.Config.HttpsPort} (for 1-click PWA install; takes effect on restart)",
            Location = new Point(18, y),
            Size = new Size(484, 38),
            Checked = _options.Config.HttpsEnabled,
            ForeColor = ForeColor
        };
        _httpsCheck.CheckedChanged += (_, _) =>
        {
            _options.UpdateConfig(c => c.HttpsEnabled = _httpsCheck.Checked);
            if (_httpsCheck.Checked) _tls.GetOrCreateCertificate();
            SetStatus(_httpsCheck.Checked ? "LAN HTTPS enabled (restart hub to bind HTTPS port)." : "LAN HTTPS disabled (restart hub).");
        };
        Controls.Add(_httpsCheck);

        y += 44;
        var fwBtn = AddButton("Allow Private Firewall (Admin)...", 18, y, 224);
        fwBtn.Click += (_, _) => RunFirewallHelper();
        var certBtn = AddButton("Export LAN HTTPS Cert (.cer)...", 254, y, 248);
        certBtn.Click += (_, _) => ExportLanCert();

        y += 44;
        AddLabel("Connected Teammates Online:", 18, y);
        y += 22;
        _teammatesList = new ListBox
        {
            Location = new Point(18, y),
            Size = new Size(484, 88),
            BackColor = Color.FromArgb(12, 14, 20),
            ForeColor = ForeColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(_teammatesList);
        RefreshTeammates();

        y += 96;
        _statusLabel = new Label
        {
            Location = new Point(18, y),
            Size = new Size(380, 24),
            ForeColor = Color.FromArgb(52, 211, 153),
            Text = ""
        };
        Controls.Add(_statusLabel);

        var closeBtn = AddButton("Close", 418, y - 3, 84);
        closeBtn.Click += (_, _) => Close();
        AcceptButton = closeBtn;
    }

    private void SaveCustomPasscode()
    {
        try
        {
            _options.SetPasscode(_passcodeBox.Text);
            SetStatus("Custom studio passcode saved.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    private void RunFirewallHelper()
    {
        var script = Path.Combine(_options.Config.RepoRoot, "tools", "orch-hub", "Setup-OrchHubFirewall.ps1");
        if (!File.Exists(script)) { SetStatus("Setup-OrchHubFirewall.ps1 not found."); return; }
        var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -HttpPort {_options.Config.Port} -HttpsPort {_options.Config.HttpsPort}";
        if (_options.Config.HttpsEnabled) args += " -IncludeHttps";
        Process.Start(new ProcessStartInfo("powershell.exe", args) { UseShellExecute = true });
        SetStatus("Launched Private firewall setup helper.");
    }

    private void ExportLanCert()
    {
        using var sfd = new SaveFileDialog
        {
            FileName = "ZomberaOrchHub-LAN.cer",
            Filter = "X.509 Certificate (*.cer)|*.cer"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _tls.GetPublicCerBytes());
        SetStatus($"Exported certificate to {Path.GetFileName(sfd.FileName)}");
    }

    private void RefreshTeammates()
    {
        _teammatesList.Items.Clear();
        var users = _presence.GetOnlineTeammates();
        if (users.Count == 0)
        {
            _teammatesList.Items.Add("(No active browser sessions yet)");
            return;
        }
        foreach (var u in users)
        {
            var tag = u.IsHost ? "Host" : u.RemoteIp;
            _teammatesList.Items.Add($"{u.DisplayName}  [{tag}]  —  #{u.ActiveTab} ({u.ActiveSystem})");
        }
    }

    private void CopyWithFeedback(string text, string msg)
    {
        try { Clipboard.SetText(text); SetStatus(msg); }
        catch { SetStatus("Clipboard unavailable."); }
    }

    private void SetStatus(string msg) => _statusLabel.Text = msg;

    private void AddLabel(string text, int x, int y)
    {
        Controls.Add(new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Color.FromArgb(148, 157, 178) });
    }

    private TextBox AddTextBox(int x, int y, int width, bool readOnly)
    {
        var tb = new TextBox
        {
            Location = new Point(x, y),
            Size = new Size(width, 26),
            ReadOnly = readOnly,
            BackColor = Color.FromArgb(24, 29, 43),
            ForeColor = ForeColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(tb);
        return tb;
    }

    private Button AddButton(string text, int x, int y, int width)
    {
        var btn = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(38, 45, 66),
            ForeColor = ForeColor
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(88, 96, 128);
        Controls.Add(btn);
        return btn;
    }
}
