using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Builds the HUD preview canvas from <c>tools/icon-sheet/hud_layout.json</c>.
    /// </summary>
    /// <remarks>
    ///     A SEPARATE CANVAS, NOT THE GAME'S HUD. This never looks for, parents to or modifies
    ///     <c>WorldHUDCanvas</c>, <c>WorldHUDController</c> or any scene file; it creates one root object of its own
    ///     in whatever scene is open. The prefab it saves is the only output that outlives the call.
    ///     <para>
    ///         THE LAYOUT IS TWO SORTS. Groups are ordered Backdrop, TopBar, BottomBar, Cards, Dialogue, and inside a
    ///         group the elements are ordered by <c>order</c> ascending, which becomes sibling index. Both use a
    ///         stable order so two elements with the same figure keep their JSON order instead of swapping between
    ///         runs.
    ///     </para>
    ///     <para>
    ///         GEOMETRY IS PLACED BY ANCHOR. <c>anchor</c> selects the RectTransform anchors - TL by default - and
    ///         <c>x/y</c> stay the top-left of the unrotated box with a top-left origin. The details live in
    ///         <c>HudPreviewBuilder.Anchors.cs</c>; rotation is always applied about the box centre.
    ///     </para>
    ///     <para>
    ///         DIALOGUE IS A SECOND LAYOUT. <c>tools/icon-sheet/dialogue_layout.json</c> is read when it exists and
    ///         its elements are added to a fifth group, after Cards. That group is saved INACTIVE so the standard
    ///         capture stays clean and <see cref="HudPreviewCapture.CaptureDialogue" /> can switch it on for one
    ///         render.
    ///     </para>
    /// </remarks>
    public static partial class HudPreviewBuilder
    {
        private const string CanvasName = "HudPreviewCanvas";

        /// <summary>The dialogue group's object name, and the name capture uses to find it.</summary>
        public const string DialogueGroupName = "Dialogue";

        private static readonly Color MissingColour = new Color(1f, 0f, 1f, 1f);

        private static readonly string[] GroupNames =
            { "Backdrop", "TopBar", "BottomBar", "Cards", "Wanted", DialogueGroupName };

        /// <summary>Builds the canvas in the open scene and returns a summary with any errors.</summary>
        public static string Build(Camera camera = null)
        {
            var errors = new List<string>();
            var built = 0;
            BuildInstance(camera, errors, out built);
            return Summarize(built, errors);
        }

        /// <summary>
        ///     Builds the canvas in a throwaway additive scene, saves it as a prefab, then closes that scene.
        /// </summary>
        /// <remarks>
        ///     THE TEMPORARY ROOT IS BUILT IN A NEW EMPTY ADDITIVE SCENE, the same way <see cref="HudPreviewCapture" />
        ///     does it, so the open scene is never modified and is not left dirty. The empty scene is made active
        ///     before anything is created - <c>new GameObject</c> always lands in the active scene - and the previous
        ///     active scene is restored before the throwaway one is closed without saving.
        /// </remarks>
        public static string SavePrefab()
        {
            var errors = new List<string>();
            var built = 0;
            var previousActive = SceneManager.GetActiveScene();
            var scene = default(Scene);
            GameObject root = null;

            try
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                EditorSceneManager.SetActiveScene(scene);

                root = BuildInstance(null, errors, out built);
                EnsureAssetFolder(HudPreviewPaths.PrefabFolder);
                bool success;
                var saved = PrefabUtility.SaveAsPrefabAsset(root, HudPreviewPaths.PrefabPath, out success);
                if (!success || saved == null)
                    errors.Add("could not save prefab " + HudPreviewPaths.PrefabPath);
                else
                    AssetDatabase.ImportAsset(HudPreviewPaths.PrefabPath, ImportAssetOptions.ForceSynchronousImport);

                return Summarize(built, errors) + "; saved " + HudPreviewPaths.PrefabPath;
            }
            finally
            {
                if (previousActive.IsValid() && SceneManager.GetActiveScene() != previousActive)
                    EditorSceneManager.SetActiveScene(previousActive);

                if (scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                else if (root != null) Object.DestroyImmediate(root);
            }
        }

        // ------------------------------------------------------------------ construction

        private static GameObject BuildInstance(Camera camera, List<string> errors, out int elementCount)
        {
            var layout = ReadLayout(HudPreviewPaths.LayoutFile, true, errors);
            var dialogue = ReadLayout(HudPreviewPaths.DialogueLayoutFile, false, errors);
            elementCount = 0;

            var frame = new Vector2(DesignWidth(layout), DesignHeight(layout));
            var root = CreateCanvas(layout, camera);
            var groups = CreateGroups(root.transform);
            var buckets = Distribute(layout.elements, errors);
            AddDialogue(buckets, dialogue);

            foreach (var groupName in GroupNames)
            {
                foreach (var element in buckets[groupName])
                {
                    AddElement(groups[groupName], element, frame, errors);
                    elementCount++;
                }
            }

            // The witness for missing dialogue is opt-in: the prefab keeps the group, but the default capture shows
            // the HUD alone.
            groups[DialogueGroupName].gameObject.SetActive(false);
            SetLayerRecursive(root, HudPreviewPaths.UiLayer);
            Debug.Log("[HudPreviewBuilder] Built " + CanvasName + " with " + elementCount + " elements, "
                      + errors.Count + " error(s).");
            return root;
        }

        /// <summary>Appends the dialogue layout's elements to the Dialogue bucket and re-sorts it by order.</summary>
        private static void AddDialogue(Dictionary<string, List<HudElement>> buckets, HudLayout dialogue)
        {
            if (dialogue == null || dialogue.elements == null) return;

            var bucket = buckets[DialogueGroupName];
            bucket.AddRange(dialogue.elements.Where(element => element != null));
            buckets[DialogueGroupName] = bucket.OrderBy(element => element.order).ToList();
        }

        /// <summary>
        ///     Reads one layout file. A missing required layout throws; a missing optional one is simply absent, while
        ///     an unreadable optional one is reported and skipped.
        /// </summary>
        private static HudLayout ReadLayout(string projectRelative, bool required, List<string> errors)
        {
            var full = HudPreviewPaths.Full(projectRelative);
            if (!File.Exists(full))
            {
                if (required)
                    throw new FileNotFoundException("The HUD preview layout is not at '" + full + "'.", full);

                return null;
            }

            try
            {
                var layout = JsonUtility.FromJson<HudLayout>(File.ReadAllText(full));
                if (layout != null) return layout;

                if (required)
                    throw new InvalidDataException("Could not parse the HUD preview layout at '" + full + "'.");

                errors.Add("could not parse " + projectRelative);
                return null;
            }
            catch (System.Exception exception) when (!required)
            {
                errors.Add("could not read " + projectRelative + ": " + exception.Message);
                return null;
            }
        }

        private static GameObject CreateCanvas(HudLayout layout, Camera camera)
        {
            // Build is idempotent: a second run replaces the canvas it made last time rather than stacking a copy on it.
            // The search is scoped to the ACTIVE scene so a prefab build in a throwaway scene cannot reach into, and
            // therefore dirty, the scene the editor has open.
            var existing = FindInActiveScene(CanvasName);
            if (existing != null) Object.DestroyImmediate(existing);

            var root = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));

            var canvas = root.GetComponent<Canvas>();
            if (camera != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            }

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(DesignWidth(layout), DesignHeight(layout));
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;

            // Match height: the offline resolver's scale is s = H/940, so width must absorb the aspect difference.
            scaler.matchWidthOrHeight = 1f;
            return root;
        }

        /// <summary>Finds a root object only in the active scene, never in another loaded scene.</summary>
        private static GameObject FindInActiveScene(string name)
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return null;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (string.Equals(root.name, name, System.StringComparison.Ordinal)) return root;
            }

            return null;
        }

        private static Dictionary<string, RectTransform> CreateGroups(Transform root)
        {
            var groups = new Dictionary<string, RectTransform>();
            foreach (var groupName in GroupNames)
            {
                var go = new GameObject(groupName, typeof(RectTransform));
                var rect = (RectTransform)go.transform;
                rect.SetParent(root, false);
                Stretch(rect);
                groups[groupName] = rect;
            }

            return groups;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        // ------------------------------------------------------------------ sizes and output


        private static int DesignWidth(HudLayout layout)
        {
            return layout.design != null && layout.design.width > 0 ? layout.design.width : HudPreviewPaths.DesignWidth;
        }

        private static int DesignHeight(HudLayout layout)
        {
            return layout.design != null && layout.design.height > 0 ? layout.design.height : HudPreviewPaths.DesignHeight;
        }

        private static string Summarize(int elements, List<string> errors)
        {
            var sb = new StringBuilder(256);
            sb.Append("Build: ").Append(elements).Append(" elements");
            sb.Append(errors.Count == 0 ? "; no errors" : "; " + errors.Count + " error(s): " + string.Join(" | ", errors));
            return sb.ToString();
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            if (string.IsNullOrEmpty(assetFolder) || AssetDatabase.IsValidFolder(assetFolder)) return;

            var parent = Path.GetDirectoryName(assetFolder);
            if (string.IsNullOrEmpty(parent)) return;

            EnsureAssetFolder(parent.Replace('\\', '/'));
            AssetDatabase.CreateFolder(parent.Replace('\\', '/'), Path.GetFileName(assetFolder));
        }
    }
}
