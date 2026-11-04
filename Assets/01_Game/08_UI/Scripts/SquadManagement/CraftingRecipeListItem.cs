using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Crafting;
using Zombera.Inventory;

namespace Zombera.UI.SquadManagement
{
    public sealed class CraftingRecipeListItem : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text categoryText;
        [SerializeField] private Button button;

        public void Setup(RecipeDef recipe, Action onClick)
        {
            if (recipe == null)
            {
                return;
            }

            var sprite = ResolveIcon(recipe);
            if (icon)
            {
                icon.enabled = sprite != null;
                icon.sprite = sprite;
                icon.color = Color.white;
            }

            if (nameText) nameText.text = recipe.DisplayName;
            if (categoryText) categoryText.text = recipe.Category.ToString();
            if (button)
            {
                button.interactable = true;
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => onClick?.Invoke());
            }
        }

        /// <summary>C5 locked row: the name stays visible and the discovery hint replaces the category line.</summary>
        public void SetupLocked(RecipeDef recipe, string lockedHint)
        {
            if (recipe == null)
            {
                return;
            }

            if (icon)
            {
                icon.sprite = ResolveIcon(recipe);
                icon.enabled = icon.sprite != null;
                icon.color = new Color(1f, 1f, 1f, 0.45f);
            }

            if (nameText) nameText.text = recipe.DisplayName;
            if (categoryText) categoryText.text = string.IsNullOrEmpty(lockedHint) ? "Locked" : lockedHint;
            if (button) button.interactable = false;
        }

        public void SetupPreview(string displayName, string categoryLabel)
        {
            if (icon)
            {
                icon.sprite = null;
                icon.enabled = false;
            }

            if (nameText) nameText.text = displayName;
            if (categoryText) categoryText.text = categoryLabel;

            if (button)
                button.onClick.RemoveAllListeners();
        }

        // Icon comes from the first output's ItemDefinition (PLAN C3 decision 9); no recipe icon field.
        private static Sprite ResolveIcon(RecipeDef recipe)
        {
            var outputs = recipe.Outputs;
            if (outputs == null || outputs.Count == 0)
            {
                return null;
            }

            return InventoryRuntime.TryGetDefinition(outputs[0].DefId, out var def) ? def.inventoryIcon : null;
        }
    }
}
