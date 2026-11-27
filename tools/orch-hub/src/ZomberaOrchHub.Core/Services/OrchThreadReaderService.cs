using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed class OrchThreadReaderService
{
    private static readonly Regex ThreadNameRx = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.Compiled);
    private readonly HubOptions _options;

    public OrchThreadReaderService(HubOptions options) => _options = options;

    public bool IsValidThreadName(string? name) => !string.IsNullOrWhiteSpace(name) && ThreadNameRx.IsMatch(name);

    public JsonElement? ReadOpenDecisions()
    {
        var statePath = Path.Combine(_options.Config.StateRoot, "state.json");
        if (!File.Exists(statePath)) return null;
        try
        {
            using var fs = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("decisions", out var decs) || decs.ValueKind != JsonValueKind.Array)
            {
                return JsonDocument.Parse("[]").RootElement.Clone();
            }

            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartArray();
                foreach (var d in decs.EnumerateArray())
                {
                    var st = d.TryGetProperty("state", out var sProp) ? sProp.GetString() : "";
                    if (string.Equals(st, "open", StringComparison.OrdinalIgnoreCase))
                    {
                        d.WriteTo(w);
                    }
                }
                w.WriteEndArray();
            }
            return JsonDocument.Parse(ms.ToArray()).RootElement.Clone();
        }
        catch { return null; }
    }

    public bool IsDecisionOpenInStore(string decisionId, out string? currentState)
    {
        currentState = null;
        var statePath = Path.Combine(_options.Config.StateRoot, "state.json");
        if (!File.Exists(statePath)) return true;
        try
        {
            using var fs = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("decisions", out var decs) || decs.ValueKind != JsonValueKind.Array)
            {
                return true;
            }
            foreach (var d in decs.EnumerateArray())
            {
                var id = d.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                if (!string.Equals(id, decisionId, StringComparison.Ordinal)) continue;
                currentState = d.TryGetProperty("state", out var sProp) ? sProp.GetString() : "open";
                return string.Equals(currentState, "open", StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }
        catch { return true; }
    }

    public (bool Found, List<JsonElement> Messages) ReadLocalThreadTail(string name, int last = 100)
    {
        var take = Math.Clamp(last, 1, 500);
        var path = Path.Combine(_options.Config.StateRoot, "threads", name + ".jsonl");
        if (!File.Exists(path)) return (false, new List<JsonElement>());

        try
        {
            var rawLines = ReadLastLines(path, take + 10);
            var msgs = new List<JsonElement>(Math.Min(take, rawLines.Count));
            foreach (var line in rawLines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    msgs.Add(doc.RootElement.Clone());
                }
                catch { /* skip partial */ }
            }
            if (msgs.Count > take) msgs = msgs.GetRange(msgs.Count - take, take);
            return (true, msgs);
        }
        catch { return (false, new List<JsonElement>()); }
    }

    private static List<string> ReadLastLines(string path, int maxLines)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        const int chunkBytes = 512 * 1024;
        if (fs.Length > chunkBytes) fs.Seek(fs.Length - chunkBytes, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        var all = sr.ReadToEnd().Split('\n');
        var start = Math.Max(0, all.Length - maxLines);
        var res = new List<string>(all.Length - start);
        for (var i = start; i < all.Length; i++)
        {
            var s = all[i].Trim();
            if (s.Length > 0) res.Add(s);
        }
        return res;
    }
}
