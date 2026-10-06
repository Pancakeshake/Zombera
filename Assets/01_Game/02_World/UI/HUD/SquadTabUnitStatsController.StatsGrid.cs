using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;

namespace Zombera.UI
{
    /// <summary>
    ///     Reads the SKILLS card's stat rows out of the prefab and writes live values into them.
    /// </summary>
    /// <remarks>
    ///     THE ROWS ARE PREFAB-OWNED, NOT GENERATED AT RUNTIME. They are authored into
    ///     <c>WorldHUDCanvas.prefab</c> by <c>WorldHudPrefabSquadPanelPatch</c>, one
    ///     <c>Stat_&lt;UnitStatKey&gt;</c> node per trainable stat, grouped into section containers with a
    ///     header above each.
    ///     <para>
    ///         That replaced a runtime generator, and the reason is visibility: generated rows exist only
    ///         while the game is running, so the card could not be laid out, inspected or screenshotted in
    ///         the Scene View, and cloning from an authored template meant the template had to survive in
    ///         the prefab for the scheme to work at all.
    ///     </para>
    ///     <para>
    ///         Nothing here is hand-wired per stat. Rows are discovered by NAME — <c>Stat_Strength</c>,
    ///         <c>Stat_Shooting</c>, and so on — and the suffix is parsed as a <see cref="UnitStatKey" />,
    ///         so a stat added to the catalog and authored into the prefab shows up with no change to this
    ///         file, and the twenty-two hand-written serialized fields this card used to carry stay gone.
    ///     </para>
    /// </remarks>
    public sealed partial class SquadTabUnitStatsController
    {
        private const string StatRowPrefix = "Stat_";
        private const string StatValueChildName = "Value";

        /// <summary>
        ///     The stat whose readout the panel opens on, every time it is opened.
        /// </summary>
        /// <remarks>
        ///     PUBLIC so the prefab patch seeds its Scene View preview from the same value. Two constants for one
        ///     decision is how a preview ends up showing a different stat from the one the panel actually opens
        ///     on.
        /// </remarks>
        public const UnitStatKey DefaultSkillInfoStat = UnitStatKey.Strength;

        private readonly List<StatRowView> _statRows = new();
        private bool _statRowsResolved;

        private sealed class StatRowView
        {
            public UnitStatKey Key;
            public TMP_Text Value;
        }

        /// <summary>
        ///     Finds the authored <c>Stat_*</c> rows once, and binds each row's button to the skill modal.
        /// </summary>
        private void ResolveStatRows()
        {
            if (_statRowsResolved) return;
            _statRowsResolved = true;

            var texts = GetComponentsInChildren<TMP_Text>(true);
            for (var i = 0; i < texts.Length; i++)
            {
                var text = texts[i];
                if (text == null || text.name != StatValueChildName) continue;

                var row = text.transform.parent;
                if (row == null || !row.name.StartsWith(StatRowPrefix, StringComparison.Ordinal)) continue;

                var keyName = row.name.Substring(StatRowPrefix.Length);
                if (!Enum.TryParse<UnitStatKey>(keyName, false, out var key)) continue;

                _statRows.Add(new StatRowView { Key = key, Value = text });
                BindRowButton(row, key);
            }

            if (_statRows.Count == 0)
                Debug.LogWarning(
                    "[SquadTabUnitStats] No Stat_* rows found under this card. WorldHUDCanvas.prefab must be " +
                    "patched with Tools > World > HUD - Patch Squad Panel so the stat rows exist.", this);
        }

        private void BindRowButton(Transform row, UnitStatKey key)
        {
            var button = row.GetComponent<Button>();
            if (button == null) return;

            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => ShowSkillInfoModal(key));
        }

        /// <summary>Value text for one stat. The derived stat reads as a percentage, not a level.</summary>
        private static string FormatStatValue(UnitStatKey key, UnitStats stats)
        {
            if (key == UnitStatKey.Toughness)
                return $"{Mathf.RoundToInt(stats.GetToughnessDamageReduction() * 100f)}%";

            return stats.GetStatLevel(key).ToString();
        }

        /// <summary>
        ///     Writes current values into the rows. Passing null is the empty state, which shows dashes
        ///     rather than leaving the previously selected unit's numbers on screen.
        /// </summary>
        private void RefreshStatRows(UnitStats stats)
        {
            ResolveStatRows();

            for (var i = 0; i < _statRows.Count; i++)
            {
                var row = _statRows[i];
                if (row.Value == null) continue;

                row.Value.text = stats != null ? FormatStatValue(row.Key, stats) : "-";
            }
        }
    }
}
