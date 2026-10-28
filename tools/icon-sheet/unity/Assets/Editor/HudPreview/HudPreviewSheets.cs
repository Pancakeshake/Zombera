using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Zombera.Editor.HudPreview
{
    /// <summary>The manifest wrapper JsonUtility reads. Field names are the JSON keys.</summary>
    [Serializable]
    public sealed class HudSheetManifest
    {
        public HudSheetEntry[] sheets;
        public string[] derived;
    }

    /// <summary>One entry of <c>sheets.json</c>, without its inline names map.</summary>
    [Serializable]
    public sealed class HudSheetEntry
    {
        public string path;
        public string stem;
        public string prefix;
        public string namesFile;
        public string subrectsFile;
    }

    /// <summary>One sheet after parsing: metadata plus the inline names map's object body.</summary>
    internal sealed class HudSheetSpec
    {
        public string path;
        public string stem;
        public string prefix;
        public string namesFile;
        public string subrectsFile;
        public string inlineNamesBody;
    }

    /// <summary>One named sub-rectangle from a sheet's subrects file, in top-down pixels.</summary>
    internal sealed class HudSubrect
    {
        public string Name;
        public int XTop;
        public int YTop;
        public int W;
        public int H;
    }

    /// <summary>One entry of the offline <c>rects.json</c>, whose keys this tool also writes.</summary>
    internal sealed class HudOfflineRect
    {
        public int Index;
        public int XTop;
        public int YTop;
        public int W;
        public int H;
    }

    /// <summary>
    ///     Reads <c>tools/icon-sheet/sheets.json</c>, plus the per-sheet names and subrects files it points at.
    /// </summary>
    /// <remarks>
    ///     JsonUtility CANNOT READ A DICTIONARY AT ALL, and a names map is one. The manifest's fixed-shape fields
    ///     therefore go through JsonUtility, while each entry's <c>names</c> object - and every
    ///     <c>{"digits": "Name"}</c> pair inside it or inside a <c>tiles</c> object - is read by the same hand-rolled
    ///     scanner this tool already used for <c>names.json</c>. The sheets array is split into one object body per
    ///     entry first, so an inline map is never confused with an earlier sheet's map.
    /// </remarks>
    internal static class HudPreviewSheets
    {
        private static readonly Regex NamePair = new Regex("\"(\\d+)\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        private static readonly Regex SubrectPair =
            new Regex("\"([^\"]+)\"\\s*:\\s*\\[\\s*(-?\\d+)\\s*,\\s*(-?\\d+)\\s*,\\s*(-?\\d+)\\s*,\\s*(-?\\d+)\\s*\\]",
                RegexOptions.Compiled);

        /// <summary>One entry of the offline <c>rects.json</c>, whose keys this tool also writes.</summary>
        private static readonly Regex OfflineEntry =
            new Regex(
                "\"index\"\\s*:\\s*(\\d+)\\s*,\\s*\"xTop\"\\s*:\\s*(-?\\d+)\\s*,\\s*\"yTop\"\\s*:\\s*(-?\\d+)"
                + "\\s*,\\s*\"w\"\\s*:\\s*(-?\\d+)\\s*,\\s*\"h\"\\s*:\\s*(-?\\d+)",
                RegexOptions.Compiled);

        /// <summary>Parses every sheet in the manifest, throwing if the manifest itself is unusable.</summary>
        public static List<HudSheetSpec> Read()
        {
            var full = HudPreviewPaths.Full(HudPreviewPaths.SheetsFile);
            if (!File.Exists(full))
                throw new FileNotFoundException("The sheet manifest is not at '" + full + "'.", full);

            var text = File.ReadAllText(full);
            var manifest = JsonUtility.FromJson<HudSheetManifest>(text);
            if (manifest == null || manifest.sheets == null || manifest.sheets.Length == 0)
                throw new InvalidDataException("Could not parse any sheets from '" + full + "'.");

            var bodies = SplitObjects(ArrayBody(text, "sheets"));
            if (bodies.Count != manifest.sheets.Length)
                throw new InvalidDataException("'" + full + "' lists " + manifest.sheets.Length
                                               + " sheets but its 'sheets' array has " + bodies.Count + " objects.");

            var specs = new List<HudSheetSpec>(manifest.sheets.Length);
            for (var i = 0; i < manifest.sheets.Length; i++)
                specs.Add(ToSpec(manifest.sheets[i], bodies[i], full));

            return specs;
        }

        /// <summary>
        ///     Reads the top-level <c>derived</c> list: sprite names copied from the offline
        ///     <c>named_all/</c> output instead of being cut from a sheet.
        /// </summary>
        public static List<string> ReadDerived(List<string> errors)
        {
            var full = HudPreviewPaths.Full(HudPreviewPaths.SheetsFile);
            if (!File.Exists(full))
                throw new FileNotFoundException("The sheet manifest is not at '" + full + "'.", full);

            var manifest = JsonUtility.FromJson<HudSheetManifest>(File.ReadAllText(full));
            if (manifest == null || manifest.derived == null || manifest.derived.Length == 0)
            {
                errors.Add("'" + HudPreviewPaths.SheetsFile + "' has no 'derived' array");
                return new List<string>();
            }

            return new List<string>(manifest.derived);
        }

        private static HudSheetSpec ToSpec(HudSheetEntry entry, string body, string manifest)
        {
            if (entry == null || string.IsNullOrEmpty(entry.path) || string.IsNullOrEmpty(entry.stem))
                throw new InvalidDataException("Every entry in '" + manifest
                                               + "' needs a non-empty 'path' and 'stem'.");

            return new HudSheetSpec
            {
                path = entry.path,
                stem = entry.stem,
                prefix = entry.prefix ?? string.Empty,
                namesFile = entry.namesFile,
                subrectsFile = entry.subrectsFile,
                inlineNamesBody = ObjectBody(body, "names") ?? "{}"
            };
        }

        // ------------------------------------------------------------------ names and subrects

        /// <summary>Returns tile index to name for one sheet, merging a names file with its inline map.</summary>
        public static Dictionary<int, string> ReadNames(HudSheetSpec sheet, List<string> errors)
        {
            var names = new Dictionary<int, string>();
            if (!string.IsNullOrEmpty(sheet.namesFile))
                AddNames(names, ReadTilesObject(sheet.namesFile, errors), sheet.namesFile, errors);

            // Inline names are applied last, so a sheet can override a shared names file.
            AddNames(names, sheet.inlineNamesBody, sheet.stem + " names", errors);
            return names;
        }

        private static string ReadTilesObject(string projectRelative, List<string> errors)
        {
            var full = HudPreviewPaths.Full(projectRelative);
            if (!File.Exists(full))
            {
                errors.Add("names file missing at " + full);
                return null;
            }

            var body = ObjectBody(File.ReadAllText(full), "tiles");
            if (body == null) errors.Add(projectRelative + " has no 'tiles' object");
            return body;
        }

        private static void AddNames(Dictionary<int, string> names, string body, string origin, List<string> errors)
        {
            if (string.IsNullOrEmpty(body)) return;

            foreach (Match match in NamePair.Matches(body))
            {
                var index = ParseInt(match.Groups[1].Value);
                var name = match.Groups[2].Value;
                string previous;
                if (names.TryGetValue(index, out previous) && !string.Equals(previous, name, StringComparison.Ordinal))
                    errors.Add(origin + " maps index " + index + " to both '" + previous + "' and '" + name
                               + "' - using the latter");
                names[index] = name;
            }
        }

        /// <summary>Returns the sheet's subrects, or an empty list when it does not declare a subrects file.</summary>
        public static List<HudSubrect> ReadSubrects(HudSheetSpec sheet, List<string> errors)
        {
            var rects = new List<HudSubrect>();
            if (string.IsNullOrEmpty(sheet.subrectsFile)) return rects;

            var full = HudPreviewPaths.Full(sheet.subrectsFile);
            if (!File.Exists(full))
            {
                errors.Add("subrects file missing at " + full);
                return rects;
            }

            foreach (Match match in SubrectPair.Matches(File.ReadAllText(full)))
            {
                rects.Add(new HudSubrect
                {
                    Name = match.Groups[1].Value,
                    XTop = ParseInt(match.Groups[2].Value),
                    YTop = ParseInt(match.Groups[3].Value),
                    W = ParseInt(match.Groups[4].Value),
                    H = ParseInt(match.Groups[5].Value)
                });
            }

            if (rects.Count == 0) errors.Add(sheet.subrectsFile + " contained no rects");
            return rects;
        }

        // ------------------------------------------------------------------ offline comparison input

        /// <summary>
        ///     Reads the offline cut's fixed-shape entries. A scan, not JsonUtility, because this comparison is the
        ///     verification and a serializer that quietly returns nothing would turn a real mismatch into "unreadable".
        /// </summary>
        public static List<HudOfflineRect> ReadOfflineRects(string full, List<string> errors)
        {
            List<HudOfflineRect> entries;
            try
            {
                entries = new List<HudOfflineRect>();
                foreach (Match match in OfflineEntry.Matches(File.ReadAllText(full)))
                {
                    entries.Add(new HudOfflineRect
                    {
                        Index = ParseInt(match.Groups[1].Value),
                        XTop = ParseInt(match.Groups[2].Value),
                        YTop = ParseInt(match.Groups[3].Value),
                        W = ParseInt(match.Groups[4].Value),
                        H = ParseInt(match.Groups[5].Value)
                    });
                }
            }
            catch (Exception e)
            {
                errors.Add("could not parse " + full + ": " + e.Message);
                return null;
            }

            return entries.Count == 0 ? null : entries;
        }

        // ------------------------------------------------------------------ brace matching

        /// <summary>Returns the text of one JSON object, brace-matched, so a dictionary can be read without a parser.</summary>
        private static string ObjectBody(string text, string key)
        {
            return ContainerBody(text, key, '{', '}');
        }

        /// <summary>Returns the text of one JSON array, bracket-matched, for the manifest's list of sheets.</summary>
        private static string ArrayBody(string text, string key)
        {
            return ContainerBody(text, key, '[', ']');
        }

        /// <summary>
        ///     Finds one named container and its matching close, ignoring delimiters inside strings.
        /// </summary>
        /// <remarks>
        ///     Deliberately not a general JSON parser: it locates the key, then walks one container. That is all the
        ///     manifest and the names files need, and it keeps the names maps independent of JsonUtility dictionaries.
        /// </remarks>
        private static string ContainerBody(string text, string key, char open, char close)
        {
            var keyAt = text.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (keyAt < 0) return null;

            var start = text.IndexOf(open, keyAt);
            if (start < 0) return null;

            return FindClose(text, start, open, close);
        }

        /// <summary>Returns the substring from <paramref name="start" /> through its matching close delimiter.</summary>
        private static string FindClose(string text, int start, char open, char close)
        {
            var depth = 0;
            var inString = false;
            for (var i = start; i < text.Length; i++)
            {
                if (IsQuote(text, i)) inString = !inString;
                if (inString) continue;

                var c = text[i];
                if (c == open)
                {
                    depth++;
                    continue;
                }

                if (c != close) continue;

                depth--;
                if (depth == 0) return text.Substring(start, i - start + 1);
            }

            return null;
        }

        private static bool IsQuote(string text, int index)
        {
            return text[index] == '"' && (index == 0 || text[index - 1] != '\\');
        }

        /// <summary>Splits a JSON array body into its top-level object bodies, in file order.</summary>
        private static List<string> SplitObjects(string arrayBody)
        {
            var objects = new List<string>();
            if (string.IsNullOrEmpty(arrayBody)) return objects;

            var searchFrom = 0;
            while (true)
            {
                var start = arrayBody.IndexOf('{', searchFrom);
                if (start < 0) break;

                var body = FindClose(arrayBody, start, '{', '}');
                if (body == null) break;

                objects.Add(body);
                searchFrom = start + body.Length;
            }

            return objects;
        }

        private static int ParseInt(string value)
        {
            int parsed;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }
    }
}
