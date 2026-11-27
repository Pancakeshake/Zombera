using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ZomberaOrchHub.Security;

public sealed class LocalTlsCertService
{
    private const string PfxPassword = "zombera-orch-hub-local";
    private readonly HubOptions _options;
    private readonly object _sync = new();
    private X509Certificate2? _cached;

    public LocalTlsCertService(HubOptions options) => _options = options;

    public string PfxPath => Path.Combine(_options.HubDataDir, "lan-cert.pfx");
    public string CerPath => Path.Combine(_options.HubDataDir, "lan-cert.cer");

    public X509Certificate2 GetOrCreateCertificate()
    {
        lock (_sync)
        {
            if (_cached is not null && _cached.NotAfter > DateTime.UtcNow.AddDays(14))
            {
                return _cached;
            }
            if (File.Exists(PfxPath))
            {
                try
                {
                    var loaded = X509CertificateLoader.LoadPkcs12FromFile(PfxPath, PfxPassword, X509KeyStorageFlags.Exportable);
                    if (loaded.NotAfter > DateTime.UtcNow.AddDays(14))
                    {
                        _cached = loaded;
                        EnsurePublicCer(loaded);
                        return loaded;
                    }
                    loaded.Dispose();
                }
                catch { /* regenerate below */ }
            }

            _cached = GenerateAndSaveCertificate();
            return _cached;
        }
    }

    public byte[] GetPublicCerBytes()
    {
        var cert = GetOrCreateCertificate();
        return cert.Export(X509ContentType.Cert);
    }

    public X509Certificate2 RegenerateCertificate()
    {
        lock (_sync)
        {
            _cached?.Dispose();
            _cached = GenerateAndSaveCertificate();
            return _cached;
        }
    }

    private X509Certificate2 GenerateAndSaveCertificate()
    {
        Directory.CreateDirectory(_options.HubDataDir);
        using var rsa = RSA.Create(2048);
        var host = Environment.MachineName;
        var req = new CertificateRequest($"CN=Zombera Orch Hub ({host})", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName(host);
        san.AddDnsName(host.ToLowerInvariant() + ".local");
        san.AddIpAddress(IPAddress.Loopback);
        san.AddIpAddress(IPAddress.IPv6Loopback);
        foreach (var ipText in _options.GetLanIpv4Addresses())
        {
            if (IPAddress.TryParse(ipText, out var ip)) san.AddIpAddress(ip);
        }
        req.CertificateExtensions.Add(san.Build());

        var notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
        var notAfter = notBefore.AddYears(2);
        using var rawCert = req.CreateSelfSigned(notBefore, notAfter);
        var pfxBytes = rawCert.Export(X509ContentType.Pfx, PfxPassword);
        File.WriteAllBytes(PfxPath, pfxBytes);

        var persistent = X509CertificateLoader.LoadPkcs12(pfxBytes, PfxPassword, X509KeyStorageFlags.Exportable);
        EnsurePublicCer(persistent);
        return persistent;
    }

    private void EnsurePublicCer(X509Certificate2 cert)
    {
        var cer = cert.Export(X509ContentType.Cert);
        File.WriteAllBytes(CerPath, cer);
    }
}
