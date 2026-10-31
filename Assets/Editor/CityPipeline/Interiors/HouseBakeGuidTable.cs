// Pure parser and text builders for the pinned house GUID table. No Unity types and no #if UNITY_EDITOR, so the
// offline house tests link this file directly: the table decides which GUIDs (and which prefab root fileID) a
// fresh checkout must mint before a bake, and the shell text here is exactly what the editor writer puts on disk.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.City.Editor.Interiors
{
    /// <summary>One pinned-guids.tsv row: a source prefab's plan and proxy identity.</summary>
    public sealed class HouseBakeGuidRow
    {
        public HouseBakeGuidRow(
            string sourceGuid, string name, string planGuid, string proxyGuid, long proxyRootFileId)
        {
            SourceGuid = sourceGuid;
            Name = name;
            PlanGuid = planGuid;
            ProxyGuid = proxyGuid;
            ProxyRootFileId = proxyRootFileId;
        }

        public string SourceGuid { get; }

        public string Name { get; }

        public string PlanGuid { get; }

        public string ProxyGuid { get; }

        public long ProxyRootFileId { get; }
    }

    /// <summary>Parses <c>tools/house-bake/pinned-guids.tsv</c> and builds the shells a fresh checkout needs.</summary>
    public static class HouseBakeGuidTable
    {
        private const int ColumnCount = 5;
        private const string HeaderFirstColumn = "sourceGuid";
        private const string LowerHexDigits = "0123456789abcdef";
        private const string PlanType =
            "Zombera.World.City::Zombera.World.City.Interiors.HousePlanAsset";

        /// <summary>Rows keyed by source GUID; <paramref name="error" /> names the first bad line.</summary>
        public static Dictionary<string, HouseBakeGuidRow> Parse(IEnumerable<string> lines, out string error)
        {
            error = null;
            if (lines == null)
            {
                error = "line 0: no table lines";
                return null;
            }

            var rows = new Dictionary<string, HouseBakeGuidRow>(StringComparer.Ordinal);
            var seenGuids = new HashSet<string>(StringComparer.Ordinal);
            var headerSeen = false;
            var lineNumber = 0;
            foreach (var rawLine in lines)
            {
                lineNumber++;
                var line = rawLine == null ? string.Empty : rawLine.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var columns = line.Split('\t');
                if (!headerSeen)
                {
                    headerSeen = true;
                    if (string.Equals(columns[0], HeaderFirstColumn, StringComparison.Ordinal))
                        continue;
                }

                if (!TryParseRow(columns, lineNumber, seenGuids, out var row, out error))
                    return null;

                rows[row.SourceGuid] = row;
            }

            return rows;
        }

        /// <summary>The minimal plan asset text: header and identity only, so the bake sees "no chunks", not "fresh".</summary>
        public static string BuildPlanShell(string assetName, string scriptGuid)
        {
            var text = new StringBuilder();
            text.Append("%YAML 1.1\n");
            text.Append("%TAG !u! tag:unity3d.com,2011:\n");
            text.Append("--- !u!114 &11400000\n");
            text.Append("MonoBehaviour:\n");
            text.Append("  m_ObjectHideFlags: 0\n");
            text.Append("  m_CorrespondingSourceObject: {fileID: 0}\n");
            text.Append("  m_PrefabInstance: {fileID: 0}\n");
            text.Append("  m_PrefabAsset: {fileID: 0}\n");
            text.Append("  m_GameObject: {fileID: 0}\n");
            text.Append("  m_Enabled: 1\n");
            text.Append("  m_EditorHideFlags: 0\n");
            text.Append("  m_Script: {fileID: 11500000, guid: ").Append(scriptGuid).Append(", type: 3}\n");
            text.Append("  m_Name: ").Append(assetName ?? string.Empty).Append('\n');
            text.Append("  m_EditorClassIdentifier: ").Append(PlanType).Append('\n');
            return text.ToString();
        }

        /// <summary>The exact NativeFormatImporter meta a plan asset uses, with the pinned GUID.</summary>
        public static string BuildPlanMeta(string guid)
        {
            var text = new StringBuilder();
            text.Append("fileFormatVersion: 2\n");
            text.Append("guid: ").Append(guid).Append('\n');
            text.Append("NativeFormatImporter:\n");
            text.Append("  externalObjects: {}\n");
            text.Append("  mainObjectFileID: 11400000\n");
            text.Append("  userData: \n");
            text.Append("  assetBundleName: \n");
            text.Append("  assetBundleVariant: \n");
            return text.ToString();
        }

        /// <summary>One GameObject rooted at <paramref name="rootFileId" /> and its root Transform.</summary>
        public static string BuildProxyShell(string prefabName, long rootFileId, long transformFileId)
        {
            var text = new StringBuilder();
            text.Append("%YAML 1.1\n");
            text.Append("%TAG !u! tag:unity3d.com,2011:\n");
            text.Append("--- !u!1 &").Append(rootFileId).Append('\n');
            text.Append("GameObject:\n");
            text.Append("  m_ObjectHideFlags: 0\n");
            text.Append("  m_CorrespondingSourceObject: {fileID: 0}\n");
            text.Append("  m_PrefabInstance: {fileID: 0}\n");
            text.Append("  m_PrefabAsset: {fileID: 0}\n");
            text.Append("  serializedVersion: 6\n");
            text.Append("  m_Component:\n");
            text.Append("  - component: {fileID: ").Append(transformFileId).Append("}\n");
            text.Append("  m_Layer: 0\n");
            text.Append("  m_Name: ").Append(prefabName ?? string.Empty).Append('\n');
            text.Append("  m_TagString: Untagged\n");
            text.Append("  m_Icon: {fileID: 0}\n");
            text.Append("  m_NavMeshLayer: 0\n");
            text.Append("  m_StaticEditorFlags: 0\n");
            text.Append("  m_IsActive: 1\n");
            text.Append("--- !u!4 &").Append(transformFileId).Append('\n');
            text.Append("Transform:\n");
            text.Append("  m_ObjectHideFlags: 0\n");
            text.Append("  m_CorrespondingSourceObject: {fileID: 0}\n");
            text.Append("  m_PrefabInstance: {fileID: 0}\n");
            text.Append("  m_PrefabAsset: {fileID: 0}\n");
            text.Append("  m_GameObject: {fileID: ").Append(rootFileId).Append("}\n");
            text.Append("  serializedVersion: 2\n");
            text.Append("  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}\n");
            text.Append("  m_LocalPosition: {x: 0, y: 0, z: 0}\n");
            text.Append("  m_LocalScale: {x: 1, y: 1, z: 1}\n");
            text.Append("  m_ConstrainProportionsScale: 0\n");
            text.Append("  m_Children: []\n");
            text.Append("  m_Father: {fileID: 0}\n");
            text.Append("  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n");
            return text.ToString();
        }

        /// <summary>The exact PrefabImporter meta a proxy prefab uses, with the pinned GUID.</summary>
        public static string BuildProxyMeta(string guid)
        {
            var text = new StringBuilder();
            text.Append("fileFormatVersion: 2\n");
            text.Append("guid: ").Append(guid).Append('\n');
            text.Append("PrefabImporter:\n");
            text.Append("  externalObjects: {}\n");
            text.Append("  userData: \n");
            text.Append("  assetBundleName: \n");
            text.Append("  assetBundleVariant: \n");
            return text.ToString();
        }

        private static bool TryParseRow(
            string[] columns,
            int lineNumber,
            HashSet<string> seenGuids,
            out HouseBakeGuidRow row,
            out string error)
        {
            row = null;
            error = null;
            if (columns.Length != ColumnCount)
            {
                error = Error(lineNumber, "expected 5 tab-separated columns, found " + columns.Length);
                return false;
            }

            if (!IsGuid(columns[0]) || !IsGuid(columns[2]) || !IsGuid(columns[3]))
            {
                error = Error(lineNumber, "guid must be 32 lowercase hex characters");
                return false;
            }

            if (!long.TryParse(columns[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rootFileId))
            {
                error = Error(lineNumber, "fileID does not parse as a long: " + columns[4]);
                return false;
            }

            var guids = new[] { columns[0], columns[2], columns[3] };
            for (var i = 0; i < guids.Length; i++)
            {
                if (!seenGuids.Add(guids[i]))
                {
                    error = Error(lineNumber, "duplicate guid " + guids[i]);
                    return false;
                }
            }

            row = new HouseBakeGuidRow(columns[0], columns[1], columns[2], columns[3], rootFileId);
            return true;
        }

        private static bool IsGuid(string value)
        {
            if (value == null || value.Length != 32)
                return false;

            for (var i = 0; i < value.Length; i++)
            {
                if (LowerHexDigits.IndexOf(value[i]) < 0)
                    return false;
            }

            return true;
        }

        private static string Error(int lineNumber, string message) => "line " + lineNumber + ": " + message;
    }
}
