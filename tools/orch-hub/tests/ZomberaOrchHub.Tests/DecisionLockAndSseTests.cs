using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Storage;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Tests;

public sealed class DecisionLockAndSseTests
{
    [Fact]
    public async Task ConcurrentTeammatesAnsweringSameDecision_OneWinsSecondGets409_AndBroadcastsEvent()
    {
        await using var hub = await TestHubHost.CreateAsync();
        hub.FakeBridge.Handler = async (action, body, actor, ct) =>
        {
            await Task.Delay(80, ct);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { ok = true, action, actor }));
            return new BridgeResponse(true, 200, doc.RootElement.Clone());
        };

        var broadcaster = hub.App.Services.GetRequiredService<HubEventBroadcaster>();
        var (subId, reader) = broadcaster.Subscribe();

        var alex = await hub.LoginLanUserAsync("192.168.1.42", "Alex");
        var sam = await hub.LoginLanUserAsync("192.168.1.43", "Sam");

        Task<HttpResponseMessage> SendAnswer(string ip, string cookie, string csrf, string words)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/action")
            {
                Content = JsonContent.Create(new { action = "decide-answer", id = "ask-test-1", words })
            };
            req.Headers.Add("X-Test-Remote-Ip", ip);
            req.Headers.Add("Cookie", cookie);
            req.Headers.Add("X-Orch-Token", csrf);
            return hub.Client.SendAsync(req);
        }

        var results = await Task.WhenAll(
            SendAnswer("192.168.1.42", alex.Cookie, alex.CsrfToken, "Option A"),
            SendAnswer("192.168.1.43", sam.Cookie, sam.CsrfToken, "Option B"));

        var statuses = results.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray();
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, statuses);

        var conflictBody = await results.First(r => r.StatusCode == HttpStatusCode.Conflict).Content.ReadAsStringAsync();
        Assert.Contains("decision_already_resolved", conflictBody);

        // SSE broadcaster received decision-updated event immediately
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var gotDecisionEvt = false;
        while (await reader.WaitToReadAsync(cts.Token))
        {
            if (reader.TryRead(out var ev) && ev.EventName == "decision-updated")
            {
                gotDecisionEvt = true;
                break;
            }
        }
        broadcaster.Unsubscribe(subId);
        Assert.True(gotDecisionEvt);

        // Audit store recorded both 200 and 409 entries
        var audit = hub.App.Services.GetRequiredService<HubAuditStore>().ReadRecent(20);
        Assert.Contains(audit, a => a.Action == "decide-answer" && a.StatusCode == 200);
        Assert.Contains(audit, a => a.Action == "decide-answer" && a.StatusCode == 409);
    }
}
