#region

using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI.SquadManagement;

#endregion

namespace Zombera.UI
{
    public sealed partial class WorldHUDController
    {
        private const string TabContentChildName = "TabContent";

        private void EnsureFormationsJobsPanels()
        {
            ResolveFormationsJobsReferences();
            EnsureFormationsPanelController();
            EnsureJobsPanelController();
        }

        private void ResolveFormationsJobsReferences()
        {
            if (panelsRoot == null)
                panelsRoot = transform.Find("Panels") as RectTransform;

            if (panelsRoot == null) return;

            if (formationsPanel == null)
            {
                var formations = panelsRoot.Find("FormationsPanel");
                if (formations != null) formationsPanel = formations.gameObject;
            }

            if (jobsPanel == null)
            {
                var jobs = panelsRoot.Find("JobsPanel");
                if (jobs != null) jobsPanel = jobs.gameObject;
            }
        }

        private void EnsureFormationsPanelController()
        {
            formationsPanel = RequirePanel(formationsPanel, "FormationsPanel");
            if (formationsPanel == null) return;

            var host = RequireTabContentHost(formationsPanel.transform);
            if (host == null) return;

            _formationsTab = formationsPanel.GetComponent<FormationsTabController>();
            if (_formationsTab == null)
                _formationsTab = formationsPanel.AddComponent<FormationsTabController>();

            if (host.childCount == 0)
                _formationsTab.Build(host, TMP_Settings.defaultFontAsset, null, null);
        }

        private void EnsureJobsPanelController()
        {
            jobsPanel = RequirePanel(jobsPanel, "JobsPanel");
            if (jobsPanel == null) return;

            var host = RequireTabContentHost(jobsPanel.transform);
            if (host == null) return;

            _jobsTab = jobsPanel.GetComponent<JobsTabController>();
            if (_jobsTab == null)
                _jobsTab = jobsPanel.AddComponent<JobsTabController>();

            if (host.childCount == 0)
                _jobsTab.Build(host, TMP_Settings.defaultFontAsset, null, null);
        }

        /// <summary>
        ///     Resolves a panel that has to ALREADY EXIST, and says so loudly when it does not.
        ///     <para>
        ///     This used to BUILD the panel here, and that was wrong twice over. It put one layout in two
        ///     places - this file and the editor tool's panel shell builder - and it healed away the evidence
        ///     that the prefab was incomplete. A HUD that repairs itself can never report its own rot, which
        ///     is exactly how the canonical prefab sat stale without anyone noticing. The editor-side half of
        ///     that duplication is gone now too: WorldHUDCanvas.prefab is the single source of truth and no
        ///     tool regenerates it.
        ///     </para>
        ///     <para>
        ///     Panels are STRUCTURE, not data: there are always exactly three of them. Runtime creation is for
        ///     things whose COUNT is data-driven. See AGENTS.md section 3, "Hidden Runtime Wiring".
        ///     </para>
        /// </summary>
        private GameObject RequirePanel(GameObject resolved, string panelName)
        {
            if (resolved != null) return resolved;

            if (panelsRoot == null)
                panelsRoot = transform.Find("Panels") as RectTransform;

            if (panelsRoot == null)
            {
                Debug.LogError("[WorldHUDController] The HUD has no 'Panels' root, so no panel can be resolved.");
                return null;
            }

            var found = panelsRoot.Find(panelName);
            if (found != null) return found.gameObject;

            Debug.LogError("[WorldHUDController] HUD panel '" + panelName + "' is missing. It must be authored " +
                           "in the WorldHUDCanvas prefab; this code deliberately no longer creates panels at " +
                           "runtime, because doing so hid the drift it was papering over.");
            return null;
        }

        /// <summary>
        ///     Resolves the panel's content host. Like <see cref="RequirePanel" /> this REPORTS a missing host
        ///     rather than creating one, so an incomplete prefab is visible instead of silently repaired.
        /// </summary>
        private static RectTransform RequireTabContentHost(Transform panelTransform)
        {
            var existing = panelTransform.Find(TabContentChildName) as RectTransform;
            if (existing != null) return existing;

            Debug.LogError("[WorldHUDController] Panel '" + panelTransform.name + "' has no '" +
                           TabContentChildName + "' child; it must be authored in the WorldHUDCanvas prefab.");
            return null;
        }

        private void RefreshFormationsJobsTab(TabId tab)
        {
            if (tab == TabId.Formations) _formationsTab?.RefreshFromRuntime();
            if (tab == TabId.Jobs) _jobsTab?.RefreshFromRuntime();
        }
    }
}
