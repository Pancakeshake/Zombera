#if UNITY_EDITOR
// ItemPipelineWindow.Presets.cs
// Choosing what each item IS.
//
// A preset supplies the category the pipeline used to read from the inbox folder name, so this file owns
// the one decision that routes an item to a branch of the stage DAG. It is per item, with multi-select
// because the common case is "everything I just exported is Chest".
//
// ASSIGNMENTS ARE KEYED BY ITEM NAME, not by candidate index. A re-scan can reorder or add rows, and an
// index-keyed table would then silently move one item's preset onto another - which is exactly the
// wrong-recipe failure the old refusal logic existed to prevent. The two lists are serialized so they
// survive the domain reload a live run causes.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class ItemPipelineWindow
    {
        /// <summary>
        ///     Re-applies the stored choices to the freshly scanned candidates. Called after every scan,
        ///     because Scan builds new candidate objects and they start with no preset.
        /// </summary>
        internal void ApplyStoredAssignments()
        {
            for (var i = 0; i < _candidates.Count; i++)
            {
                var candidate = _candidates[i];
                candidate.AttachPreset(PresetFor(candidate.ItemName));
            }
        }

        private UmaPipelinePreset PresetFor(string itemName)
        {
            for (var i = 0; i < _assignedItemNames.Count && i < _assignedPresets.Count; i++)
            {
                if (string.Equals(_assignedItemNames[i], itemName, StringComparison.OrdinalIgnoreCase))
                    return _assignedPresets[i];
            }

            return null;
        }

        private void SetPreset(string itemName, UmaPipelinePreset preset)
        {
            for (var i = 0; i < _assignedItemNames.Count; i++)
            {
                if (!string.Equals(_assignedItemNames[i], itemName, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Keep the two lists the same length even if a serialization round-trip ever shortened one.
                while (_assignedPresets.Count <= i)
                    _assignedPresets.Add(null);
                _assignedPresets[i] = preset;
                return;
            }

            _assignedItemNames.Add(itemName);
            _assignedPresets.Add(preset);
        }

        private void AssignToSelected(UmaPipelinePreset preset)
        {
            if (_selectedItems.Count == 0)
                return;

            var assigned = 0;
            for (var i = 0; i < _candidates.Count; i++)
            {
                if (!_selectedItems.Contains(_candidates[i].ItemName))
                    continue;

                SetPreset(_candidates[i].ItemName, preset);
                assigned++;
            }

            ApplyStoredAssignments();
            _presetStatus = "assigned '" + (preset != null ? preset.DisplayName : "(none)") + "' to "
                            + assigned + " item(s).";
        }

        private void SelectAllItems()
        {
            for (var i = 0; i < _candidates.Count; i++)
                _selectedItems.Add(_candidates[i].ItemName);
        }

        private int IndexOfPreset(UmaPipelinePreset preset)
        {
            if (preset == null)
                return 0;

            for (var i = 0; i < _presets.Count; i++)
            {
                if (_presets[i] == preset)
                    return i + 1; // entry 0 is "(none)"
            }

            return 0;
        }

        /// <summary>
        ///     The preset toolbar: create the defaults, and assign in bulk to the ticked items.
        ///     <para>
        ///     BULK ASSIGN IS A POPUP, NOT A BUTTON PER PRESET. With 29 presets a row of buttons is ~2800 px
        ///     wide, which makes the whole window's content wider than the window and clips every other row
        ///     against the edge - including the header that says a preset has to be chosen. A popup costs
        ///     one more click and cannot outgrow the window.
        ///     </para>
        /// </summary>
        private void DrawPresetToolbar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Create Default Presets", GUILayout.Width(160f)))
                    CreateDefaultPresets();

                if (GUILayout.Button("Reload", GUILayout.Width(64f)))
                {
                    ReloadPresets();
                    ApplyStoredAssignments();
                }

                EditorGUILayout.LabelField(
                    _presets.Count == 0
                        ? "NO PRESETS - press Create Default Presets"
                        : _presets.Count + " preset(s) available",
                    EditorStyles.miniLabel);
            }

            // The popup is an index into _presets, and deleting a preset asset leaves this [NonSerialized]
            // field past the end of the shortlist ReloadPresets rebuilds - no domain reload happens, so it
            // survives. Reset it to "(none)" rather than clamping to the last preset: after a delete, clamping
            // would leave bulk-assign pointed at a preset the operator never chose, one click from applying it.
            if (_bulkPresetIndex < 0 || _bulkPresetIndex > _presets.Count)
                _bulkPresetIndex = 0;

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Bulk assign", GUILayout.Width(76f));
                _bulkPresetIndex = EditorGUILayout.Popup(_bulkPresetIndex, _presetNamesArray);

                using (new EditorGUI.DisabledScope(
                           _selectedItems.Count == 0 || _bulkPresetIndex <= 0
                           || _bulkPresetIndex > _presets.Count))
                {
                    if (GUILayout.Button("to " + _selectedItems.Count + " selected", GUILayout.Width(120f)))
                        AssignToSelected(_presets[_bulkPresetIndex - 1]);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select all", GUILayout.Width(80f)))
                    SelectAllItems();
                if (GUILayout.Button("Clear selection", GUILayout.Width(110f)))
                    _selectedItems.Clear();

                EditorGUILayout.LabelField(_selectedItems.Count + " selected", EditorStyles.miniLabel);
            }

            if (!string.IsNullOrEmpty(_presetStatus))
                EditorGUILayout.LabelField(_presetStatus, EditorStyles.wordWrappedMiniLabel);
        }

        /// <summary>
        ///     One item row: a tick box, the item, and the preset dropdown that decides its category. The
        ///     dropdown is drawn even for a refused row so the reason stays visible next to the control that
        ///     would fix a missing preset.
        /// </summary>
        private void DrawItemRow(ItemPipelineCandidate candidate)
        {
            // Same reservation as the step rows: the tick box, dropdown and the two right-hand columns are
            // fixed, and the item name gets what remains so it can never push them past the window edge.
            const float ColumnsWidth = 400f;
            var nameWidth = Mathf.Max(60f, EditorGUIUtility.currentViewWidth - ColumnsWidth - 28f);

            using (new EditorGUILayout.HorizontalScope())
            {
                var selected = _selectedItems.Contains(candidate.ItemName);
                var nowSelected = EditorGUILayout.ToggleLeft(string.Empty, selected, GUILayout.Width(18f));
                if (nowSelected != selected)
                {
                    if (nowSelected)
                        _selectedItems.Add(candidate.ItemName);
                    else
                        _selectedItems.Remove(candidate.ItemName);
                }

                var index = IndexOfPreset(candidate.Preset);
                var picked = EditorGUILayout.Popup(index, _presetNamesArray, GUILayout.Width(160f));
                if (picked != index)
                {
                    SetPreset(candidate.ItemName, picked <= 0 ? null : _presets[picked - 1]);
                    candidate.AttachPreset(picked <= 0 ? null : _presets[picked - 1]);
                }

                var previous = GUI.color;
                GUI.color = ColorFor(candidate);
                EditorGUILayout.LabelField(candidate.ItemName, EditorStyles.miniLabel,
                    GUILayout.Width(nameWidth));

                if (candidate.HasPreset)
                {
                    EditorGUILayout.LabelField(
                        "[" + candidate.Kind + " " + candidate.Category + "]", EditorStyles.miniLabel,
                        GUILayout.Width(150f));
                }
                else
                {
                    EditorGUILayout.LabelField(string.Empty, EditorStyles.miniLabel, GUILayout.Width(150f));
                }

                GUI.color = previous;

                EditorGUILayout.LabelField(candidate.IsRunnable ? "ready" : "refused",
                    EditorStyles.miniLabel, GUILayout.Width(54f));
            }

            if (!candidate.IsRunnable && !string.IsNullOrEmpty(candidate.BlockReason))
                EditorGUILayout.LabelField("      " + candidate.BlockReason,
                    EditorStyles.wordWrappedMiniLabel);
        }

        private static Color ColorFor(ItemPipelineCandidate candidate)
        {
            if (candidate.IsRunnable)
                return new Color(0.40f, 0.85f, 0.40f);

            // A model with no preset is not an error, it is an unfinished decision - amber, not red.
            return candidate.Status == ItemPipelineCandidateStatus.Resolved
                ? new Color(0.95f, 0.70f, 0.20f)
                : new Color(1f, 0.45f, 0.45f);
        }
    }
}
#endif
