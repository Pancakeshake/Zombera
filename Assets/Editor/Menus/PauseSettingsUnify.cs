#if UNITY_EDITOR
// PauseSettingsUnify.cs
//
// Replaces PauseMenuPanel's embedded SettingsPanel with a nested instance of SettingsPanel_Modern, the same
// prefab MainMenu uses. Prefabs are not edited by hand: this tool is the only writer.
//
// DryRun() loads the prefab in memory, plans the edit, writes the report and unloads without saving.
// Apply() runs the same plan, refuses on any dangling outside reference, backs up the prefab TEXT, then saves
// the prefab asset. No scene is opened or saved, and AssetDatabase.SaveAssets is never called.
//
// IDEMPOTENT. A second Apply finds the nested Modern instance, sees the controller and rect already correct,
// reports "no changes" and does not rewrite the asset.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.UI.Menus;
using Zombera.UI.SettingsV2;

namespace Zombera.Editor.Menus
{
    /// <summary>Points the pause menu at the same settings prefab the main menu uses.</summary>
    public static class PauseSettingsUnify
    {
        public const string PausePrefabPath =
            "Assets/02_Shared/Prefabs/Systems/UI/Menus/PauseMenuPanel.prefab";
        public const string ModernPrefabPath =
            "Assets/01_Game/08_UI/Prefabs/SettingsPanel_Modern.prefab";
        public const string ReportPath = "artifacts/menus/pause-settings.txt";
        public const string BackupPath = "artifacts/menus/PauseMenuPanel.prefab.bak";
        public const string PanelObjectName = "SettingsPanel";

        [MenuItem("Tools/Zombera/Menus/Unify Pause Settings (Dry Run)")]
        private static void DryRunMenu()
        {
            Debug.Log(DryRun());
        }

        [MenuItem("Tools/Zombera/Menus/Unify Pause Settings (Apply)")]
        private static void ApplyMenu()
        {
            Debug.Log(Apply());
        }

        public static string DryRun()
        {
            return Run(save: false);
        }

        public static string Apply()
        {
            return Run(save: true);
        }

        private static string Run(bool save)
        {
            var report = new StringBuilder(4096);
            report.AppendLine(save ? "MODE: APPLY" : "MODE: DRY RUN (not saved)");
            report.AppendLine("pause prefab:  " + PausePrefabPath);
            report.AppendLine("modern prefab: " + ModernPrefabPath);

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(PausePrefabPath);
                if (root == null) return Finish(report, "could not load the pause prefab", save);

                var context = new PlanContext(root);
                BuildPlan(context);

                if (context.Errors.Count > 0)
                {
                    report.AppendLine("REFUSED TO SAVE: " + context.Errors.Count + " error(s).");
                    AppendList(report, "errors", context.Errors);
                    return Finish(report, null, save);
                }

                AppendList(report, "changes", context.Changes);
                AppendList(report, "notes", context.Notes);
                report.AppendLine("changes: " + context.Changes.Count + "  errors: 0");

                if (context.Changes.Count == 0)
                {
                    report.AppendLine("No changes: PauseMenuPanel already nests the Modern settings prefab.");
                    return Finish(report, null, save);
                }

                if (!save)
                {
                    report.AppendLine("Dry run only: the prefab was not written.");
                    return Finish(report, null, save);
                }

                BackupPrefab();
                if (PrefabUtility.SaveAsPrefabAsset(root, PausePrefabPath, out _) == null)
                {
                    return Finish(report, "PrefabUtility.SaveAsPrefabAsset failed", save);
                }

                report.AppendLine("saved: " + PausePrefabPath);
                report.AppendLine("backup: " + BackupPath);
                report.AppendLine("reminder: open the pause menu in a scene to confirm the swap visually.");
                return Finish(report, null, save);
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private sealed class PlanContext
        {
            public readonly GameObject Root;
            public readonly List<string> Changes = new(16);
            public readonly List<string> Errors = new(4);
            public readonly List<string> Notes = new(8);

            public PlanContext(GameObject root)
            {
                Root = root;
            }

            public void Change(string message)
            {
                Changes.Add(message);
            }
        }

        private static void BuildPlan(PlanContext context)
        {
            var controller = context.Root.GetComponentInChildren<PauseMenuController>(true);
            if (controller == null)
            {
                context.Errors.Add("PauseMenuPanel has no PauseMenuController.");
                return;
            }

            var oldPanel = FindEmbeddedPanel(context.Root);
            var modernInstance = FindModernInstance(context.Root);
            if (oldPanel == null && modernInstance == null)
            {
                context.Errors.Add("Neither the embedded SettingsPanel nor a Modern instance was found.");
                return;
            }

            if (oldPanel != null && modernInstance != null)
            {
                context.Errors.Add("Both an embedded SettingsPanel and a Modern instance are present; refusing to guess.");
                return;
            }

            if (oldPanel != null)
            {
                FindExternalReferences(context.Root, oldPanel, context.Errors);
                if (context.Errors.Count > 0) return;
            }

            var oldController = oldPanel != null ? oldPanel.GetComponent<SettingsPageController>() : null;
            var newInstance = modernInstance != null ? modernInstance : ReplaceEmbedded(context, oldPanel);
            if (newInstance == null) return;

            var newController = newInstance.GetComponent<SettingsPageController>();
            if (newController == null)
            {
                context.Errors.Add("The Modern instance has no SettingsPageController.");
                return;
            }

            ApplyMainMenuRect(context, newInstance);
            PointControllerAt(context, controller, oldController, newController);
            CheckControlsButton(context, newInstance);
        }

        private static GameObject ReplaceEmbedded(PlanContext context, Transform oldPanel)
        {
            var modernAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModernPrefabPath);
            if (modernAsset == null)
            {
                context.Errors.Add("Could not load " + ModernPrefabPath);
                return null;
            }

            var parent = oldPanel.parent;
            if (parent == null)
            {
                context.Errors.Add("The embedded SettingsPanel has no parent.");
                return null;
            }

            var siblingIndex = oldPanel.GetSiblingIndex();
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(modernAsset, parent);
            if (instance == null)
            {
                context.Errors.Add("PrefabUtility.InstantiatePrefab returned null.");
                return null;
            }

            instance.transform.SetSiblingIndex(siblingIndex);
            instance.name = PanelObjectName;
            context.Change("instantiated SettingsPanel_Modern under " + parent.name + " at sibling " + siblingIndex);

            UnityEngine.Object.DestroyImmediate(oldPanel.gameObject);
            context.Change("removed the embedded SettingsPanel subtree");
            return instance;
        }

        private static void ApplyMainMenuRect(PlanContext context, GameObject instance)
        {
            var rect = instance.GetComponent<RectTransform>();
            if (rect == null)
            {
                context.Errors.Add("The Modern instance has no RectTransform.");
                return;
            }

            if (instance.name != PanelObjectName)
            {
                instance.name = PanelObjectName;
                context.Change("renamed instance to " + PanelObjectName);
            }

            if (Vector2.Distance(rect.pivot, new Vector2(0.5f, 0.5f)) > 0.0001f)
            {
                rect.pivot = new Vector2(0.5f, 0.5f);
                context.Change("pivot -> (0.5, 0.5)");
            }

            if (Vector2.Distance(rect.anchorMin, Vector2.zero) > 0.0001f)
            {
                rect.anchorMin = Vector2.zero;
                context.Change("anchorMin -> (0, 0)");
            }

            if (Vector2.Distance(rect.anchorMax, Vector2.one) > 0.0001f)
            {
                rect.anchorMax = Vector2.one;
                context.Change("anchorMax -> (1, 1)");
            }

            if (Vector2.Distance(rect.sizeDelta, Vector2.zero) > 0.0001f)
            {
                rect.sizeDelta = Vector2.zero;
                context.Change("sizeDelta -> (0, 0)");
            }

            if (Vector2.Distance(rect.anchoredPosition, Vector2.zero) > 0.0001f)
            {
                rect.anchoredPosition = Vector2.zero;
                context.Change("anchoredPosition -> (0, 0)");
            }

            if (Vector3.Distance(rect.localPosition, Vector3.zero) > 0.0001f)
            {
                rect.localPosition = Vector3.zero;
                context.Change("localPosition -> (0, 0, 0)");
            }

            if (Quaternion.Angle(rect.localRotation, Quaternion.identity) > 0.01f)
            {
                rect.localRotation = Quaternion.identity;
                context.Change("localRotation -> identity");
            }
        }

        private static void PointControllerAt(PlanContext context, PauseMenuController controller,
            SettingsPageController oldController, SettingsPageController newController)
        {
            var serialized = new SerializedObject(controller);
            var field = serialized.FindProperty("settingsPanel");
            if (field == null)
            {
                context.Errors.Add("PauseMenuController has no serialized settingsPanel field.");
                return;
            }

            var current = field.objectReferenceValue;
            if (current != null && current != oldController && current != newController)
            {
                context.Errors.Add("PauseMenuController.settingsPanel points at an unrelated object: " + current.name);
                return;
            }

            if (current == newController) return;

            field.objectReferenceValue = newController;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            context.Change("PauseMenuController.settingsPanel -> nested SettingsPageController");
        }

        private static void CheckControlsButton(PlanContext context, GameObject instance)
        {
            var buttons = instance.GetComponentsInChildren<SettingsNavigationButton>(true);
            var found = false;
            for (var i = 0; i < buttons.Length; i++)
            {
                if (!string.Equals(buttons[i].gameObject.name, "CONTROLS_Button", StringComparison.Ordinal)) continue;
                found = true;
                break;
            }

            if (found)
            {
                context.Notes.Add("CONTROLS_Button already exists on the Modern prefab; no nav clone needed.");
                return;
            }

            context.Notes.Add("WARNING: Modern has no CONTROLS_Button; add one before relying on the Controls tab.");
        }

        private static Transform FindEmbeddedPanel(GameObject root)
        {
            var controllers = root.GetComponentsInChildren<SettingsPageController>(true);
            for (var i = 0; i < controllers.Length; i++)
            {
                var controller = controllers[i];
                if (controller == null) continue;
                if (PrefabUtility.GetPrefabInstanceStatus(controller.gameObject) != PrefabInstanceStatus.NotAPrefab)
                    continue;
                if (controller.gameObject.name != PanelObjectName) continue;
                return controller.transform;
            }

            return null;
        }

        private static GameObject FindModernInstance(GameObject root)
        {
            var controllers = root.GetComponentsInChildren<SettingsPageController>(true);
            for (var i = 0; i < controllers.Length; i++)
            {
                var controller = controllers[i];
                if (controller == null) continue;
                if (PrefabUtility.GetPrefabInstanceStatus(controller.gameObject) == PrefabInstanceStatus.NotAPrefab)
                    continue;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(controller.gameObject);
                if (source == null) continue;
                if (AssetDatabase.GetAssetPath(source) != ModernPrefabPath) continue;
                return controller.gameObject;
            }

            return null;
        }

        /// <summary>
        ///     Refuses if anything outside the removed subtree still serializes a reference into it. The controller's
        ///     settingsPanel is the one field this tool repairs, so it is skipped; every other hit is an error.
        /// </summary>
        private static void FindExternalReferences(GameObject root, Transform removedRoot, List<string> errors)
        {
            var removed = new HashSet<UnityEngine.Object>();
            var components = removedRoot.GetComponentsInChildren<Component>(true);
            for (var i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component == null) continue;
                removed.Add(component);
                removed.Add(component.gameObject);
            }

            var all = root.GetComponentsInChildren<Component>(true);
            for (var i = 0; i < all.Length; i++)
            {
                var component = all[i];
                if (component == null) continue;
                if (component is Transform) continue;
                if (component.transform == removedRoot || component.transform.IsChildOf(removedRoot)) continue;

                var serialized = new SerializedObject(component);
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (component is PauseMenuController && property.name == "settingsPanel") continue;

                    var value = property.objectReferenceValue;
                    if (value == null || !removed.Contains(value)) continue;
                    errors.Add(component.GetType().Name + "." + property.propertyPath + " references removed object " +
                               value.name + "; repair it first.");
                }
            }
        }

        private static void AppendList(StringBuilder report, string title, List<string> items)
        {
            report.AppendLine();
            report.AppendLine("--- " + title + " ---");
            if (items.Count == 0) report.AppendLine("(none)");
            for (var i = 0; i < items.Count; i++) report.AppendLine(items[i]);
        }

        private static void BackupPrefab()
        {
            var source = Full(PausePrefabPath);
            var destination = Full(BackupPath);
            var folder = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.Copy(source, destination, overwrite: true);
        }

        private static string Finish(StringBuilder report, string error, bool save)
        {
            if (!string.IsNullOrEmpty(error))
            {
                report.AppendLine();
                report.AppendLine("ERROR: " + error);
                if (save) report.AppendLine("Refused to save.");
            }

            var text = report.ToString();
            Write(ReportPath, text);
            return text;
        }

        private static void Write(string projectRelativePath, string text)
        {
            var fullPath = Full(projectRelativePath);
            var folder = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(fullPath, text);
        }

        private static string Full(string projectRelativePath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            var relative = projectRelativePath.Replace('/', Path.DirectorySeparatorChar);
            return Path.Combine(projectRoot, relative);
        }
    }
}
#endif
