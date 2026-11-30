using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace ZomberaOrchHub.Tests;

public sealed class HubAuthTests
{
    [Fact]
    public async Task Localhost_AutoAuthenticatesAsHost_AndInjectsHubGlobals()
    {
        await using var hub = await TestHubHost.CreateAsync();
        var res = await hub.Client.GetAsync("http://127.0.0.1:8790/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("window.__ORCH_CTRL__=", html);
        Assert.Contains("window.__ORCH_USER__=", html);
        Assert.Contains("\"isHost\":true", html);
        Assert.Contains("/hub/hub-client.js", html);
        Assert.Contains("/manifest.webmanifest", html);
    }

    [Fact]
    public async Task LanClient_Unauthenticated_RedirectsPageAndReturns401OnApi()
    {
        await using var hub = await TestHubHost.CreateAsync();

        using var pageReq = new HttpRequestMessage(HttpMethod.Get, "http://192.168.1.10:8790/");
        pageReq.Headers.Add("X-Test-Remote-Ip", "192.168.1.42");
        var pageRes = await hub.Client.SendAsync(pageReq);
        Assert.Equal(HttpStatusCode.Redirect, pageRes.StatusCode);
        Assert.Equal("/login", pageRes.Headers.Location?.ToString());

        using var apiReq = new HttpRequestMessage(HttpMethod.Get, "http://192.168.1.10:8790/api/state");
        apiReq.Headers.Add("X-Test-Remote-Ip", "192.168.1.42");
        var apiRes = await hub.Client.SendAsync(apiReq);
        Assert.Equal(HttpStatusCode.Unauthorized, apiRes.StatusCode);
    }

    [Fact]
    public async Task LanClient_LoginFlow_EnforcesCsrfAndOriginChecks()
    {
        await using var hub = await TestHubHost.CreateAsync("STUDIO9");
        var (cookie, csrf) = await hub.LoginLanUserAsync("192.168.1.42", "Alex", "STUDIO9");
        Assert.False(string.IsNullOrEmpty(csrf));

        // Missing CSRF token -> 403
        using var noTok = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/action")
        {
            Content = JsonContent.Create(new { action = "pause" })
        };
        noTok.Headers.Add("X-Test-Remote-Ip", "192.168.1.42");
        noTok.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Forbidden, (await hub.Client.SendAsync(noTok)).StatusCode);

        // Foreign Origin -> 403
        using var badOrig = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/action")
        {
            Content = JsonContent.Create(new { action = "pause" })
        };
        badOrig.Headers.Add("X-Test-Remote-Ip", "192.168.1.42");
        badOrig.Headers.Add("Cookie", cookie);
        badOrig.Headers.Add("X-Orch-Token", csrf);
        badOrig.Headers.Add("Origin", "http://evil.example:8790");
        Assert.Equal(HttpStatusCode.Forbidden, (await hub.Client.SendAsync(badOrig)).StatusCode);

        // Valid LAN Origin + CSRF token -> 200
        using var good = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/action")
        {
            Content = JsonContent.Create(new { action = "pause" })
        };
        good.Headers.Add("X-Test-Remote-Ip", "192.168.1.42");
        good.Headers.Add("Cookie", cookie);
        good.Headers.Add("X-Orch-Token", csrf);
        good.Headers.Add("Origin", "http://192.168.1.10:8790");
        Assert.Equal(HttpStatusCode.OK, (await hub.Client.SendAsync(good)).StatusCode);
    }

    [Fact]
    public async Task LanLogin_RateLimitsAfterTenWrongPasscodes()
    {
        await using var hub = await TestHubHost.CreateAsync("RIGHT1");
        for (var i = 0; i < 10; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/auth/login")
            {
                Content = JsonContent.Create(new { displayName = "Mallory", passcode = "WRONG" })
            };
            req.Headers.Add("X-Test-Remote-Ip", "192.168.1.99");
            Assert.Equal(HttpStatusCode.Unauthorized, (await hub.Client.SendAsync(req)).StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/auth/login")
        {
            Content = JsonContent.Create(new { displayName = "Mallory", passcode = "RIGHT1" })
        };
        blocked.Headers.Add("X-Test-Remote-Ip", "192.168.1.99");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await hub.Client.SendAsync(blocked)).StatusCode);
    }
}
