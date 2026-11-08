// McpToolState.cs - read and flip the IvanMurzak Unity MCP tool set for `orch mcp`.
// Compiles in memory through `unity command run_script`; it lives outside Assets/ on purpose.
// The only writes are the live record and - for Apply - the plugin's own Save(). It never reads
// or writes the plugin config file and never enters play mode.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static class McpToolState
{
    private const string AlwaysOnTool = "tool-set-enabled-state";
    private const string OkPrefix = "MCP_OK ";
    private const string BlockedPrefix = "MCP_BLOCKED reason=";

    // Dump is read-only: it enables nothing and never calls Save().
    public static string Dump(string livePath)
    {
        try
        {
            string problem = CheckPath(livePath, "live-path");
            if (problem != null) return BlockedPrefix + problem;
            var plugin = com.IvanMurzak.Unity.MCP.UnityMcpPluginEditor.Instance;
            if (plugin == null) return BlockedPrefix + "no-plugin";
            var manager = plugin.Tools;
            if (manager == null) return BlockedPrefix + "no-tool-manager";
            var tools = manager.GetAllTools();
            if (tools == null) return BlockedPrefix + "no-tools";

            int total = 0;
            int enabled = 0;
            long enabledTokens = 0;
            long allTokens = 0;
            StringBuilder rows = new StringBuilder();
            foreach (var tool in tools)
            {
                if (tool == null) continue;
                string name = tool.Name ?? "";
                bool isEnabled = manager.IsToolEnabled(name);
                long tokenCount = tool.TokenCount;
                string description = tool.Description;
                int descriptionChars = description == null ? 0 : description.Length;
                int schemaChars = 0;
                var schema = tool.InputSchema;
                if (schema != null) schemaChars = schema.ToJsonString().Length;

                allTokens += tokenCount;
                if (isEnabled)
                {
                    enabled++;
                    enabledTokens += tokenCount;
                }
                if (total > 0) rows.Append(',');
                rows.Append("{\"name\":\"").Append(Escape(name))
                    .Append("\",\"enabled\":").Append(isEnabled ? "true" : "false")
                    .Append(",\"tokenCount\":").Append(tokenCount)
                    .Append(",\"descriptionChars\":").Append(descriptionChars)
                    .Append(",\"inputSchemaChars\":").Append(schemaChars)
                    .Append('}');
                total++;
            }

            string json = "{\"utc\":\"" + UtcNow() + "\""
                + ",\"total\":" + total
                + ",\"enabled\":" + enabled
                + ",\"enabledTokens\":" + enabledTokens
                + ",\"allTokens\":" + allTokens
                + ",\"tools\":[" + rows.ToString() + "]}";
            string directory = Path.GetDirectoryName(Path.GetFullPath(livePath));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(livePath, json, new UTF8Encoding(false));

            return OkPrefix + "total=" + total + " enabled=" + enabled
                + " enabledTokens=" + enabledTokens + " allTokens=" + allTokens;
        }
        catch (Exception ex)
        {
            return BlockedPrefix + "exception " + ex.GetType().Name + ": " + ex.Message;
        }
    }

    // Apply reads the flat desired.json shape, flips only the tools whose state differs, saves once,
    // then records the live result. tool-set-enabled-state is never disabled.
    public static string Apply(string desiredPath, string livePath)
    {
        try
        {
            string problem = CheckPath(desiredPath, "desired-path");
            if (problem != null) return BlockedPrefix + problem;
            problem = CheckPath(livePath, "live-path");
            if (problem != null) return BlockedPrefix + problem;
            if (!File.Exists(desiredPath)) return BlockedPrefix + "no-desired-file";

            var plugin = com.IvanMurzak.Unity.MCP.UnityMcpPluginEditor.Instance;
            if (plugin == null) return BlockedPrefix + "no-plugin";
            var manager = plugin.Tools;
            if (manager == null) return BlockedPrefix + "no-tool-manager";
            var tools = manager.GetAllTools();
            if (tools == null) return BlockedPrefix + "no-tools";

            string text = File.ReadAllText(desiredPath, new UTF8Encoding(false));
            string mode = ReadString(text, "mode");
            if (mode != "only" && mode != "all") return BlockedPrefix + "bad-mode";
            var requested = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ReadStringArray(text, "enable"))
            {
                if (!string.IsNullOrEmpty(id)) requested.Add(id);
            }

            var existing = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tool in tools)
            {
                if (tool != null) existing.Add(tool.Name ?? "");
            }

            int changed = 0;
            foreach (var tool in tools)
            {
                if (tool == null) continue;
                string name = tool.Name ?? "";
                bool want = mode == "all" || requested.Contains(name);
                if (name == AlwaysOnTool) want = true;
                if (want == manager.IsToolEnabled(name)) continue;
                manager.SetToolEnabled(name, want);
                changed++;
            }
            if (changed > 0) plugin.Save();

            var unknown = new List<string>();
            if (mode == "only")
            {
                foreach (string id in requested)
                {
                    if (!existing.Contains(id)) unknown.Add(id);
                }
            }

            string dump = Dump(livePath);
            if (!dump.StartsWith(OkPrefix, StringComparison.Ordinal)) return dump;
            return OkPrefix + "changed=" + changed + " unknown=" + string.Join(",", unknown.ToArray())
                + " " + dump.Substring(OkPrefix.Length);
        }
        catch (Exception ex)
        {
            return BlockedPrefix + "exception " + ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static string CheckPath(string path, string label)
    {
        if (string.IsNullOrEmpty(path)) return label + "-empty";
        if (!Path.IsPathRooted(path)) return label + "-relative";
        string full;
        string assets;
        try
        {
            full = Path.GetFullPath(path);
            assets = Path.GetFullPath(Application.dataPath).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return label + "-bad";
        }
        if (full.Equals(assets, StringComparison.OrdinalIgnoreCase)) return label + "-under-assets";
        string underAssets = assets + Path.DirectorySeparatorChar;
        if (full.StartsWith(underAssets, StringComparison.OrdinalIgnoreCase)) return label + "-under-assets";
        return null;
    }

    private static string UtcNow()
    {
        return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    }

    private static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        StringBuilder sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static int FindKey(string text, string key)
    {
        string needle = "\"" + key + "\"";
        bool inString = false;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"')
            {
                if (!inString && MatchesAt(text, i, needle)) return i;
                inString = !inString;
                i++;
                continue;
            }
            if (inString && c == '\\') i += 2;
            else i++;
        }
        return -1;
    }

    private static bool MatchesAt(string text, int index, string needle)
    {
        if (index + needle.Length > text.Length) return false;
        return string.CompareOrdinal(text, index, needle, 0, needle.Length) == 0;
    }

    private static string ReadString(string text, string key)
    {
        int i = FindKey(text, key);
        if (i < 0) return null;
        i = text.IndexOf(':', i);
        if (i < 0) return null;
        i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length || text[i] != '"') return null;
        return ReadQuoted(text, ref i);
    }

    private static List<string> ReadStringArray(string text, string key)
    {
        var result = new List<string>();
        int i = FindKey(text, key);
        if (i < 0) return result;
        i = text.IndexOf(':', i);
        if (i < 0) return result;
        i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length || text[i] != '[') return result;
        i++;
        while (i < text.Length)
        {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ',')) i++;
            if (i >= text.Length || text[i] == ']') break;
            if (text[i] != '"') break;
            result.Add(ReadQuoted(text, ref i));
        }
        return result;
    }

    private static string ReadQuoted(string text, ref int index)
    {
        var sb = new StringBuilder();
        if (index >= text.Length || text[index] != '"') return "";
        index++;
        while (index < text.Length)
        {
            char c = text[index++];
            if (c == '"') break;
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }
            if (index >= text.Length) break;
            char escaped = text[index++];
            if (escaped == 'n') sb.Append('\n');
            else if (escaped == 'r') sb.Append('\r');
            else if (escaped == 't') sb.Append('\t');
            else if (escaped == 'b') sb.Append('\b');
            else if (escaped == 'f') sb.Append('\f');
            else if (escaped == 'u') AppendUnicode(text, sb, ref index);
            else sb.Append(escaped);
        }
        return sb.ToString();
    }

    private static void AppendUnicode(string text, StringBuilder sb, ref int index)
    {
        if (index + 4 > text.Length) return;
        int value;
        if (!int.TryParse(text.Substring(index, 4), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out value)) return;
        sb.Append((char)value);
        index += 4;
    }
}
#endif
