// C5: one row in the F3 bills list. The row component is added to the prefab's hidden template by
// CraftingTabPrefabPatch; the runtime only binds text, the repeat-state icon and the cancel action.
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Crafting;

namespace Zombera.UI.SquadManagement
{
    public sealed class CraftingBillRow : MonoBehaviour
    {
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text modeText;
        [SerializeField] private TMP_Text progressText;
        [SerializeField] private TMP_Text stationText;
        [SerializeField] private Image repeatIcon;
        [SerializeField] private Button cancelButton;

        public void Bind(CraftingBillRowState row, Action<string> cancel)
        {
            if (nameText) nameText.text = row.RecipeName;
            if (modeText) modeText.text = row.ModeText;
            if (progressText)
            {
                var percent = Mathf.RoundToInt(Mathf.Clamp01(row.Progress01) * 100f);
                progressText.text = row.Mode == CraftBillMode.Forever
                    ? row.Done + " done  " + percent + "%"
                    : row.Done + " / " + row.Count + "  " + percent + "%";
            }

            if (stationText) stationText.text = row.StationLabel;
            if (repeatIcon)
            {
                repeatIcon.enabled = row.Mode != CraftBillMode.Count;
            }

            if (cancelButton == null)
            {
                return;
            }

            cancelButton.onClick.RemoveAllListeners();
            var actionId = row.CancelActionId;
            cancelButton.onClick.AddListener(() => cancel?.Invoke(actionId));
        }

        /// <summary>Prefab-patch hook: persists the template's own child references.</summary>
        public void Configure(
            TMP_Text name,
            TMP_Text mode,
            TMP_Text progress,
            TMP_Text station,
            Image repeat,
            Button cancel)
        {
            nameText = name;
            modeText = mode;
            progressText = progress;
            stationText = station;
            repeatIcon = repeat;
            cancelButton = cancel;
        }
    }
}
