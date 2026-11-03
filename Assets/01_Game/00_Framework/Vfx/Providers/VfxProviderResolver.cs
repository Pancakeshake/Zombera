namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Resolves keys through ordered providers once per key and band. Results are cached in a flat array
    ///     indexed by <see cref="VfxKey.Id" />; a definition with no prefab for the band is skipped.
    /// </summary>
    public sealed class VfxProviderResolver
    {
        private readonly IVfxProvider[] _providers;
        private readonly VfxEffectDefinition[] _resolved;
        private readonly bool[] _resolvedSet;
        private readonly int _keyCapacity;

        public VfxProviderResolver(IVfxProvider[] providers, int keyCapacity = 256)
        {
            _keyCapacity = keyCapacity < 8 ? 8 : keyCapacity;
            _providers = new IVfxProvider[providers == null ? 0 : providers.Length];
            if (providers != null)
            {
                for (var i = 0; i < providers.Length; i++) _providers[i] = providers[i];
            }

            _resolved = new VfxEffectDefinition[_keyCapacity * 4];
            _resolvedSet = new bool[_keyCapacity * 4];
        }

        public int ProviderCount => _providers.Length;

        public bool HasProvider(int index) => index >= 0 && index < _providers.Length && _providers[index] != null;

        public VfxEffectDefinition Resolve(VfxKey key, VfxLodBand band)
        {
            if (key.Id < 0 || key.Id >= _keyCapacity) return null;

            var cacheIndex = key.Id * 4 + (int)band;
            if (_resolvedSet[cacheIndex]) return _resolved[cacheIndex];

            for (var i = 0; i < _providers.Length; i++)
            {
                var provider = _providers[i];
                if (provider == null) continue;
                if (!provider.TryResolve(key, band, out var definition) || ReferenceEquals(definition, null)) continue;
                if (!definition.HasPrefab(band)) continue;

                _resolved[cacheIndex] = definition;
                _resolvedSet[cacheIndex] = true;
                return definition;
            }

            _resolved[cacheIndex] = null;
            _resolvedSet[cacheIndex] = true;
            return null;
        }

        public void Clear()
        {
            for (var i = 0; i < _resolvedSet.Length; i++)
            {
                _resolvedSet[i] = false;
                _resolved[i] = null;
            }
        }
    }
}
