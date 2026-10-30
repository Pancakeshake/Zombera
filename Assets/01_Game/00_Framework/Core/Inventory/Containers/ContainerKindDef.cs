using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ContainerKindDef
    {
        private readonly string[] _filterTags;

        public ContainerKindDef(
            ContainerKind kind,
            float volumeL,
            float baseSearchSeconds,
            float noiseRadiusM,
            string defaultLootTable,
            string[] filterTags)
        {
            Kind = kind;
            VolumeL = volumeL;
            BaseSearchSeconds = baseSearchSeconds;
            NoiseRadiusM = noiseRadiusM;
            DefaultLootTable = defaultLootTable ?? string.Empty;
            _filterTags = filterTags ?? Array.Empty<string>();
        }

        public ContainerKind Kind { get; }
        public float VolumeL { get; }
        public float BaseSearchSeconds { get; }
        public float NoiseRadiusM { get; }
        public string DefaultLootTable { get; }
        public IReadOnlyList<string> FilterTags { get { return _filterTags; } }
    }
}
