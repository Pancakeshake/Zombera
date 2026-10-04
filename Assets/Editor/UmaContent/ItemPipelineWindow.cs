#if UNITY_EDITOR
// ItemPipelineWindow.cs
// The Item Pipeline window: an inbox of models in, each assigned a PRESET, run as one batch.
//
// SIBLING OF THE WORLD BUILDER HUB (CityPipelineRunnerWindow) and deliberately shaped like it: the window
// owns its own open path, it never hard-codes a stage order (it reads the registry), and it starts work
// only by queueing an EditorJobQueue job. The step view below the settings is modelled on the hub's - one
// collapsible section per stage family, a duration and a failure count per step.
//
// THE CATEGORY IS CHOSEN, NOT INFERRED. Each item row carries a preset dropdown, so the routing decision
// is visible and explicit instead of being encoded in a folder name. Multi-select assignment exists
// because the common case is "everything I just exported is Chest".
//
// NOTHING HERE DOES REAL WORK. OnGUI reads cached fields and paints them. The scan runs when the operator
// asks for it or when a job finishes, never per frame, and the pipeline itself runs on the job queue.
//
// See docs/uma-content-pipeline.md.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Picks a preset per item and runs the UMA content pipeline over all of them in one job.</summary>
    public sealed partial class ItemPipelineWindow : EditorWindow
    {
        private const string InboxPrefKey = "Zombera.ItemPipeline.InboxRoot";
        private const string RacePrefKey = "Zombera.ItemPipeline.SourceRace";
        private const string StagePrefKey = "Zombera.ItemPipeline.TargetStage";
        private const string DryRunPrefKey = "Zombera.ItemPipeline.DryRun";

        /// <summary>
        ///     The inbox root this window used before it moved inside <c>Assets/</c>. A stored preference
        ///     holding it is migrated on load, because otherwise the new default never takes effect for
        ///     anyone who has already opened this window once.
        /// </summary>
        private const string LegacyInboxRoot = "artifacts/uma-content/inbox";

        // Serialized so the window survives a domain reload (which a live run will cause) with the operator's
        // settings intact. EditorPrefs mirror them across sessions; these carry them across the reload.
        [SerializeField] private string _inboxRoot = ItemPipelineDiscovery.DefaultInboxRoot;
        [SerializeField] private string _sourceRace = "HumanMale";
        [SerializeField] private string _targetStage = "Verify";

        [Tooltip(
            "Plan only. The registry is validated and every item's stage closure is resolved and reported, " +
            "but no stage executes, so nothing under Assets/ is created or modified.")]
        [SerializeField] private bool _dryRun = true;

        /// <summary>
        ///     Per-item preset choice, as two parallel lists because Unity cannot serialize a Dictionary.
        ///     Serialized so the operator's assignments survive the domain reload a live run causes - losing
        ///     them mid-run would be worse than losing the scan.
        /// </summary>
        [SerializeField] private List<string> _assignedItemNames = new();

        [SerializeField] private List<UmaPipelinePreset> _assignedPresets = new();

        [NonSerialized] private List<ItemPipelineCandidate> _candidates = new();
        [NonSerialized] private List<UmaPipelinePreset> _presets = new();

        /// <summary>
        ///     Popup labels, cached rather than rebuilt per frame: EditorGUILayout.Popup needs a string[], and
        ///     allocating one on every OnGUI pass would churn for no reason.
        /// </summary>
        [NonSerialized] private string[] _presetNamesArray = { "(none)" };

        /// <summary>Index into <see cref="ItemPipelineWindow._presetNamesArray" /> for the bulk-assign popup.</summary>
        [NonSerialized] private int _bulkPresetIndex;

        /// <summary>Item names ticked for multi-select assignment.</summary>
        [NonSerialized] private readonly HashSet<string> _selectedItems =
            new(StringComparer.OrdinalIgnoreCase);

        [NonSerialized] private List<ItemPipelineBatch.StageStep> _steps = new();
        [NonSerialized] private readonly HashSet<string> _collapsedSections =
            new(StringComparer.OrdinalIgnoreCase);

        [NonSerialized] private string _scanReport = "(not scanned yet)";
        [NonSerialized] private string _stageOrder = string.Empty;
        [NonSerialized] private string _lastRunReport = "(no run yet)";
        [NonSerialized] private string _presetStatus = string.Empty;

        [NonSerialized] private Vector2 _scroll;
        [NonSerialized] private Vector2 _scrollSteps;
        [NonSerialized] private Vector2 _scrollItems;
        [NonSerialized] private bool _showStageOrder;
        [NonSerialized] private bool _showRunReport = true;

        /// <summary>True while THIS window's job is the one running, so the UI can lock its own controls.</summary>
        [NonSerialized] private bool _ourJobRunning;

        [NonSerialized] private bool _scanned;

        /// <summary>
        ///     The front door. Owned here rather than by the menu file so the size and docking behaviour have
        ///     exactly one definition - see ZomberaMainDevelopmentToolsMenu for why every menu item forwards.
        /// </summary>
        public static void ShowWindow()
        {
            var window = GetWindow<ItemPipelineWindow>("Item Pipeline");
            window.minSize = new Vector2(560f, 640f);
            window.Show();
        }

        private void OnEnable()
        {
            // Migrate a stored root that still points at the old out-of-Assets location, so the move to
            // Assets/00_Inbox/Models actually takes effect rather than being masked by an old preference.
            var storedInboxRoot = EditorPrefs.GetString(InboxPrefKey, ItemPipelineDiscovery.DefaultInboxRoot);
            if (storedInboxRoot == LegacyInboxRoot)
            {
                storedInboxRoot = ItemPipelineDiscovery.DefaultInboxRoot;
                EditorPrefs.SetString(InboxPrefKey, storedInboxRoot);
            }

            _inboxRoot = storedInboxRoot;
            _sourceRace = EditorPrefs.GetString(RacePrefKey, "HumanMale");
            _targetStage = EditorPrefs.GetString(StagePrefKey, "Verify");
            _dryRun = EditorPrefs.GetBool(DryRunPrefKey, true);

            EditorApplication.update += OnEditorUpdate;
            ReloadPresets();
            Rescan();
            LoadLastReport();
            LoadSteps();
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;

            EditorPrefs.SetString(InboxPrefKey, _inboxRoot ?? string.Empty);
            EditorPrefs.SetString(RacePrefKey, _sourceRace ?? "HumanMale");
            EditorPrefs.SetString(StagePrefKey, _targetStage ?? "Verify");
            EditorPrefs.SetBool(DryRunPrefKey, _dryRun);
        }

        /// <summary>
        ///     The window's only poll. It reads two statics - cheap - and does real work only on the
        ///     running -> idle EDGE, where it reloads the reports and re-scans once.
        /// </summary>
        private void OnEditorUpdate()
        {
            var ours = EditorJobQueue.IsRunning &&
                       string.Equals(EditorJobQueue.RunningJobName, ItemPipelineBatch.JobName,
                           StringComparison.Ordinal);

            if (ours)
            {
                _ourJobRunning = true;
                Repaint();
                return;
            }

            if (!_ourJobRunning)
                return;

            _ourJobRunning = false;
            LoadLastReport();
            LoadSteps();
            Rescan();
            Repaint();
        }

        /// <summary>
        ///     Re-reads the presets, the inbox and the registry's stage order, then re-applies the stored
        ///     preset assignments. Filesystem + AssetDatabase reads only, no writes.
        /// </summary>
        internal void Rescan()
        {
            _candidates = ItemPipelineDiscovery.Scan(_inboxRoot, out _scanReport);
            _stageOrder = UmaContentPipelineRegistry.DescribePipeline();
            ApplyStoredAssignments();
            ApplyStoredVariants();
            _scanned = true;
        }

        /// <summary>Re-reads the preset assets and the display names used by the dropdowns.</summary>
        internal void ReloadPresets()
        {
            _presets = UmaPipelinePresetLibrary.LoadAll();

            var names = new string[_presets.Count + 1];
            names[0] = "(none)";
            for (var i = 0; i < _presets.Count; i++)
                names[i + 1] = _presets[i].DisplayName;

            _presetNamesArray = names;
        }

        internal void LoadLastReport() => _lastRunReport = ItemPipelineBatch.LastReport();

        /// <summary>
        ///     Per-stage totals from the last live run. Read from disk rather than held in memory because a
        ///     live run causes a domain reload, which would clear any static.
        /// </summary>
        internal void LoadSteps() => _steps = ItemPipelineBatch.ReadStageSummary();

        private int CountRunnable()
        {
            var count = 0;
            for (var i = 0; i < _candidates.Count; i++)
            {
                if (_candidates[i].IsRunnable)
                    count++;
            }

            return count;
        }

        private int CountRefused() => _candidates.Count - CountRunnable();

        private bool AnyJobRunning => EditorJobQueue.IsRunning;

        /// <summary>
        ///     Queues the batch through the same entry point MCP uses, so the window cannot drift from the
        ///     console path. The result string is shown verbatim - a refusal is information, not an error to
        ///     swallow.
        /// </summary>
        private void QueueRun()
        {
            var outcome = ItemPipelineBatch.QueueCandidates(
                _inboxRoot, _candidates, _sourceRace, _targetStage, _dryRun);

            _lastRunReport = outcome + "\n\n" + ItemPipelineBatch.LastReport();

            if (outcome.StartsWith("refused", StringComparison.Ordinal))
                global::UnityEngine.Debug.LogWarning("[ItemPipeline] " + outcome);
            else
                global::UnityEngine.Debug.Log("[ItemPipeline] " + outcome);

            Repaint();
        }

        private void BrowseForInbox()
        {
            // OpenFolderPanel is modal, so it is deferred out of this OnGUI pass - calling it inline can
            // throw ExitGUIException and abort the rest of the layout.
            EditorApplication.delayCall += () =>
            {
                var picked = EditorUtility.OpenFolderPanel(
                    "Select the inbox folder of Blender exports", _inboxRoot, string.Empty);
                if (string.IsNullOrEmpty(picked))
                    return;

                _inboxRoot = picked;
                Rescan();
                Repaint();
            };
        }

        /// <summary>Creates one preset per usable wardrobe slot and per weapon category. Idempotent.</summary>
        private void CreateDefaultPresets()
        {
            _presetStatus = UmaPipelinePresetLibrary.CreateDefaults();
            ReloadPresets();
            ApplyStoredAssignments();
            global::UnityEngine.Debug.Log("[ItemPipeline] " + _presetStatus);
        }
    }
}
#endif
