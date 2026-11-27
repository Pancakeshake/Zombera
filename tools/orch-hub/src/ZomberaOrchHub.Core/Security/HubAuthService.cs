using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Security;

public sealed record HubSessionIdentity(
    string UserId,
    string DisplayName,
    string CsrfToken,
    bool IsHost,
    string RemoteIp,
    long IssuedUnix);

public sealed class HubAuthService
{
    public const string SessionCookieName = "orch_hub_session";
    private const int MaxFailedAttempts = 10;
    private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);

    private readonly HubOptions _options;
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> _failedLogins = new();
    private readonly string _hostCsrfToken;

    public HubAuthService(HubOptions options)
    {
        _options = options;
        _hostCsrfToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    }

    public string HostCsrfToken => _hostCsrfToken;

    public static bool IsLoopbackRequest(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null) return true;
        if (IPAddress.IsLoopback(ip)) return true;
        return ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4());
    }

    public HubSessionIdentity? AuthenticateRequest(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
        if (ctx.Request.Cookies.TryGetValue(SessionCookieName, out var raw) && TryParseCookie(raw, ip, out var fromCookie))
        {
            return fromCookie;
        }
        if (IsLoopbackRequest(ctx))
        {
            var hostName = string.IsNullOrWhiteSpace(_options.Config.HostDisplayName) ? "Host" : _options.Config.HostDisplayName;
            return new HubSessionIdentity("host", hostName, _hostCsrfToken, true, ip, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        return null;
    }

    public bool IsRateLimited(string remoteIp)
    {
        if (!_failedLogins.TryGetValue(remoteIp, out var list)) return false;
        var cutoff = DateTimeOffset.UtcNow - RateWindow;
        lock (list)
        {
            list.RemoveAll(t => t < cutoff);
            return list.Count >= MaxFailedAttempts;
        }
    }

    public void RecordFailedLogin(string remoteIp)
    {
        var list = _failedLogins.GetOrAdd(remoteIp, _ => new List<DateTimeOffset>());
        var cutoff = DateTimeOffset.UtcNow - RateWindow;
        lock (list)
        {
            list.RemoveAll(t => t < cutoff);
            list.Add(DateTimeOffset.UtcNow);
        }
    }

    public void ClearFailedLogins(string remoteIp) => _failedLogins.TryRemove(remoteIp, out _);

    public (HubSessionIdentity Identity, string CookieValue) CreateSession(string displayName, bool isHost, string remoteIp)
    {
        var cleanName = SanitizeDisplayName(displayName);
        var uid = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var csrf = isHost ? _hostCsrfToken : Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var id = new HubSessionIdentity(uid, cleanName, csrf, isHost, remoteIp, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return (id, SignSession(id));
    }

    public bool ValidateCsrfToken(HttpContext ctx, HubSessionIdentity session)
    {
        var header = ctx.Request.Headers["X-Orch-Token"].ToString();
        if (string.IsNullOrEmpty(header)) return false;
        return FixedTimeEquals(header, session.CsrfToken)
            || (session.IsHost && FixedTimeEquals(header, _hostCsrfToken));
    }

    public bool ValidateOrigin(HttpContext ctx)
    {
        var origin = ctx.Request.Headers.Origin.ToString().Trim();
        if (string.IsNullOrEmpty(origin)) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https")) return false;

        var hostHeader = ctx.Request.Host;
        var reqPort = hostHeader.Port ?? (ctx.Request.IsHttps ? 443 : 80);
        if (uri.Port != reqPort) return false;
        return string.Equals(uri.Host, hostHeader.Host, StringComparison.OrdinalIgnoreCase);
    }

    public static string SanitizeDisplayName(string raw)
    {
        var sb = new StringBuilder(32);
        foreach (var ch in (raw ?? string.Empty).Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' or '.') sb.Append(ch);
            if (sb.Length >= 32) break;
        }
        var clean = sb.ToString().Trim();
        return string.IsNullOrEmpty(clean) ? "Teammate" : clean;
    }

    private string SignSession(HubSessionIdentity id)
    {
        var payload = JsonSerializer.Serialize(new CookiePayload(id.UserId, id.DisplayName, id.CsrfToken, id.IsHost, id.IssuedUnix));
        var payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payload));
        var sig = ComputeHmac(payloadB64);
        return payloadB64 + "." + Base64UrlEncode(sig);
    }

    private bool TryParseCookie(string raw, string remoteIp, out HubSessionIdentity identity)
    {
        identity = default!;
        var dot = raw.IndexOf('.');
        if (dot <= 0 || dot >= raw.Length - 1) return false;
        var payloadB64 = raw[..dot];
        var sigB64 = raw[(dot + 1)..];
        var actualSig = ComputeHmac(payloadB64);
        byte[] givenSig;
        try { givenSig = Base64UrlDecode(sigB64); } catch { return false; }
        if (!CryptographicOperations.FixedTimeEquals(actualSig, givenSig)) return false;

        try
        {
            var json = Encoding.UTF8.GetString(Base64UrlDecode(payloadB64));
            var p = JsonSerializer.Deserialize<CookiePayload>(json);
            if (p is null || string.IsNullOrEmpty(p.UserId) || string.IsNullOrEmpty(p.CsrfToken)) return false;
            var issued = DateTimeOffset.FromUnixTimeSeconds(p.IssuedUnix);
            if (DateTimeOffset.UtcNow - issued > SessionLifetime) return false;
            identity = new HubSessionIdentity(p.UserId, SanitizeDisplayName(p.DisplayName), p.CsrfToken, p.IsHost, remoteIp, p.IssuedUnix);
            return true;
        }
        catch { return false; }
    }

    private byte[] ComputeHmac(string payloadB64)
    {
        using var hmac = new HMACSHA256(_options.SigningKey);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        var pad = (4 - (s.Length % 4)) % 4;
        return Convert.FromBase64String(s + new string('=', pad));
    }

    private sealed record CookiePayload(string UserId, string DisplayName, string CsrfToken, bool IsHost, long IssuedUnix);
}
