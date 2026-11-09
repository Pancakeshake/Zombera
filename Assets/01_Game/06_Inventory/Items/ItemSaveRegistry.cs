using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Central registry for all ItemDefinition assets.
    ///     Provides fast O(1) lookup by itemId at runtime for the save system.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Inventory/Item Save Registry", fileName = "ItemSaveRegistry")]
    public sealed class ItemSaveRegistry : ScriptableObject
    {
        [Tooltip("All items known to the project. Populate via ItemsCatalogBuildTool.")]
        public List<ItemDefinition> items = new();

        private readonly Dictionary<string, ItemDefinition> _lookup = new(StringComparer.OrdinalIgnoreCase);
        // Not kept across a domain reload: the lookup above is emptied by one, so the flag must reset with it.
        [NonSerialized] private bool _isInitialized;
        private static bool _bootValidated;

        public void Initialize()
        {
            RebuildLookup();
            ValidateAtBoot();
        }

        private void RebuildLookup()
        {
            _lookup.Clear();
            foreach (var item in items)
            {
                if (item == null) continue;
                if (string.IsNullOrWhiteSpace(item.itemId))
                {
                    Debug.LogWarning($"[ItemSaveRegistry] Item '{item.name}' has no itemId and will be skipped.");
                    continue;
                }

                if (!_lookup.TryAdd(item.itemId, item))
                {
                    Debug.LogWarning($"[ItemSaveRegistry] Duplicate itemId '{item.itemId}' found on '{item.name}'. Existing: '{_lookup[item.itemId].name}'.");
                }
            }
            _isInitialized = true;
        }

        /// <summary>
        /// Boot-time self-validation. The serialized asset is not edited: any <see cref="ItemDefinition" />
        /// the project knows about but the list misses is added in memory, once, with one log line.
        /// This is what closes the 53-vs-54 gap (<c>clothes_chest_t_shirt</c>) without touching content.
        /// </summary>
        public void ValidateAtBoot()
        {
            var alreadyLogged = _bootValidated;
            _bootValidated = true;

            var added = 0;
#if UNITY_EDITOR
            // Resources.FindObjectsOfTypeAll only sees loaded assets; the editor can enumerate the
            // whole project, which is what makes the missing T-shirt resolve at boot.
            var guids = UnityEditor.AssetDatabase.FindAssets("t:ItemDefinition");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                AddMissing(UnityEditor.AssetDatabase.LoadAssetAtPath<ItemDefinition>(path), ref added);
            }
#else
            var allItems = Resources.FindObjectsOfTypeAll<ItemDefinition>();
            for (var i = 0; i < allItems.Length; i++)
            {
                AddMissing(allItems[i], ref added);
            }
#endif

            if (added > 0 && !alreadyLogged)
            {
                Debug.Log($"[ItemSaveRegistry] Boot validation added {added} missing item(s) to the in-memory " +
                          $"registry (asset untouched); {_lookup.Count} id(s) now resolve.");
            }
        }

        private void AddMissing(ItemDefinition item, ref int added)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.itemId)) return;
            if (_lookup.ContainsKey(item.itemId)) return;

            // Lookup-only on purpose: mutating the serialized `items` list would dirty the asset.
            _lookup[item.itemId] = item;
            added++;
        }

        /// <summary>Number of ids the registry currently resolves, including boot-validated ones.</summary>
        public int ResolvedCount { get { return _lookup.Count; } }

        /// <summary>Copies the resolved defs without touching the serialized asset list.</summary>
        public void CopyResolved(List<ItemDefinition> into)
        {
            if (into == null) return;
            into.Clear();
            foreach (var item in _lookup.Values) into.Add(item);
        }

        /// <summary>Test hook: lets a fresh registry object re-run boot validation.</summary>
        public static void ResetBootValidationForTests()
        {
            _bootValidated = false;
        }

        public ItemDefinition GetItem(string itemId)
        {
            if (!_isInitialized) Initialize();

            if (string.IsNullOrWhiteSpace(itemId)) return null;

            var resolvedId = GarmentPairRules.CanonicalId(itemId, _lookup.ContainsKey);
            return _lookup.TryGetValue(resolvedId, out var item) ? item : null;
        }

        /// <summary>
        ///     Looks up exactly <paramref name="itemId" /> without the garment-pair redirect. Use this
        ///     when the id is a content key that must address its own asset (for example price rows).
        /// </summary>
        public ItemDefinition GetItemExact(string itemId)
        {
            if (!_isInitialized) Initialize();

            if (string.IsNullOrWhiteSpace(itemId)) return null;
            return _lookup.TryGetValue(itemId, out var item) ? item : null;
        }

        /// <summary>The single item id a garment pair resolves to; other ids are returned unchanged.</summary>
        public string CanonicalId(string itemId)
        {
            if (!_isInitialized) Initialize();
            return GarmentPairRules.CanonicalId(itemId, _lookup.ContainsKey);
        }

        /// <summary>True when this item is the hidden <c>_F</c> (or unsuffixed) half of a pair.</summary>
        public bool IsAlias(ItemDefinition item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.itemId)) return false;

            return !string.Equals(CanonicalId(item.itemId), item.itemId, StringComparison.OrdinalIgnoreCase);
        }

        public void Clear()
        {
            items.Clear();
            _lookup.Clear();
            _isInitialized = false;
        }
    }
}