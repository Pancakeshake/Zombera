using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Security;

public sealed class HubConfigData
{
    public int Port { get; set; } = 8790;
    public bool BindLan { get; set; } = true;
    public bool HttpsEnabled { get; set; }
    public int HttpsPort { get; set; } = 8791;
    public string RepoRoot { get; set; } = @"A:\Zombera";
    public string StateRoot { get; set; } = @"A:\Zombera\artifacts\orch";
    public string HostDisplayName { get; set; } = Environment.UserName;
    public string PasscodeSalt { get; set; } = string.Empty;
    public string PasscodeHash { get; set; } = string.Empty;
    public string PasscodePreviewProtected { get; set; } = string.Empty;
    public string SigningKeyProtected { get; set; } = string.Empty;
    public bool StartWithWindows { get; set; }
    public int WindowX { get; set; } = -1;
    public int WindowY { get; set; } = -1;
    public int WindowWidth { get; set; } = 1480;
    public int WindowHeight { get; set; } = 920;
    public bool WindowMaximized { get; set; }
}

public sealed class HubOptions
{
    private static readonly char[] PasscodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _sync = new();
    private byte[] _signingKey = Array.Empty<byte>();
    private string _activePasscode = string.Empty;

    public HubConfigData Config { get; private set; } = new();
    public string ConfigPath { get; private set; } = string.Empty;
    public string HubDataDir { get; private set; } = string.Empty;
    public bool Headless { get; set; }
    public bool DisableCollectors { get; set; }
    public bool DisableActionWorker { get; set; }
    public string? EphemeralPasscodeForTests { get; set; }

    public byte[] SigningKey => _signingKey;

    public static HubOptions LoadOrCreate(
        string? repoRootOverride = null,
        string? stateRootOverride = null,
        int? portOverride = null,
        bool? lanOverride = null,
        bool? httpsOverride = null)
    {
        var opts = new HubOptions();
        var repo = string.IsNullOrWhiteSpace(repoRootOverride) ? DetectRepoRoot() : Path.GetFullPath(repoRootOverride);
        var state = string.IsNullOrWhiteSpace(stateRootOverride)
            ? Path.Combine(repo, "artifacts", "orch")
            : Path.GetFullPath(stateRootOverride);

        opts.HubDataDir = ResolveWritableHubDataDir(state);
        Directory.CreateDirectory(opts.HubDataDir);
        opts.ConfigPath = Path.Combine(opts.HubDataDir, "hub-config.json");

        // Migrate legacy config if present under artifacts\orch\hub\
        var legacyCfg = Path.Combine(state, "hub", "hub-config.json");
        var cfg = ReadConfigFile(opts.ConfigPath) ?? ReadConfigFile(legacyCfg) ?? new HubConfigData();
        cfg.RepoRoot = repo;
        cfg.StateRoot = state;
        if (string.IsNullOrWhiteSpace(cfg.HostDisplayName))
        {
            cfg.HostDisplayName = string.IsNullOrWhiteSpace(Environment.UserName) ? "Host" : Environment.UserName;
        }

        opts.Config = cfg;
        var dirty = EnsureSecrets(opts);
        if (dirty || !File.Exists(opts.ConfigPath))
        {
            opts.Save();
        }

        // Apply transient CLI overrides in memory only (never persist temporary --port into hub-config.json).
        if (portOverride is > 0 and <= 65535) cfg.Port = portOverride.Value;
        if (lanOverride.HasValue) cfg.BindLan = lanOverride.Value;
        if (httpsOverride.HasValue) cfg.HttpsEnabled = httpsOverride.Value;
        return opts;
    }

    public string GetStudioPasscode()
    {
        lock (_sync)
        {
            if (!string.IsNullOrEmpty(EphemeralPasscodeForTests)) return EphemeralPasscodeForTests;
            return _activePasscode;
        }
    }

    public string RegeneratePasscode()
    {
        lock (_sync)
        {
            var code = GenerateReadablePasscode();
            ApplyPasscodeLocked(code);
            SaveLocked();
            return code;
        }
    }

    public void SetPasscode(string passcode)
    {
        var clean = (passcode ?? string.Empty).Trim();
        if (clean.Length < 4 || clean.Length > 64)
        {
            throw new ArgumentException("Studio passcode must be 4..64 characters.", nameof(passcode));
        }
        lock (_sync)
        {
            ApplyPasscodeLocked(clean);
            SaveLocked();
        }
    }

    public bool VerifyPasscode(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        lock (_sync)
        {
            if (string.IsNullOrEmpty(Config.PasscodeSalt) || string.IsNullOrEmpty(Config.PasscodeHash))
            {
                return false;
            }
            var salt = Convert.FromBase64String(Config.PasscodeSalt);
            var expected = Convert.FromBase64String(Config.PasscodeHash);
            var actual = HashPasscode(candidate.Trim(), salt);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
    }

    public void UpdateConfig(Action<HubConfigData> mutator)
    {
        lock (_sync)
        {
            mutator(Config);
            SaveLocked();
        }
    }

    public void Save()
    {
        lock (_sync) { SaveLocked(); }
    }

    public IReadOnlyList<string> GetLanIpv4Addresses()
    {
        var ips = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (!ip.StartsWith("169.254.", StringComparison.Ordinal) && !ips.Contains(ip))
                    {
                        ips.Add(ip);
                    }
                }
            }
        }
        catch { /* best effort */ }
        return ips;
    }

    public string GetPrimaryLanUrl(bool https = false)
    {
        var ips = GetLanIpv4Addresses();
        var host = ips.Count > 0 ? ips[0] : Environment.MachineName.ToLowerInvariant();
        var scheme = https ? "https" : "http";
        var port = https ? Config.HttpsPort : Config.Port;
        return $"{scheme}://{host}:{port}";
    }

    private static bool EnsureSecrets(HubOptions opts)
    {
        var dirty = false;
        opts._signingKey = TryUnprotectBytes(opts.Config.SigningKeyProtected) ?? Array.Empty<byte>();
        if (opts._signingKey.Length != 32)
        {
            opts._signingKey = RandomNumberGenerator.GetBytes(32);
            opts.Config.SigningKeyProtected = ProtectBytes(opts._signingKey);
            dirty = true;
        }

        if (string.IsNullOrEmpty(opts.Config.PasscodeHash) || string.IsNullOrEmpty(opts.Config.PasscodeSalt))
        {
            opts.ApplyPasscodeLocked(GenerateReadablePasscode());
            dirty = true;
        }
        else
        {
            var preview = TryUnprotectBytes(opts.Config.PasscodePreviewProtected);
            opts._activePasscode = preview is { Length: > 0 } ? Encoding.UTF8.GetString(preview) : "(custom)";
        }
        return dirty;
    }

    private void ApplyPasscodeLocked(string passcode)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = HashPasscode(passcode, salt);
        Config.PasscodeSalt = Convert.ToBase64String(salt);
        Config.PasscodeHash = Convert.ToBase64String(hash);
        Config.PasscodePreviewProtected = ProtectBytes(Encoding.UTF8.GetBytes(passcode));
        _activePasscode = passcode;
    }

    private void SaveLocked()
    {
        Directory.CreateDirectory(HubDataDir);
        var json = JsonSerializer.Serialize(Config, JsonOpts);
        try
        {
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, ConfigPath, overwrite: true);
        }
        catch
        {
            File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
        }
    }

    private static HubConfigData? ReadConfigFile(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<HubConfigData>(File.ReadAllText(path, Encoding.UTF8)); }
        catch { return null; }
    }

    private static byte[] HashPasscode(string passcode, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passcode), salt, 100_000, HashAlgorithmName.SHA256, 32);

    private static string GenerateReadablePasscode()
    {
        var bytes = RandomNumberGenerator.GetBytes(6);
        var chars = new char[6];
        for (var i = 0; i < 6; i++) chars[i] = PasscodeAlphabet[bytes[i] % PasscodeAlphabet.Length];
        return new string(chars);
    }

    private static string ProtectBytes(byte[] raw)
    {
        if (!OperatingSystem.IsWindows()) return Convert.ToBase64String(raw);
        try { return Convert.ToBase64String(ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser)); }
        catch { return Convert.ToBase64String(raw); }
    }

    private static byte[]? TryUnprotectBytes(string encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        if (OperatingSystem.IsWindows())
        {
            try { return ProtectedData.Unprotect(Convert.FromBase64String(encoded), null, DataProtectionScope.CurrentUser); }
            catch { /* fall through */ }
        }
        try { return Convert.FromBase64String(encoded); }
        catch { return null; }
    }

    private static string ResolveWritableHubDataDir(string stateRoot)
    {
        // A:\Zombera\artifacts\orch carries a Deny-Delete safety ACL, and %APPDATA%/%LOCALAPPDATA%
        // can be blocked by Controlled Folder Access. A:\ZomberaTemp\orch-hub-runtime has clean
        // Authenticated Users Modify permissions with zero Deny rules for SQLite WAL & WebView2.
        if (stateRoot.StartsWith(@"A:\Zombera\artifacts", StringComparison.OrdinalIgnoreCase))
        {
            return @"A:\ZomberaTemp\orch-hub-runtime";
        }
        return Path.Combine(stateRoot, "hub");
    }

    private static string DetectRepoRoot()
    {
        if (Directory.Exists(@"A:\Zombera\scripts\orch")) return @"A:\Zombera";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "scripts", "orch"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }
}
