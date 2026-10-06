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
    ///     The bottom-bar minimise toggle: slices <c>Dropdownarrow.png</c> and places it left of the build button.
    /// </summary>
    /// <remarks>
    ///     IT USED TO BE THE SQUADS DROPDOWN. The group selector is being folded away and its one useful action -
    ///     collapsing the bar - moves onto this button, so the row gains a control and loses a menu rather than
    ///     gaining both.
    ///     <para>
    ///         TWO STATES OF ONE BUTTON, like the build toggle beside it: a down arrow when the bar is expanded, an
    ///         up arrow when it is collapsed. Both plates are exactly 880x746, so the swap changes nothing about the
    ///         geometry.
    ///     </para>
    /// </remarks>
    public static class WorldHudBarToggleArt
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/Dropdownarrow.png";
        public const string RectsPath = "artifacts/hud/bar-toggle-rects.txt";
        public const string JobName = "hud-bar-toggle";

        public const string NodeName = "BarToggle";

        /// <summary>Left to right on the sheet: the DOWN arrow first, then the UP arrow.</summary>
        private static readonly string[] Names = { "Bar_Collapse", "Bar_Expand" };

        private const int MaxTextureSize = 4096;
        private const int MinTile = 20;

        private static readonly Dictionary<string, Sprite> Cache = new();

        [MenuItem("Tools/World/HUD — Bar Toggle (slice + place)", priority = -482)]
        public static void RunFromMenu()
        {
            var report = Run(out var ok);
            if (ok) Debug.Log("[WorldHudBarToggleArt] " + report);
            else Debug.LogError("[WorldHudBarToggleArt] " + report);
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
                        : EditorJobResult.Failure("bar toggle slice or placement failed", report);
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
                error = "measured " + ordered.Count + " arrow(s) on " + SheetPath + ", expected " + Names.Length;
                return false;
            }

            // One row, so left-to-right is the whole ordering - and left is the DOWN arrow, which is the expanded
            // state and therefore what the button shows at rest.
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
                builder.AppendLine(string.Format("  {0,-14} x {1,4} y {2,4} w {3,4} h {4,3}  aspect {5:0.00}",
                    Names[i], ordered[i].XTop, ordered[i].YTop, ordered[i].W, ordered[i].H,
                    (float)ordered[i].W / ordered[i].H));

            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            if (imported == null || imported.width != width || imported.height != height)
                error = "the importer resized " + SheetPath + " - it must stay " + width + "x" + height;

            return error == null;
        }

        private static bool TryPlace(StringBuilder builder, out string error)
        {
            error = null;

            var collapse = Sprite("Bar_Collapse");
            if (collapse == null)
            {
                error = "no 'Bar_Collapse' sub-sprite after slicing";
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

                var height = ReadTabHeight(prefabRoot);
                var width = height * (collapse.rect.width / collapse.rect.height);

                var node = EnsureNode(tabsRoot, collapse, width, height);
                if (node == null)
                {
                    error = "failed to create " + NodeName;
                    return false;
                }

                // THE ARROW HAS TO BE REACHABLE BY THE CODE THAT TOGGLES THE BAR. The node is authored here, so the
                // reference is bound here too - a name lookup at runtime is silent when it misses, and this button
                // was a DEAD BUTTON for exactly that reason: art, a layout slot and no listener anywhere.
                if (!TryBindController(prefabRoot, node, out error)) return false;

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved)
                {
                    error = "PrefabUtility.SaveAsPrefabAsset reported failure";
                    return false;
                }

                builder.AppendLine(string.Format("placed : {0} at {1:0}x{2:0}, index 0 of the tab row",
                    NodeName, width, height));
                return Verify(builder, width, height, out error);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     The tab height, read from the BOTTOM strip.
        /// </summary>
        /// <remarks>
        ///     NOT <c>GetComponentInChildren</c>. That returns the squad panel's RosterStrip - a strip that is not the
        ///     bottom bar and whose tab height merely happened to match. The row this node sits in belongs to
        ///     <c>BottomBar/PortraitStrip</c>, so that is the strip asked.
        /// </remarks>
        private static float ReadTabHeight(GameObject prefabRoot)
        {
            var stripTransform = prefabRoot.transform.Find("BottomBar/PortraitStrip");
            var strip = stripTransform != null ? stripTransform.GetComponent<SquadPortraitStrip>() : null;
            if (strip == null) return 38f;

            var property = new SerializedObject(strip).FindProperty("squadTabHeight");
            return property != null && property.floatValue > 0f ? property.floatValue : 38f;
        }

        /// <summary>
        ///     Points the controller at the arrow and at both of its plates.
        /// </summary>
        /// <remarks>
        ///     THE FIELDS ARE THE WHOLE CONTRACT. <c>WorldHUDController.EnsureBottomBarToggle</c> wires the click and
        ///     <c>ApplyBottomBarTogglePlate</c> swaps the sprite, and both do nothing without these references - so a
        ///     binder that placed the node and stopped would leave a button that looks finished and does not respond.
        /// </remarks>
        private static bool TryBindController(GameObject prefabRoot, Transform node, out string error)
        {
            error = null;

            var controller = prefabRoot.GetComponentInChildren<WorldHUDController>(true);
            if (controller == null)
            {
                error = "no WorldHUDController in " + WorldHudPrefabAsset.Path;
                return false;
            }

            var button = node.GetComponent<Button>();
            if (button == null)
            {
                error = NodeName + " has no Button to bind";
                return false;
            }

            var so = new SerializedObject(controller);
            var buttonProp = so.FindProperty("bottomBarToggleButton");
            var collapseProp = so.FindProperty("bottomBarCollapsePlate");
            var expandProp = so.FindProperty("bottomBarExpandPlate");

            if (buttonProp == null || collapseProp == null || expandProp == null)
            {
                error = "WorldHUDController is missing one of bottomBarToggleButton, bottomBarCollapsePlate or "
                        + "bottomBarExpandPlate - have the fields been renamed?";
                return false;
            }

            var expand = Sprite("Bar_Expand");
            if (expand == null)
            {
                error = "no 'Bar_Expand' sub-sprite after slicing - the arrow cannot point up when the bar is closed";
                return false;
            }

            buttonProp.objectReferenceValue = button;
            collapseProp.objectReferenceValue = Sprite("Bar_Collapse");
            expandProp.objectReferenceValue = expand;

            // AND RETIRE THE CONTROL IT REPLACES. The Squads drop-tab was a second button for the same action, built
            // at runtime next to this one. Its own flag is turned off rather than its code deleted, so it can come
            // back; the arrow is the only thing that toggles the bar from here on.
            var dropTab = so.FindProperty("enableBottomSquadsDropTab");
            if (dropTab == null)
            {
                error = "WorldHUDController has no enableBottomSquadsDropTab field - has it been renamed?";
                return false;
            }

            dropTab.boolValue = false;

            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static Transform EnsureNode(Transform tabsRoot, Sprite sprite, float width, float height)
        {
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
            image.sprite = sprite;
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

            // LEFT OF EVERYTHING, WHICH IS INDEX 0. The row is a HorizontalLayoutGroup, so sibling order IS
            // left-to-right order - and the build button was itself placed at index 0, so this pushes it to 1 and
            // takes the leading slot. Conditional, because an unconditional move is wrong on the second run.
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

            if (node.GetSiblingIndex() != 0)
            {
                error = "verify: " + NodeName + " is at sibling " + node.GetSiblingIndex()
                        + ", so it is not left of the build button";
                return false;
            }

            // The two bespoke buttons lead the row and the numbered tabs follow; if this drifts, the arrows end up
            // shuffled in among the numbers.
            var toggle = root.Find("BuildToggle");
            if (toggle != null && toggle.GetSiblingIndex() != 1)
            {
                error = "verify: BuildToggle is at sibling " + toggle.GetSiblingIndex() + ", expected 1 - the two "
                        + "buttons have swapped or drifted";
                return false;
            }

            var element = node.GetComponent<LayoutElement>();
            builder.AppendLine("verify : '" + image.sprite.name + "' first in the row, BuildToggle at index "
                               + (toggle != null ? toggle.GetSiblingIndex().ToString() : "absent")
                               + ", toggle " + (int)(element != null ? element.preferredWidth : 0f) + "x"
                               + (int)(element != null ? element.preferredHeight : 0f));

            return VerifyController(asset, builder, out error);
        }

        /// <summary>
        ///     The controller has to hold the arrow AND both plates, because that is what makes it do anything.
        /// </summary>
        /// <remarks>
        ///     CHECKED FROM THE SAVED ASSET, not from the objects just written. A reference that fails to serialize
        ///     leaves a button that is dressed, correctly placed and inert - which looks like a finished control and
        ///     is the exact failure this tool was written to end.
        /// </remarks>
        private static bool VerifyController(GameObject asset, StringBuilder builder, out string error)
        {
            error = null;

            var controller = asset.GetComponentInChildren<WorldHUDController>(true);
            if (controller == null)
            {
                error = "verify: no WorldHUDController in the saved prefab";
                return false;
            }

            var so = new SerializedObject(controller);
            var button = so.FindProperty("bottomBarToggleButton")?.objectReferenceValue as Button;
            var collapse = so.FindProperty("bottomBarCollapsePlate")?.objectReferenceValue as Sprite;
            var expand = so.FindProperty("bottomBarExpandPlate")?.objectReferenceValue as Sprite;

            if (button == null)
            {
                error = "verify: bottomBarToggleButton is unbound, so the arrow does nothing when clicked";
                return false;
            }

            if (collapse == null || expand == null)
            {
                error = "verify: the arrow has " + (collapse == null ? "no down plate" : "a down plate")
                        + " and " + (expand == null ? "no up plate" : "an up plate")
                        + ", so it cannot show which way the bar will move";
                return false;
            }

            builder.AppendLine("verify : controller holds the arrow and both plates (" + collapse.name + " / "
                               + expand.name + ")");

            var dropTab = so.FindProperty("enableBottomSquadsDropTab");
            if (dropTab != null && dropTab.boolValue)
            {
                error = "verify: enableBottomSquadsDropTab is still on, so a second 'Squads' button is built at "
                        + "runtime beside this arrow";
                return false;
            }

            builder.AppendLine("verify : the Squads drop-tab is off, so the arrow is the only collapse control");
            return true;
        }

        private static void WriteReport(StringBuilder builder, bool ok)
        {
            var directory = Path.GetDirectoryName(RectsPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(RectsPath, "state=" + (ok ? "ok" : "failed") + "\n" + builder);
        }

        /// <summary>Loads a published arrow sprite by name.</summary>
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
