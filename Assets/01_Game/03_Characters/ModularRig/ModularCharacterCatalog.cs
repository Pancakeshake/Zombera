using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Lookup catalog for modular garments. Replaces UMA_GLIB / UMAAssetIndexer with a deterministic
    ///     ScriptableObject that resolves both canonical IDs and legacy *_M_Recipe / *_F_Recipe names.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Modular Rig/Character Catalog", fileName = "ModularCharacterCatalog")]
    public sealed class ModularCharacterCatalog : ScriptableObject
    {
        public const string DefaultResourcePath = "ModularCharacterCatalog";

        [Header("Base Body Prefabs")]
        [SerializeField] private GameObject _maleBasePrefab;
        [SerializeField] private GameObject _femaleBasePrefab;

        [Header("Garments & Hair")]
        [SerializeField] private List<ModularGarmentDefinition> _garments = new();

        private Dictionary<string, ModularGarmentDefinition> _byId;
        private static ModularCharacterCatalog _cachedDefault;

        public GameObject MaleBasePrefab => _maleBasePrefab;
        public GameObject FemaleBasePrefab => _femaleBasePrefab;
        public IReadOnlyList<ModularGarmentDefinition> Garments => _garments;

        public GameObject GetBasePrefab(ModularGender gender)
        {
            return gender == ModularGender.Female
                ? (_femaleBasePrefab != null ? _femaleBasePrefab : _maleBasePrefab)
                : (_maleBasePrefab != null ? _maleBasePrefab : _femaleBasePrefab);
        }

        public void SetBasePrefabs(GameObject malePrefab, GameObject femalePrefab)
        {
            _maleBasePrefab = malePrefab;
            _femaleBasePrefab = femalePrefab;
        }

        public static ModularCharacterCatalog LoadDefault()
        {
            if (_cachedDefault != null) return _cachedDefault;
            _cachedDefault = Resources.Load<ModularCharacterCatalog>(DefaultResourcePath);
            return _cachedDefault;
        }

        public bool TryResolveGarment(string idOrLegacyRecipeName, out ModularGarmentDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(idOrLegacyRecipeName)) return false;

            EnsureIndex();

            var trimmed = idOrLegacyRecipeName.Trim();
            if (_byId.TryGetValue(trimmed, out definition))
                return definition != null;

            var normalized = ModularRigRules.NormalizeGarmentId(trimmed);
            if (!string.IsNullOrEmpty(normalized) && _byId.TryGetValue(normalized, out definition) && definition != null)
                return true;

            var compact = CompactKey(normalized);
            return !string.IsNullOrEmpty(compact) && _byId.TryGetValue(compact, out definition) && definition != null;
        }

        public bool TryResolveGarmentForSlot(
            ModularWardrobeSlot slot,
            string idOrLegacyRecipeName,
            out ModularGarmentDefinition definition)
        {
            if (TryResolveGarment(idOrLegacyRecipeName, out definition) && definition.Slot == slot)
                return true;

            definition = null;
            return false;
        }

        public void GetGarmentsForSlot(ModularWardrobeSlot slot, List<ModularGarmentDefinition> results)
        {
            if (results == null) return;
            results.Clear();

            for (var i = 0; i < _garments.Count; i++)
            {
                var def = _garments[i];
                if (def != null && def.Slot == slot)
                    results.Add(def);
            }
        }

        public void SetGarments(IReadOnlyList<ModularGarmentDefinition> definitions)
        {
            _garments.Clear();
            if (definitions != null)
            {
                for (var i = 0; i < definitions.Count; i++)
                {
                    if (definitions[i] != null)
                        _garments.Add(definitions[i]);
                }
            }

            RebuildIndex();
        }

        public void RebuildIndex()
        {
            _byId = new Dictionary<string, ModularGarmentDefinition>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < _garments.Count; i++)
            {
                var def = _garments[i];
                if (def == null) continue;

                RegisterKey(def.GarmentId, def);
                RegisterKey(def.name, def);
                var normalized = ModularRigRules.NormalizeGarmentId(def.GarmentId);
                RegisterKey(normalized, def);
                RegisterKey(CompactKey(normalized), def);
            }
        }

        private static string CompactKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return string.Empty;
            return key.Replace("_", string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        }

        private void EnsureIndex()
        {
            if (_byId == null) RebuildIndex();
        }

        private void RegisterKey(string key, ModularGarmentDefinition def)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            if (!_byId.ContainsKey(key))
                _byId.Add(key, def);
        }

        private void OnEnable()
        {
            _byId = null;
        }
    }
}

