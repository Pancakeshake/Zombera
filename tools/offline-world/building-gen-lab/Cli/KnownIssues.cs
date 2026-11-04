using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     Optional rule-name to reason map. Empty by default; a rule listed here is EXPECTED to fail, so a
    ///     pass is reported as unexpected. The file may sit beside the exe or in the lab folder.
    /// </summary>
    public sealed class KnownIssues
    {
        private readonly Dictionary<string, string> _reasons;

        private KnownIssues(Dictionary<string, string> reasons)
        {
            _reasons = reasons;
        }

        public static KnownIssues Load(string labFolder)
        {
            var path = FindFile(labFolder);
            if (path == null)
                return new KnownIssues(new Dictionary<string, string>(StringComparer.Ordinal));
            return new KnownIssues(Parse(path));
        }

        public bool Contains(string rule) => _reasons.ContainsKey(rule);
        public string Reason(string rule) => _reasons.TryGetValue(rule, out var value) ? value : string.Empty;
        public int Count => _reasons.Count;

        private static string FindFile(string labFolder)
        {
            var beside = Path.Combine(AppContext.BaseDirectory, "known-issues.json");
            if (File.Exists(beside))
                return beside;
            var inLab = string.IsNullOrWhiteSpace(labFolder)
                ? null
                : Path.Combine(labFolder, "known-issues.json");
            if (inLab != null && File.Exists(inLab))
                return inLab;
            return null;
        }

        private static Dictionary<string, string> Parse(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("known-issues.json must be a JSON object of rule -> reason.");
            foreach (var property in document.RootElement.EnumerateObject())
                map[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ToString();
            return map;
        }
    }
}
