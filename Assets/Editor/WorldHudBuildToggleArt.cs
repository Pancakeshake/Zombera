using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Editor.CharacterCreatorUI;
using Zombera.UI;
using Object = UnityEngine.Object;
using Tile = Zombera.Editor.CharacterCreatorUI.CharacterCreatorAtlasSlicer.Tile;

namespace Zombera.Editor
{
    /// <summary>
    ///     The build-mode toggle that sits beside the squad numbers: slices <c>Buildsquad.png</c> into its two
    ///     states and puts the button in the squad tab row.
    /// </summary>
    /// <remarks>
    ///     ONE BUTTON, TWO STATES. The sheet's two bars both advertise "Press B" and their icons are the two halves
    ///     of one idea - a group of figures to enter build mode, crossed tools to leave it - so this is a toggle
    ///     rather than two buttons. Both tiles are the same 364 px tall, so the swap is a straight sprite change
    ///     with no geometry to adjust.
    ///     <para>
    ///         THE LETTERING IS BAKED INTO THE ART, unlike the squad tabs beside it. There is no TMP child here and
    ///         there should not be one: the text is part of the picture, which is also why the two states are two
    ///         sprites rather than one sprite and a label.
    ///     </para>
    ///     <para>
    ///         REAL ALPHA - nothing is keyed. Exactly like <c>healthstamina.png</c> and unlike
    ///         <c>Charactersloticons.png</c>, whose checkerboard is baked in.
    ///     </para>
    /// </remarks>
    public static class WorldHudBuildToggleArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/Buildsquad.png";
        public const string RectsPath = "artifacts/hud/build-toggle-rects.txt";
        public const string JobName = "hud-build-toggle";

        public const string NodeName = "BuildToggle";

        /// <summary>Left to right: the state shown when build mode is OFF, then the one shown when it is ON.</summary>
        private static readonly string[] Names = { "Build_Enter", "Build_Exit" };

        private const int MaxTextureSize = 4096;
        private const int MinTile = 20;

        private static readonly Dictionary<string, Sprite> Cache = new();

        [MenuItem("Tools/World/HUD — Build Toggle (slice + place)", priority = -487)]
        public static void RunFromMenu()
        {
            var report = Run(out var ok);
            if (ok) Debug.Log("[WorldHudBuildToggleArt] " + report);
            else Debug.LogError("[WorldHudBuildToggleArt] " + report);
        }

        /// <summary>MCP entry point, queued: it decodes a sheet, reimports a texture and re-saves the prefab.</summary>
        public static string QueueRun()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Run(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("build toggle slice or placement failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Run(out bool ok)
        {
            ok = false;

            if (!TrySlice(out var builder, out var error)) return error;

            if (!TryPlace(builder, out error)) return error;

            ok = true;
            builder.AppendLine("result : OK");
            WriteReport(builder, true);
            return builder.ToString().TrimEnd();
        }

        // ── Slicing ───────────────────────────────────────────────────────────

        private static bool TrySlice(out StringBuilder builder, out string error)
        {
            builder = new StringBuilder();
            error = null;

            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                error = "no sheet at " + full;
                return false;
            }

            var source = new Texture2D(2, 2);
            Color32[] pixels;
            int width, height;
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(full)))
                {
                    error = "could not decode " + full;
                    return false;
                }

                width = source.width;
                height = source.height;
                pixels = source.GetPixels32();
            }
            finally
            {
                Object.DestroyImmediate(source);
            }

            var tiles = CharacterCreatorAtlasSlicer.Measure(pixels, width, height);
            var ordered = new List<Tile>();
            foreach (var tile in tiles)
                if (tile.W >= MinTile && tile.H >= MinTile)
                    ordered.Add(tile);

            if (ordered.Count != Names.Length)
            {
                error = "measured " + ordered.Count + " button(s) on " + SheetPath + ", expected " + Names.Length;
                return false;
            }

            // Both tiles share a row, so left-to-right is the whole ordering - and left is the ENTER state.
            ordered.Sort((a, b) => a.XTop.CompareTo(b.XTop));

            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceUpdate);
            if (!(AssetImporter.GetAtPath(SheetPath) is TextureImporter importer))
            {
                error = "no TextureImporter for " + SheetPath;
                return false;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = MaxTextureSize;

            var sheet = new List<SpriteMetaData>(ordered.Count);
            for (var i = 0; i < ordered.Count; i++)
                sheet.Add(new SpriteMetaData
                {
                    name = Names[i],
                    rect = new Rect(ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                });

            importer.spritesheet = sheet.ToArray();
            // AFTER the sheet, never before: assigning spritesheet re-normalises spriteImportMode.
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.SaveAndReimport();
            Cache.Clear();

            builder.AppendLine("sheet  : " + SheetPath + "  " + width + "x" + height + "  (real alpha, nothing keyed)");
            for (var i = 0; i < ordered.Count; i++)
                builder.AppendLine(string.Format("  {0,-12} x {1,4} y {2,4} w {3,4} h {4,3}  aspect {5:0.00}",
                    Names[i], ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H,
                    (float)ordered[i].W / ordered[i].H));

            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            if (imported == null || imported.width != width || imported.height != height)
                error = "the importer resized " + SheetPath + " - it must stay " + width + "x" + height;

            return error == null;
        }

        // ── Placing ───────────────────────────────────────────────────────────

        private static bool TryPlace(StringBuilder builder, out string error)
        {
            error = null;

            var enter = Sprite("Build_Enter");
            if (enter == null)
            {
                error = "no 'Build_Enter' sub-sprite after slicing";
                return false;
            }

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null)
            {
                error = "could not load prefab at " + WorldHudPrefabAsset.Path;
                return false;
            }

            try
            {
                var tabsRoot = prefabRoot.transform.Find("BottomBar/SquadPageTabs");
                if (tabsRoot == null)
                {
                    error = "no BottomBar/SquadPageTabs in " + WorldHudPrefabAsset.Path;
                    return false;
                }

                // Sized from the art at the tab row's own height, so it sits flush with the squad numbers beside it.
                var height = ReadTabHeight(prefabRoot);
                var width = height * (enter.rect.width / enter.rect.height);

                var node = EnsureNode(tabsRoot, enter, width, height, out error);
                if (node == null) return false;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved)
                {
                    error = "PrefabUtility.SaveAsPrefabAsset reported failure";
                    return false;
                }

                builder.AppendLine(string.Format("placed : {0} in BottomBar/SquadPageTabs at {1:0}x{2:0}",
                    NodeName, width, height));
                return Verify(builder, width, height, out error);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>The squad tabs' own height, so the toggle lines up with the numbers it sits beside.</summary>
        private static float ReadTabHeight(GameObject prefabRoot)
        {
            var strip = prefabRoot.GetComponentInChildren<SquadPortraitStrip>(true);
            if (strip == null) return 38f;

            var property = new SerializedObject(strip).FindProperty("squadTabHeight");
            return property != null && property.floatValue > 0f ? property.floatValue : 38f;
        }

        private static Transform EnsureNode(Transform tabsRoot, Sprite enter, float width, float height,
            out string error)
        {
            error = null;

            var node = tabsRoot.Find(NodeName);
            if (node == null)
            {
                var created = new GameObject(NodeName, typeof(RectTransform), typeof(Image), typeof(Button),
                    typeof(LayoutElement));
                node = created.transform;
                node.SetParent(tabsRoot, false);
            }

            var image = node.GetComponent<Image>();
            if (image == null) image = node.gameObject.AddComponent<Image>();
            image.sprite = enter;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = true;

            var button = node.GetComponent<Button>();
            if (button == null) button = node.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            var element = node.GetComponent<LayoutElement>();
            if (element == null) element = node.gameObject.AddComponent<LayoutElement>();
            element.minWidth = width;
            element.preferredWidth = width;
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleWidth = 0f;

            // LEFT OF THE NUMBERS, AND INDEX 0 IS HOW. The row is a HorizontalLayoutGroup, so sibling order IS
            // left-to-right order - there is no alignment or padding to set instead, and a node merely parented here
            // lands at the END, which reads as "right of the numbers".
            // Conditional, because an unconditional move is not idempotent: at index 0 already, setting 0 again is
            // harmless, but a blind move based on a captured index is what swapped a plate and its label elsewhere
            // in this HUD on the second run.
            if (node.GetSiblingIndex() != 0) node.SetSiblingIndex(0);

            return node;
        }

        private static bool Verify(StringBuilder builder, float width, float height, out string error)
        {
            error = null;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var root = asset != null ? asset.transform.Find("BottomBar/SquadPageTabs") : null;
            if (root == null)
            {
                error = "verify: no BottomBar/SquadPageTabs after save";
                return false;
            }

            var node = root.Find(NodeName) as RectTransform;
            if (node == null)
            {
                error = "verify: " + NodeName + " is missing after save";
                return false;
            }

            var image = node.GetComponent<Image>();
            if (image == null || image.sprite == null)
            {
                error = "verify: " + NodeName + " has no sprite, so the Scene View would show a white rectangle";
                return false;
            }

            var element = node.GetComponent<LayoutElement>();
            if (element == null || Mathf.Abs(element.preferredWidth - width) > 0.5f)
            {
                error = "verify: " + NodeName + " is not the size its art asks for";
                return false;
            }

            if (node.GetSiblingIndex() != 0)
            {
                error = "verify: " + NodeName + " is at sibling " + node.GetSiblingIndex()
                        + ", so it draws to the RIGHT of the squad numbers instead of the left";
                return false;
            }

            builder.AppendLine("verify : '" + image.sprite.name + "' FIRST in the tab row (sibling 0 of "
                               + root.childCount + "), " + (int)element.preferredWidth + "x"
                               + (int)element.preferredHeight);
            return true;
        }

        private static void WriteReport(StringBuilder builder, bool ok)
        {
            var directory = Path.GetDirectoryName(RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(RectsPath, "state=" + (ok ? "ok" : "failed") + "\n" + builder);
        }

        /// <summary>Loads a published button sprite by name.</summary>
        public static Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
            {
                if (asset is not Sprite sprite || sprite.name != name) continue;
                Cache[name] = sprite;
                return sprite;
            }

            return null;
        }
    }
}
