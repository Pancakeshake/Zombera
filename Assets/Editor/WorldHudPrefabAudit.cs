#if UNITY_EDITOR
// WorldHudPrefabAudit.cs
// Dumps a World HUD prefab's hierarchy as TEXT so it can be compared, by eye or by diff, against what
// WorldHudSetupTool's code builder produces.
//
// WHY IT EXISTS. The HUD has TWO possible sources of truth - the canonical WorldHUDCanvas prefab and the
// code builder that WorldHudSetupTool falls back to - and nothing in the project records which one the live
// HUD came from or how far apart they have drifted. Answering "which is current?" by rebuilding the HUD is
// destructive (BuildWorldHUD DELETES every WorldHUDController root, behind a modal dialog that would wedge a
// queued job), so this reads the prefab and writes a report instead. It changes nothing.
//
// The dump deliberately records LAYOUT (anchors, offsets, size, sibling order) and the components that
// decide APPEARANCE (Image colour and sprite, TMP text and size), because those are the things a rebuild
// would silently change.

using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>Reads a HUD prefab and writes its hierarchy to a text file. Reports only; changes nothing.</summary>
    public static class WorldHudPrefabAudit
    {
        public const string PrefabPath = WorldHudSetupTool.WorldHudCanvasPrefabPath;

        private const string OutputPath = "artifacts/hud/prefab-tree.txt";

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: the walk is bounded but the prefab is a few megabytes and
        ///     AGENTS.md section 9 keeps real work off the MCP request thread.
        /// </summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-audit",
                () => EditorJobResult.Success(Dump()),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Tools/World/HUD - Dump Prefab Hierarchy", priority = -499)]
        public static void DumpFromMenu()
        {
            Debug.Log("[WorldHudPrefabAudit] " + Dump());
        }

        private static string Dump()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (asset == null)
                return "prefab not found at " + PrefabPath;

            var builder = new StringBuilder();
            var counted = new Dictionary<string, int>();

            builder.AppendLine("prefab: " + PrefabPath);
            builder.AppendLine();

            Walk(asset.transform, 0, builder, counted);

            var total = 0;
            foreach (var pair in counted) total += pair.Value;

            builder.AppendLine();
            builder.AppendLine("--- component census ---");
            foreach (var pair in counted)
                builder.AppendLine(pair.Value.ToString().PadLeft(6) + "  " + pair.Key);

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath) ?? "artifacts/hud");
            File.WriteAllText(OutputPath, builder.ToString());

            return "wrote " + OutputPath + "\nrect transforms: " + counted["RectTransform"] +
                   "\nimages: " + counted["Image"] +
                   "\ntmp texts: " + counted["TextMeshProUGUI"] +
                   "\ntotal components: " + total;
        }

        private static void Walk(Transform node, int depth, StringBuilder builder, Dictionary<string, int> counted)
        {
            var indent = new string(' ', depth * 2);
            var rect = node as RectTransform;

            builder.Append(indent).Append(node.name);

            if (rect != null)
            {
                builder.Append("  anchors=(").Append(F(rect.anchorMin)).Append("..").Append(F(rect.anchorMax))
                    .Append(") pivot=").Append(F(rect.pivot))
                    .Append(" size=").Append(F(rect.sizeDelta))
                    .Append(" pos=").Append(F(rect.anchoredPosition))
                    .Append(" active=").Append(node.gameObject.activeSelf);
            }

            builder.AppendLine();

            DescribeComponents(node, indent, builder, counted);

            for (var i = 0; i < node.childCount; i++)
                Walk(node.GetChild(i), depth + 1, builder, counted);
        }

        private static void DescribeComponents(Transform node, string indent, StringBuilder builder,
            Dictionary<string, int> counted)
        {
            var components = node.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component == null) continue;

                var name = component.GetType().Name;
                counted.TryGetValue(name, out var seen);
                counted[name] = seen + 1;

                // Transform types are already fully described by the rect line above.
                if (component is RectTransform || component is Transform) continue;

                builder.Append(indent).Append("    .").Append(name).Append(Detail(component)).AppendLine();
            }
        }

        /// <summary>The fields that decide appearance, and only those - a raw component dump is unreadable.</summary>
        private static string Detail(Component component)
        {
            switch (component)
            {
                case Image image:
                    return " color=" + F(image.color) +
                           " sprite=" + (image.sprite != null ? image.sprite.name : "null") +
                           " type=" + image.type +
                           " enabled=" + image.enabled;

                case RawImage raw:
                    // A RawImage with a null texture draws a WHITE quad (mainTexture falls back to
                    // Texture2D.whiteTexture), so its enabled state is worth reporting explicitly.
                    return " texture=" + (raw.texture != null ? raw.texture.name : "null") +
                           " color=" + F(raw.color) +
                           " enabled=" + raw.enabled;

                case TMP_Text text:
                    return " text='" + Truncate(text.text, 28) + "'" +
                           " size=" + text.fontSize.ToString("0.#") +
                           " color=" + F(text.color) +
                           " align=" + text.alignment;

                case GridLayoutGroup grid:
                    return " cell=" + F(grid.cellSize) + " spacing=" + F(grid.spacing) +
                           " columns=" + grid.constraintCount;

                case HorizontalOrVerticalLayoutGroup linear:
                    return " spacing=" + linear.spacing + " childForceExpand=" +
                           linear.childForceExpandWidth + "/" + linear.childForceExpandHeight;

                case Canvas canvas:
                    return " renderMode=" + canvas.renderMode + " sortingOrder=" + canvas.sortingOrder;

                case CanvasScaler scaler:
                    return " reference=" + F(scaler.referenceResolution) + " match=" + scaler.matchWidthOrHeight;

                default:
                    return string.Empty;
            }
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var flat = value.Replace("\n", " ");
            return flat.Length <= max ? flat : flat.Substring(0, max) + "...";
        }

        private static string F(Vector2 v) => "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + ")";

        private static string F(Vector3 v) => "(" + v.x.ToString("0.##") + "," + v.y.ToString("0.##") + "," +
                                              v.z.ToString("0.##") + ")";

        private static string F(Color c) => "(" + c.r.ToString("0.##") + "," + c.g.ToString("0.##") + "," +
                                            c.b.ToString("0.##") + "," + c.a.ToString("0.##") + ")";
    }
}
#endif
