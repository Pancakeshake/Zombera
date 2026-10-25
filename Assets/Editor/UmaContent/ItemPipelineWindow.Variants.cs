#if UNITY_EDITOR
// ItemPipelineWindow.Variants.cs
// Authoring the colour variants of an item.
//
// A variant is a DECISION, not a file - nothing on disk says a garment should also exist in blue - so it is
// authored here rather than discovered. The item it is attached to becomes the SHAPE: the variants share its
// mesh, its slot and its overlay, and differ only by a tint. That is why adding a colour costs one recipe,
// one ItemDefinition and one icon, and no mesh or texture at all (docs/uma-content-pipeline.md §19-22).
//
// ASSIGNMENTS ARE KEYED BY ITEM NAME, for the same reason presets are: a re-scan can reorder or add rows, and
// an index-keyed table would move one item's variants onto another. They are serialized so they survive the
// domain reload a live run causes.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class ItemPipelineWindow
    {
        [Serializable]
        private sealed class VariantAssignment
        {
            public string ItemName;
            public List<UmaContentVariant> Variants = new List<UmaContentVariant>();
        }

        [SerializeField] private List<VariantAssignment> _variantAssignments = new List<VariantAssignment>();
        [SerializeField] private string _variantEditingItem;

        /// <summary>Re-applies stored variants to freshly scanned candidates, which start with none.</summary>
        internal void ApplyStoredVariants()
        {
            for (var i = 0; i < _candidates.Count; i++)
                _candidates[i].AttachVariants(VariantsFor(_candidates[i].ItemName));
        }

        private List<UmaContentVariant> VariantsFor(string itemName)
        {
            var entry = EntryFor(itemName, create: false);
            return entry != null ? entry.Variants : null;
        }

        private VariantAssignment EntryFor(string itemName, bool create)
        {
            for (var i = 0; i < _variantAssignments.Count; i++)
            {
                if (string.Equals(_variantAssignments[i].ItemName, itemName, StringComparison.OrdinalIgnoreCase))
                    return _variantAssignments[i];
            }

            if (!create)
                return null;

            var added = new VariantAssignment { ItemName = itemName };
            _variantAssignments.Add(added);
            return added;
        }

        /// <summary>
        ///     The variant editor for ONE item.
        ///     <para>
        ///     Deliberately its own section rather than a column on the item rows. Those rows already reserve
        ///     400 px for fixed columns and give the name what is left; adding variable-width controls there
        ///     is how the window previously ended up wider than itself and clipped every row against the edge.
        ///     </para>
        /// </summary>
        private void DrawVariants()
        {
            EditorGUILayout.LabelField("Colour variants", EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                "A variant is a tint of its shape: it shares the mesh, slot and overlay, and costs one recipe, "
                + "one item and one icon. No mesh and no texture are duplicated.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2f);

            // Which item is being edited: exactly one ticked row, or the last one chosen. Refusing to guess
            // when several are ticked keeps a click from silently retargeting the editor.
            if (_selectedItems.Count == 1)
            {
                foreach (var name in _selectedItems)
                    _variantEditingItem = name;
            }

            if (_selectedItems.Count > 1)
            {
                EditorGUILayout.HelpBox(
                    _selectedItems.Count + " items are ticked. Tick exactly one to edit its colour variants.",
                    MessageType.Info);
                return;
            }

            var anyCandidate = false;
            for (var i = 0; i < _candidates.Count; i++)
            {
                if (string.Equals(_candidates[i].ItemName, _variantEditingItem, StringComparison.OrdinalIgnoreCase))
                    anyCandidate = true;
            }

            if (!anyCandidate)
            {
                EditorGUILayout.HelpBox(
                    "Tick an item above to give it colour variants. The item you tick becomes their SHAPE, so "
                    + "the variants are built from the same mesh.", MessageType.Info);
                return;
            }

            var entry = EntryFor(_variantEditingItem, create: true);

            EditorGUILayout.LabelField("Editing: " + _variantEditingItem, EditorStyles.miniBoldLabel);

            var removeAt = -1;
            for (var i = 0; i < entry.Variants.Count; i++)
            {
                var variant = entry.Variants[i];
                if (variant == null) continue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((i + 1) + ".", GUILayout.Width(20f));

                    variant.Name = EditorGUILayout.TextField(variant.Name, GUILayout.Width(140f));
                    variant.Colour = EditorGUILayout.ColorField(GUIContent.none, variant.Colour, false, false, false,
                        GUILayout.Width(52f));

                    // Say what is wrong HERE rather than at run time, where it would surface as a refusal on
                    // the shape instead of on the row that caused it.
                    //
                    // A DUPLICATE NAME IS NOT A SECOND VARIANT. It is refused here for the same reason
                    // AttachVariants refuses it: every path the factory writes comes from
                    // itemName + "_" + variantName, so the second row would load the first row's recipe, item
                    // and icon and overwrite them - one variant on disk, two reported.
                    var clash = UmaContentVariant.IndexOfName(entry.Variants, variant.Name);
                    var duplicate = clash >= 0 && clash != i;
                    if (variant.IsValid(out var reason) && !duplicate)
                    {
                        EditorGUILayout.LabelField("-> " + _variantEditingItem + "_" + variant.Name,
                            EditorStyles.miniLabel);
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(reason))
                            reason = "duplicate of variant " + (clash + 1) + " - both would write the same assets.";
                        var previous = GUI.color;
                        GUI.color = new Color(1f, 0.55f, 0.4f);
                        EditorGUILayout.LabelField(reason, EditorStyles.miniLabel);
                        GUI.color = previous;
                    }

                    if (GUILayout.Button("Remove", GUILayout.Width(70f)))
                        removeAt = i;
                }
            }

            if (removeAt >= 0)
                entry.Variants.RemoveAt(removeAt);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ Add variant", GUILayout.Width(120f)))
                    entry.Variants.Add(NextVariant(entry.Variants));

                if (entry.Variants.Count > 0 && GUILayout.Button("Clear", GUILayout.Width(64f)))
                    entry.Variants.Clear();

                var valid = 0;
                for (var i = 0; i < entry.Variants.Count; i++)
                {
                    var clash = UmaContentVariant.IndexOfName(entry.Variants, entry.Variants[i]?.Name);
                    if (entry.Variants[i] != null && entry.Variants[i].IsValid(out _) && (clash < 0 || clash == i))
                        valid++;
                }

                EditorGUILayout.LabelField(
                    entry.Variants.Count == 0
                        ? "none - this item will be built on its own"
                        : valid + " of " + entry.Variants.Count + " variant(s) valid",
                    EditorStyles.miniLabel);
            }

            // Attach straight away so the item row and the next run see the change without a re-scan.
            ApplyStoredVariants();
        }

        /// <summary>
        ///     A new row that starts VALID, because an added-then-forgotten row with a duplicate or empty name
        ///     would otherwise fail the whole item at run time. Colours come from a short cycle so two variants
        ///     are never accidentally identical.
        /// </summary>
        private static UmaContentVariant NextVariant(List<UmaContentVariant> existing)
        {
            var palette = new[]
            {
                new Color(0.78f, 0.13f, 0.12f), // red
                new Color(0.16f, 0.34f, 0.82f), // blue
                new Color(0.20f, 0.52f, 0.24f), // green
                new Color(0.90f, 0.75f, 0.20f), // yellow
                new Color(0.36f, 0.26f, 0.52f), // purple
                new Color(0.20f, 0.20f, 0.22f), // charcoal
            };
            var names = new[] { "Red", "Blue", "Green", "Yellow", "Purple", "Charcoal" };

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < existing.Count; i++)
                if (existing[i] != null && !string.IsNullOrEmpty(existing[i].Name))
                    used.Add(existing[i].Name);

            for (var i = 0; i < names.Length; i++)
            {
                if (used.Contains(names[i])) continue;
                return new UmaContentVariant(names[i], palette[i]);
            }

            // Every palette name taken: still produce something VALID rather than a duplicate.
            return new UmaContentVariant("Colour" + (existing.Count + 1), palette[existing.Count % palette.Length]);
        }
    }
}
#endif
