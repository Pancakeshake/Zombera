#if UNITY_EDITOR
// ItemPipelineWindow.Gui.cs
// Layout only. Every method here reads cached fields and paints them; nothing scans, runs or writes.
//
// The page reads top to bottom the way the World Builder hub does: what this is, where it looks, what it
// will do, then the work itself (presets per item, then the step view), then the evidence (stage order and
// the last report).

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class ItemPipelineWindow
    {
        private void OnGUI()
        {
            DrawSettings();

            EditorGUILayout.Space(6f);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawItems();
            EditorGUILayout.Space(6f);
            DrawVariants();
            EditorGUILayout.Space(6f);

            // START SITS AT THE END OF THE SETUP, not the top. Everything above it is a decision - presets,
            // variants - and everything below is either the scan that shows what was found or the evidence of
            // what ran, so the button belongs where the deciding stops.
            DrawRunControls();
            DrawScan();

            EditorGUILayout.Space(6f);
            DrawSteps();
            EditorGUILayout.Space(6f);
            DrawStageOrder();
            DrawLastReport();
            EditorGUILayout.EndScrollView();
        }

        private void DrawSettings()
        {
            EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                _inboxRoot = EditorGUILayout.TextField(
                    new GUIContent("Inbox root",
                        "Project-relative or absolute. Default: " + ItemPipelineDiscovery.DefaultInboxRoot),
                    _inboxRoot ?? string.Empty);

                if (GUILayout.Button("Browse…", GUILayout.Width(80f)))
                    BrowseForInbox();

                using (new EditorGUI.DisabledScope(
                           !Directory.Exists(ItemPipelineDiscovery.ResolveRoot(_inboxRoot))))
                {
                    if (GUILayout.Button("Reveal", GUILayout.Width(64f)))
                        EditorUtility.RevealInFinder(ItemPipelineDiscovery.ResolveRoot(_inboxRoot));
                }

                if (GUILayout.Button("Rescan", GUILayout.Width(64f)))
                {
                    Rescan();
                    GUI.FocusControl(null);
                }
            }

            DrawRaceAndStage();
        }

        private void DrawRaceAndStage()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var races = UmaContentPipelineRegistry.PlayableRaces;
                var raceIndex = Mathf.Max(0, Array.IndexOf(races, _sourceRace));
                var picked = EditorGUILayout.Popup("Source race", raceIndex, races);
                if (picked >= 0 && picked < races.Length)
                    _sourceRace = races[picked];
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                var names = Enum.GetNames(typeof(UmaContentStageId));

                // Hand-rolled rather than Array.IndexOf: the three-argument overload of Array.IndexOf is
                // (array, value, startIndex), not a comparer, so a comparer there does not compile.
                var stageIndex = 0;
                for (var i = 0; i < names.Length; i++)
                {
                    if (!string.Equals(names[i], _targetStage, StringComparison.OrdinalIgnoreCase))
                        continue;

                    stageIndex = i;
                    break;
                }

                var picked = EditorGUILayout.Popup("Target stage", stageIndex, names);
                if (picked >= 0 && picked < names.Length)
                    _targetStage = names[picked];
            }

            EditorGUILayout.LabelField(
                "Race and target stage are per RUN, not per item: one batch builds against one race and "
                + "stops at one stage. The preset supplies only the category.", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawRunControls()
        {
            EditorGUILayout.Space(4f);

            _dryRun = EditorGUILayout.ToggleLeft(
                "Dry run (resolve every closure, execute nothing, write nothing under Assets/)", _dryRun);

            EditorGUILayout.HelpBox(
                _dryRun
                    ? "Dry run is ON — the plan below is what would run. No stage executes."
                    : "Dry run is OFF — this will create and overwrite assets under Assets/.",
                _dryRun ? MessageType.None : MessageType.Warning);

            var runnable = CountRunnable();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(AnyJobRunning || runnable == 0))
                {
                    var label = (_dryRun ? "Start (dry run, " : "Start (") + runnable + " item(s))";

                    // Compact and fixed-width. It used to be a full-width bar at Height(26f), which made the
                    // one control that merely KICKS OFF the run the visually dominant thing on the page - the
                    // presets and variants above it are where the actual work is decided.
                    if (GUILayout.Button(label, GUILayout.Width(150f)))
                        QueueRun();
                }

                using (new EditorGUI.DisabledScope(AnyJobRunning))
                {
                    if (GUILayout.Button("Validate mapping", GUILayout.Width(120f)))
                        global::UnityEngine.Debug.Log(
                            "[ItemPipeline] " + UmaContentPipelineRegistry.ValidateReport());
                }

                GUILayout.FlexibleSpace();
            }

            DrawJobStatus();
        }

        private void DrawJobStatus()
        {
            if (AnyJobRunning)
            {
                var ours = string.Equals(EditorJobQueue.RunningJobName, ItemPipelineBatch.JobName,
                    StringComparison.Ordinal);

                EditorGUILayout.HelpBox(
                    ours
                        ? "Running the Item Pipeline batch. The window reloads the report and re-scans when it "
                          + "finishes."
                        : "Another tool's job is running (" + EditorJobQueue.RunningJobName
                          + "). One job at a time, so this window waits.",
                    MessageType.Info);
                return;
            }

            if (_scanned && _candidates.Count > 0 && CountRunnable() == 0)
            {
                EditorGUILayout.HelpBox(
                    "Every model is currently refused — " + CountRefused() + " of " + _candidates.Count
                    + ". Assign a preset to the ones that only need one.", MessageType.Warning);
            }
        }

        private void DrawItems()
        {
            var header = "Items — " + CountRunnable() + " ready, " + CountRefused() + " refused";
            EditorGUILayout.LabelField(header, EditorStyles.boldLabel);

            if (_candidates.Count == 0)
            {
                EditorGUILayout.LabelField("(nothing found)", EditorStyles.miniLabel);
                EditorGUILayout.LabelField(ItemPipelineDiscovery.ResolveRoot(_inboxRoot),
                    EditorStyles.miniLabel);
                return;
            }

            DrawPresetToolbar();
            EditorGUILayout.Space(4f);

            // Say exactly what is blocking, and where to click. "1 refused" on its own reads as broken;
            // the item is only waiting for a decision, and there is one control that supplies it.
            var needsPreset = 0;
            for (var i = 0; i < _candidates.Count; i++)
            {
                var candidate = _candidates[i];
                if (candidate.Status == ItemPipelineCandidateStatus.Resolved && !candidate.HasPreset)
                    needsPreset++;
            }

            if (needsPreset > 0)
            {
                EditorGUILayout.HelpBox(
                    needsPreset + " item(s) still need a preset. Open the dropdown beside an item and pick "
                    + "one — that IS the category the pipeline will build. Tick rows and use Bulk assign to "
                    + "do several at once.",
                    MessageType.Warning);
            }

            _scrollItems = EditorGUILayout.BeginScrollView(_scrollItems, GUILayout.Height(220f));
            for (var i = 0; i < _candidates.Count; i++)
                DrawItemRow(_candidates[i]);
            EditorGUILayout.EndScrollView();
        }

        /// <summary>
        ///     What the last scan found. Its own section rather than the tail of <see cref="DrawItems" />, so the
        ///     report still shows when the inbox is empty - DrawItems returns early in that case, and the scan
        ///     text is exactly what explains why nothing is listed.
        /// </summary>
        private void DrawScan()
        {
            // A FOLDOUT, CLOSED BY DEFAULT. The scan text is evidence, not a control: it was a permanent 60 px text block
            // between the run controls and the timing bars, which pushed the bars - the thing this page is actually read
            // for - below the fold on a small window. Its header carries the one line worth seeing without opening it.
            _showScan = EditorGUILayout.Foldout(_showScan, ScanHeader(), true);
            if (!_showScan) return;

            EditorGUI.indentLevel++;
            EditorGUILayout.TextArea(_scanReport ?? string.Empty, GUILayout.MinHeight(60f));
            EditorGUI.indentLevel--;
        }

        /// <summary>First line of the scan report, so the foldout says what happened without being opened.</summary>
        private string ScanHeader()
        {
            if (string.IsNullOrEmpty(_scanReport)) return "Scan — not scanned yet";

            var firstLine = _scanReport.Split('\n')[0].Trim();
            return "Scan — " + (firstLine.Length > 90 ? firstLine.Substring(0, 90) + "…" : firstLine);
        }

        private void DrawLastReport()
        {
            EditorGUILayout.Space(6f);
            _showRunReport = EditorGUILayout.Foldout(_showRunReport, "Last run report", true);
            if (!_showRunReport)
                return;

            EditorGUI.indentLevel++;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(ItemPipelineBatch.ReportRelativePath, EditorStyles.miniLabel);
                if (GUILayout.Button("Reload", GUILayout.Width(70f)))
                {
                    LoadLastReport();
                    LoadSteps();
                }
            }

            EditorGUILayout.TextArea(_lastRunReport ?? string.Empty, GUILayout.MinHeight(150f));
            EditorGUI.indentLevel--;
        }
    }
}
#endif
