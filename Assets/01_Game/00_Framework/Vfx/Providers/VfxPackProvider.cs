using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>A purchasable pack: a list of keyed definitions. Missing prefabs are skipped by the resolver.</summary>
    [CreateAssetMenu(fileName = "VfxPackProvider", menuName = "Zombera/VFX/Pack Provider")]
    public sealed class VfxPackProvider : ScriptableObject, IVfxProvider
    {
        [SerializeField] private string providerId = "Pack";
        [SerializeField] private VfxEffectDefinition[] definitions;

        private VfxKeyRegistry _keys;

        public string ProviderId => providerId;

        public VfxEffectDefinition[] Definitions => definitions;

        public void Initialize(VfxKeyRegistry keys)
        {
            _keys = keys;
        }

        public void Configure(string id, VfxEffectDefinition[] effects)
        {
            providerId = id;
            definitions = effects;
        }

        public bool TryResolve(VfxKey key, VfxLodBand band, out VfxEffectDefinition definition)
        {
            definition = null;
            if (_keys == null || definitions == null) return false;

            for (var i = 0; i < definitions.Length; i++)
            {
                var candidate = definitions[i];
                if (candidate == null) continue;
                if (candidate.ResolveKey(_keys).Id != key.Id) continue;
                if (!candidate.HasPrefab(band)) continue;
                definition = candidate;
                return true;
            }

            return false;
        }
    }
}
