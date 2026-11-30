using System.Security.Cryptography.X509Certificates;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class ClaudeSessionAndTlsTests
{
    [Fact]
    public void ClaudeSessionReader_ParsesTitleChecklistSubagentsAndActiveTool()
    {
        var dir = Path.Combine(Path.GetTempPath(), "orch-hub-sess-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var sessionId = "abc12345-6789-4000-8000-000000000001";
            var jsonlPath = Path.Combine(dir, sessionId + ".jsonl");
            var lines = new[]
            {
                "{\"type\":\"custom-title\",\"customTitle\":\"Prop conversion catalog coverage\"}",
                "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"mcp__ccd_turn__update_plan\",\"input\":{\"items\":[{\"content\":\"Scan catalog\",\"status\":\"completed\"},{\"content\":\"Match FBX renders\",\"status\":\"in_progress\"}]}}]}}",
                "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"Matching 25 deferred props against Game_Ready.\"},{\"type\":\"tool_use\",\"name\":\"Bash\",\"input\":{\"command\":\"python match_props.py\"}}]}}"
            };
            File.WriteAllLines(jsonlPath, lines);

            var subDir = Path.Combine(dir, sessionId, "subagents");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "agent-1.jsonl"), "{}\n");

            var reader = new ClaudeSessionReaderService { SessionsDirectory = dir };
            var live = reader.GetLiveSessions(8, 45, 0);

            Assert.Single(live);
            var s = live[0];
            Assert.Equal("Prop conversion catalog coverage", s.Title);
            Assert.Equal("Running", s.Status);
            Assert.True(s.Running);
            Assert.Equal(1, s.ActiveSubagents);
            Assert.Contains("Bash: python match_props.py", s.ActiveTool);
            Assert.Equal(2, s.Checklist.Count);
            Assert.Equal("completed", s.Checklist[0].Status);
            Assert.Equal("in_progress", s.Checklist[1].Status);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ClaudeSessionReader_BuildsLeadSubChatAndSubagentFamilyTree()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "orch-hub-tree-" + Guid.NewGuid().ToString("N")[..8]);
        var sessDir = Path.Combine(rootDir, "sessions");
        var deskDir = Path.Combine(rootDir, "desktop");
        Directory.CreateDirectory(sessDir);
        Directory.CreateDirectory(deskDir);
        try
        {
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var leadCli = "504c75aa-5b38-4cb3-8c52-c2c149d1794c";
            var childCli = "f557c078-5ded-42eb-8c51-6c55a01e950e";
            var grandCli = "b2f4a34c-f674-4f2f-827b-f3423d072e45";

            File.WriteAllText(Path.Combine(deskDir, "local_lead.json"),
                $"{{\"sessionId\":\"local_lead\",\"cliSessionId\":\"{leadCli}\",\"cwd\":\"A:\\\\Zombera\",\"title\":\"2d/3d offline World Builder Lab\",\"isArchived\":false,\"lineageDetached\":true,\"lastActivityAt\":{nowMs},\"spawnedFrom\":{{\"sessionId\":\"local_old\"}},\"postTurnSummary\":{{\"status_category\":\"blocked\",\"status_detail\":\"paused all sessions; waiting on resume\",\"needs_action\":\"resume sessions\"}}}}");
            File.WriteAllText(Path.Combine(deskDir, "local_child.json"),
                $"{{\"sessionId\":\"local_child\",\"cliSessionId\":\"{childCli}\",\"cwd\":\"A:\\\\Zombera\",\"title\":\"WB lab P20: road network\",\"isArchived\":false,\"lastActivityAt\":{nowMs - 5000},\"spawnedFrom\":{{\"sessionId\":\"local_lead\"}},\"postTurnSummary\":{{\"status_category\":\"review_ready\",\"status_detail\":\"P2 done: wired poles 96%\"}}}}");
            File.WriteAllText(Path.Combine(deskDir, "local_grand.json"),
                $"{{\"sessionId\":\"local_grand\",\"cliSessionId\":\"{grandCli}\",\"cwd\":\"A:\\\\Zombera\",\"title\":\"WB lab optimisation\",\"isArchived\":false,\"lastActivityAt\":{nowMs - 9000},\"spawnedFrom\":{{\"sessionId\":\"local_child\"}},\"postTurnSummary\":{{\"status_category\":\"completed\",\"status_detail\":\"selftest passed\"}}}}");
            File.WriteAllText(Path.Combine(deskDir, "local_archived.json"),
                $"{{\"sessionId\":\"local_arch\",\"cliSessionId\":\"00000000-0000-0000-0000-000000000000\",\"cwd\":\"A:\\\\Zombera\",\"title\":\"Archived chat\",\"isArchived\":true,\"lastActivityAt\":{nowMs},\"spawnedFrom\":{{\"sessionId\":\"local_lead\"}}}}");

            var subDir = Path.Combine(sessDir, childCli, "subagents");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "agent-sub1.meta.json"),
                "{\"agentType\":\"Explore\",\"description\":\"Dig street edge geometry code\",\"model\":\"sonnet\",\"finished\":false}");
            File.WriteAllText(Path.Combine(subDir, "agent-sub1.jsonl"),
                "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Read\",\"input\":{\"file_path\":\"Assets/Road.cs\"}}]}}\n");

            var reader = new ClaudeSessionReaderService
            {
                SessionsDirectory = sessDir,
                DesktopSessionsDirectory = deskDir
            };
            var trees = reader.GetSessionTrees(10, 0);

            Assert.Single(trees);
            var lead = trees[0];
            Assert.Equal("2d/3d offline World Builder Lab", lead.Title);
            Assert.Equal("Blocked", lead.Status);
            Assert.Contains("paused all sessions", lead.Doing);
            Assert.Equal("resume sessions", lead.NeedsAction);
            Assert.Single(lead.Children);

            var child = lead.Children[0];
            Assert.Equal("WB lab P20: road network", child.Title);
            Assert.True(child.Running);
            Assert.Single(child.Subagents);
            Assert.Equal("Dig street edge geometry code", child.Subagents[0].Description);
            Assert.Equal("Explore", child.Subagents[0].AgentType);
            Assert.Contains("Read: Assets/Road.cs", child.Subagents[0].Doing);
            Assert.Single(child.Children);
            Assert.Equal("WB lab optimisation", child.Children[0].Title);
        }
        finally
        {
            try { Directory.Delete(rootDir, true); } catch { }
        }
    }

    [Fact]
    public void LocalTlsCertService_GeneratesValidSelfSignedLanCertificateWithSans()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "orch-hub-tls-" + Guid.NewGuid().ToString("N")[..8]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        try
        {
            var opts = HubOptions.LoadOrCreate(tempRoot, stateRoot);
            var tls = new LocalTlsCertService(opts);
            var cert = tls.GetOrCreateCertificate();

            Assert.True(cert.HasPrivateKey);
            Assert.True(cert.NotAfter > DateTime.UtcNow.AddMonths(12));
            var cerBytes = tls.GetPublicCerBytes();
            Assert.True(cerBytes.Length > 200);
            Assert.True(File.Exists(tls.CerPath));

            using var pub = X509CertificateLoader.LoadCertificate(cerBytes);
            Assert.Contains("Zombera Orch Hub", pub.Subject);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
