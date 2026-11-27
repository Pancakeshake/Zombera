#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     World pickup that transfers an item stack into a UnitInventory on interaction.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ItemPickup : MonoBehaviour
    {
        // Push registration so save providers don't need FindObjectsByType world scans.
        private static readonly HashSet<ItemPickup> Active = new();

        /// <summary>All enabled pickups in loaded scenes (matches FindObjectsByType with inactive excluded).</summary>
        public static IReadOnlyCollection<ItemPickup> ActivePickups => Active;

        [SerializeField] private ItemDefinition itemDefinition;
        [SerializeField] [Min(1)] private int quantity = 1;
        [SerializeField] private bool spawnVisualFromItemDefinition = true;
        [SerializeField] private bool destroyOnPickup = true;
        [SerializeField] private GameObject spawnedVisualRoot;
        [SerializeField] private bool _generatedClutter;
        [SerializeField] private string _clutterSlot;

        private Renderer _clutterRenderer;
        private Collider _clutterCollider;
        private bool _transferring;
        private bool _consumed;
        private string _clutterKey;

        public ItemDefinition ItemDefinition => itemDefinition;
        public int Quantity => Mathf.Max(1, quantity);
        public bool IsGeneratedClutter => _generatedClutter;
        public bool CanPickup
        {
            get
            {
                if (!isActiveAndEnabled || itemDefinition == null || _consumed || _transferring)
                    return false;
                if (!_generatedClutter)
                    return true;

                return TryResolveClutterKey(out var key) && !GeneratedClutterLoot.Contains(key);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Active.Clear();
            GeneratedClutterLoot.Reset();
        }

        private void Awake()
        {
            EnsureVisual();
        }

        private void OnEnable()
        {
            Active.Add(this);
            _clutterKey = null;
            RefreshGeneratedClutter();
        }

        private void Start() => RefreshGeneratedClutter();

        private void OnDisable()
        {
            Active.Remove(this);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            quantity = Mathf.Max(1, quantity);
        }
#endif

        public void Initialize(ItemDefinition definition, int stackQuantity)
        {
            itemDefinition = definition;
            quantity = Mathf.Max(1, stackQuantity);

            if (!spawnVisualFromItemDefinition) return;

            if (spawnedVisualRoot != null)
            {
                if (Application.isPlaying)
                    Destroy(spawnedVisualRoot);
                else
                    DestroyImmediate(spawnedVisualRoot);

                spawnedVisualRoot = null;
            }

            EnsureVisual();
        }

        public bool TryPickup(UnitInventory inventory)
        {
            if (inventory == null || !CanPickup) return false;
            if (_generatedClutter)
                return TryPickupGeneratedClutter(inventory);

            _transferring = true;
            bool added;
            try { added = inventory.AddItem(itemDefinition, Quantity); }
            finally { _transferring = false; }
            if (!added) return false;

            _consumed = true;
            PublishPickup(inventory);
            if (destroyOnPickup)
                Destroy(gameObject);
            else
                gameObject.SetActive(false);
            return true;
        }

        public void ConfigureGeneratedClutter(ItemDefinition definition, Vector3? houseLocalPosition = null)
        {
            _generatedClutter = true;
            spawnVisualFromItemDefinition = false;
            if (houseLocalPosition is Vector3 position)
                _clutterSlot = GeneratedClutterLoot.SlotFor(position.x, position.y, position.z);
            _clutterKey = null;
            Initialize(definition, 1);
        }

        public void RefreshGeneratedClutter()
        {
            if (!_generatedClutter) return;
            _clutterRenderer ??= GetComponent<Renderer>();
            _clutterCollider ??= GetComponent<Collider>();
            var collected = TryResolveClutterKey(out var key) && GeneratedClutterLoot.Contains(key);
            SetClutterVisible(!collected);
        }

        private bool TryPickupGeneratedClutter(UnitInventory inventory)
        {
            if (!TryResolveClutterKey(out var key))
                return false;
            var previousQuantity = inventory.GetQuantity(itemDefinition);
            if (!GeneratedClutterLoot.Collect(key))
                return false;

            // AddItem notifies listeners synchronously, so any save triggered by that notification sees the claim.
            var added = false;
            try { added = inventory.AddItem(itemDefinition, Quantity); }
            catch (System.Exception error)
            {
                // A listener can throw after AddItem commits the stack.
                added = inventory.GetQuantity(itemDefinition) - previousQuantity >= Quantity;
                Debug.LogException(error, this);
            }
            finally
            {
                if (!added)
                    GeneratedClutterLoot.UndoCollect(key);
            }
            if (!added) return false;

            RefreshGeneratedClutter();
            PublishPickup(inventory);
            return true;
        }

        private bool TryResolveClutterKey(out string key)
        {
            key = _clutterKey;
            if (key != null)
                return true;
            if (itemDefinition == null || !HouseRegistry.TryGetHouseAt(transform.position, out var house) ||
                !house.IsValid)
                return false;

            var instance = house.Instance;
            var houseKey = HouseOwnershipStore.BuildStableKey(instance);
            if (!string.IsNullOrEmpty(_clutterSlot))
                key = GeneratedClutterLoot.KeyFor(houseKey, itemDefinition.itemId, _clutterSlot);
            else
            {
                var local = instance.WorldToLocal(transform.position);
                key = GeneratedClutterLoot.KeyFor(houseKey, itemDefinition.itemId, local.x, local.y, local.z);
            }
            _clutterKey = key;
            return true;
        }

        // Leave the object active so a pooled chunk can show it again when rented to a different house.
        private void SetClutterVisible(bool visible)
        {
            if (_clutterRenderer != null) _clutterRenderer.enabled = visible;
            if (_clutterCollider != null) _clutterCollider.enabled = visible;
        }

        private void PublishPickup(UnitInventory inventory)
        {
            // One pickup event at the transfer choke point. It is deliberately not ContainerLootedEvent:
            // a picked-up item is not a looted container and must not be counted as one.
            CoreEventBus.PublishGlobal(new ItemPickedUpEvent
            {
                ItemId = itemDefinition.itemId,
                Quantity = Mathf.Max(1, quantity),
                Position = transform.position,
                LooterObject = inventory.gameObject
            });
        }

        private void EnsureVisual()
        {
            if (!spawnVisualFromItemDefinition || itemDefinition == null ||
                itemDefinition.worldPickupPrefab == null) return;

            if (spawnedVisualRoot != null) return;

            spawnedVisualRoot = Instantiate(itemDefinition.worldPickupPrefab, transform);
            spawnedVisualRoot.name = itemDefinition.worldPickupPrefab.name + "_WorldVisual";
            spawnedVisualRoot.transform.localPosition = Vector3.zero;
            spawnedVisualRoot.transform.localRotation = Quaternion.identity;
            spawnedVisualRoot.transform.localScale = Vector3.one;
        }
    }
}
