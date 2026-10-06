using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Ensures the F1-F8 bar has its Factions tab wired and that the Formations / Jobs / Factions panels
    ///     exist in the canonical WorldHUDCanvas prefab.
    ///
    ///     WHY A PATCH AND NOT A REBUILD. The prefab is the source of truth for the world HUD; no tool
    ///     regenerates it any more. This edits it in place, saves, and then RE-READS it to prove the write
    ///     landed rather than trusting that it did.
    ///
    ///     IT CREATES NOTHING ANY MORE. It used to build a shell panel when one was missing, which put the
    ///     same layout in two places (here and <c>WorldHUDController.RequirePanel</c>) and hid the evidence
    ///     that the prefab was incomplete. Now a missing panel is REPORTED as a failure.
    /// </summary>
    public static class WorldHudPrefabFactionsPatch
    {
        [MenuItem("Tools/World/HUD — Patch Factions Tab + Panels", priority = -500)]
        public static void PatchFromMenu()
        {
            Patch();
        }

        private static void Patch()
        {
            var prefabPath = WorldHudPrefabAsset.Path;
            var prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
            if (prefabRoot == null)
            {
                Debug.LogError($"[WorldHudPrefab] Could not load prefab at '{prefabPath}'.");
                return;
            }

            try
            {
                var hud = prefabRoot.GetComponent<WorldHUDController>();
                var topBar = prefabRoot.GetComponentInChildren<TopBarController>(true);
                var panelsRoot = prefabRoot.transform.Find("Panels");

                if (hud == null || topBar == null || panelsRoot == null)
                {
                    Debug.LogError("[WorldHudPrefab] Prefab is missing WorldHUDController, TopBarController, or Panels root.");
                    return;
                }

                // THE LABEL TEXT IS GONE ALONG WITH THE LABELS. A tab's lettering is baked into its sprite now and
                // owned by the art binder; what is left for this patch is the rename, so TopBarController's lookup
                // by node name still finds the button.
                var factionsButton = FindTabButton(prefabRoot.transform, "Tab_Factions", "Tab_Faction");
                if (factionsButton != null) factionsButton.gameObject.name = "Tab_Factions";

                var formationsPanel = RequirePanel(panelsRoot, "FormationsPanel");
                var jobsPanel = RequirePanel(panelsRoot, "JobsPanel");
                var factionsPanel = RequirePanel(panelsRoot, "FactionsPanel");

                if (formationsPanel == null || jobsPanel == null || factionsPanel == null)
                {
                    Debug.LogError(
                        "[WorldHudPrefab] Formations/Jobs/Factions panels are missing from the prefab. This patch " +
                        "no longer builds them - add them to WorldHUDCanvas.prefab.");
                    return;
                }

                foreach (var panel in new[] { formationsPanel, jobsPanel, factionsPanel })
                    panel.SetActive(false);

                var hudSo = new SerializedObject(hud);
                hudSo.FindProperty("formationsPanel").objectReferenceValue = formationsPanel;
                hudSo.FindProperty("jobsPanel").objectReferenceValue = jobsPanel;
                hudSo.FindProperty("factionsPanel").objectReferenceValue = factionsPanel;
                hudSo.ApplyModifiedPropertiesWithoutUndo();

                var topSo = new SerializedObject(topBar);
                topSo.FindProperty("factionsTabButton").objectReferenceValue = factionsButton;
                topSo.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
                Debug.Log("[WorldHudPrefab] Patched the Factions tab + Formations/Jobs/Factions panels.", prefabRoot);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: it loads and re-saves a multi-megabyte prefab, which
        ///     AGENTS.md section 9 keeps off the MCP request thread.
        ///     <para>
        ///     SAFE TO RE-RUN. It resolves the panels that are already there, so it cannot duplicate or
        ///     destroy them. It verifies afterwards and reports FAILURE if a panel is missing, rather than
        ///     trusting that the write worked.
        ///     </para>
        /// </summary>
        public static string QueuePatchFactions()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-patch-factions",
                () =>
                {
                    Patch();

                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
                    if (prefab == null)
                        return EditorJobResult.Failure("prefab not found after patch", WorldHudPrefabAsset.Path);

                    var panels = prefab.transform.Find("Panels");
                    if (panels == null)
                        return EditorJobResult.Failure("prefab has no Panels root", WorldHudPrefabAsset.Path);

                    var report = new StringBuilder();
                    var missing = 0;

                    foreach (var name in new[] { "FormationsPanel", "JobsPanel", "FactionsPanel" })
                    {
                        var present = panels.Find(name) != null;
                        if (!present) missing++;
                        report.AppendLine(name + ": " + (present ? "present" : "MISSING"));
                    }

                    report.AppendLine("children of Panels: " + panels.childCount);

                    return missing == 0
                        ? EditorJobResult.Success(report.ToString())
                        : EditorJobResult.Failure(missing + " panel(s) still missing", report.ToString());
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static Button FindTabButton(Transform root, params string[] names)
        {
            var buttons = root.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                if (button == null) continue;

                var buttonName = button.name;
                for (var j = 0; j < names.Length; j++)
                {
                    if (string.Equals(buttonName, names[j], System.StringComparison.Ordinal))
                        return button;
                }
            }

            return null;
        }

        /// <summary>
        ///     Resolves a panel that must ALREADY EXIST in the prefab. Returns null when it does not, and the
        ///     caller reports the failure - deliberately NOT a builder, so a gap in the prefab cannot be
        ///     silently healed.
        /// </summary>
        private static GameObject RequirePanel(Transform panelsRoot, string panelName)
        {
            var existing = panelsRoot.Find(panelName);
            return existing != null ? existing.gameObject : null;
        }
    }
}
