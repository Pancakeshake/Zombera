using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;

namespace Zombera.UI.SquadManagement
{
    public sealed class IngredientListItem : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text countText;
        [SerializeField] private Color affordableColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        [SerializeField] private Color insufficientColor = new Color(0.8f, 0.3f, 0.3f, 1f);

        /// <summary>C3 path: a pure IngredientLine + the worker's bag/nearby store set.</summary>
        public void Setup(IngredientLine ingredient, ICraftStores stores)
        {
            if (ingredient.UsesTag)
            {
                if (nameText) nameText.text = "[Tag] " + ingredient.Tag;
                if (icon) icon.enabled = false;
                SetCount(stores != null ? stores.CountTag(ingredient.Tag) : 0, ingredient.Qty);
                return;
            }

            if (InventoryRuntime.TryGetDefinition(ingredient.DefId, out var def))
            {
                if (icon)
                {
                    icon.enabled = def.inventoryIcon != null;
                    icon.sprite = def.inventoryIcon;
                }

                if (nameText) nameText.text = ItemDisplayNames.For(def);
            }
            else if (nameText)
            {
                nameText.text = ingredient.DefId;
            }

            SetCount(stores != null ? stores.Count(ingredient.DefId) : 0, ingredient.Qty);
        }

        public void Setup(CraftingIngredient ingredient, IInventoryHolder inventory)
        {
            if (ingredient.useTag)
            {
                if (nameText) nameText.text = $"[Tag] {ingredient.requiredTag}";
                if (icon) icon.enabled = false;
            }
            else if (ingredient.item != null)
            {
                if (icon)
                {
                    icon.enabled = true;
                    icon.sprite = ingredient.item.inventoryIcon;
                }
                if (nameText) nameText.text = ItemDisplayNames.For(ingredient.item);
            }

            int owned = 0;
            if (inventory != null)
            {
                if (ingredient.useTag)
                {
                    foreach (var stack in inventory.Items)
                    {
                        if (stack.item != null && stack.item.tags != null && System.Array.Exists(stack.item.tags, t => t == ingredient.requiredTag))
                        {
                            owned += stack.quantity;
                        }
                    }
                }
                else
                {
                    owned = inventory.GetQuantity(ingredient.item);
                }
            }

            SetCount(owned, ingredient.amount);
        }

        public void SetupPreview(string displayName, int owned, int required)
        {
            if (icon)
            {
                icon.sprite = null;
                icon.enabled = false;
            }

            if (nameText) nameText.text = displayName;
            SetCount(owned, required);
        }

        private void SetCount(int owned, int required)
        {
            if (countText == null)
            {
                return;
            }

            countText.text = $"{owned} / {required}";
            countText.color = owned >= required ? affordableColor : insufficientColor;
        }
    }
}
