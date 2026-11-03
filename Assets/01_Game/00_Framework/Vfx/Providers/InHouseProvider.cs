using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Last provider in the ordered list. It owns the generated effects and a fallback definition.</summary>
    [CreateAssetMenu(fileName = "InHouseProvider", menuName = "Zombera/VFX/In-House Provider")]
    public sealed class InHouseProvider : ScriptableObject, IVfxProvider
    {
        [SerializeField] private string providerId = "InHouse";
        [SerializeField] private VfxEffectDefinition[] definitions;
        [SerializeField] private VfxEffectDefinition fallback;

        private VfxKeyRegistry _keys;

        public string ProviderId => providerId;

        public VfxEffectDefinition[] Definitions => definitions;

        public VfxEffectDefinition Fallback => fallback;

        public void Initialize(VfxKeyRegistry keys)
        {
            _keys = keys;
        }

        public void Configure(string id, VfxEffectDefinition[] effects, VfxEffectDefinition fallbackDefinition)
        {
            providerId = id;
            definitions = effects;
            fallback = fallbackDefinition;
        }

        public bool TryResolve(VfxKey key, VfxLodBand band, out VfxEffectDefinition definition)
        {
            definition = null;
            if (_keys == null) return false;

            var knownKey = false;
            if (definitions != null)
            {
                for (var i = 0; i < definitions.Length; i++)
                {
                    var candidate = definitions[i];
                    if (candidate == null) continue;
                    if (candidate.ResolveKey(_keys).Id != key.Id) continue;
                    knownKey = true;
                    if (!candidate.HasPrefab(band)) continue;
                    definition = candidate;
                    return true;
                }
            }

            // A key that exists but has no prefab for this band is a real LOD miss (for example a Far-only
            // column): returning the generic fallback here would shadow the Far prefab for Near/Mid requests.
            if (knownKey) return false;
            if (fallback == null || !fallback.HasPrefab(band)) return false;
            definition = fallback;
            return true;
        }
    }
}
