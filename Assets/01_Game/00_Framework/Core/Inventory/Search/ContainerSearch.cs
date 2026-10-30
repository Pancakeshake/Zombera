using System;

namespace Zombera.Inventory
{
    public sealed class ContainerSearch
    {
        private readonly IContainerRegistry _registry;
        private readonly ContainerKindCatalog _kinds;
        private readonly LootTableSet _tables;
        private readonly ItemFactory _factory;
        private readonly IOutbreakStageSource _stages;
        private readonly IHouseResidency _residency;
        private readonly ISearchNoiseSink _noise;

        private ContainerRecord _record;
        private ItemContainer _container;
        private object _source;
        private ContainerSearchResult _result;
        private float _elapsed;
        private float _duration;
        private float _progress;
        private float _nextNoiseAt;
        private float _baseSeconds;
        private float _durationMultiplier = 1f;
        private int _scavenging = 1;
        private bool _running;
        private bool _completed;
        private bool _cancelled;

        public ContainerSearch()
        {
            _scavenging = 1;
        }

        public ContainerSearch(
            IContainerRegistry registry,
            ContainerKindCatalog kinds,
            LootTableSet tables,
            ItemFactory factory,
            IOutbreakStageSource stages,
            IHouseResidency residency,
            ISearchNoiseSink noise)
        {
            _registry = registry;
            _kinds = kinds;
            _tables = tables;
            _factory = factory;
            _stages = stages;
            _residency = residency;
            _noise = noise;
            _scavenging = 1;
        }

        public string ContainerId { get { return _record.ContainerId; } }
        public bool IsRunning { get { return _running; } }
        public float Progress01 { get { return _progress; } }

        public int ScavengingLevel
        {
            get { return _scavenging; }
            set
            {
                if (value < 1)
                {
                    _scavenging = 1;
                }
                else if (value > 100)
                {
                    _scavenging = 100;
                }
                else
                {
                    _scavenging = value;
                }
            }
        }

        public bool Begin(int unitId, string containerId)
        {
            return Begin(unitId, containerId, _scavenging, unitId, 1f);
        }

        public bool Begin(int unitId, string containerId, int scavenging)
        {
            return Begin(unitId, containerId, scavenging, unitId, 1f);
        }

        public bool Begin(int unitId, string containerId, float durationMultiplier)
        {
            return Begin(unitId, containerId, _scavenging, unitId, durationMultiplier);
        }

        public bool Begin(int unitId, string containerId, int scavenging, object source)
        {
            return Begin(unitId, containerId, scavenging, source, 1f);
        }

        private bool Begin(
            int unitId,
            string containerId,
            int scavenging,
            object source,
            float durationMultiplier)
        {
            if (_running || _registry == null || _kinds == null)
            {
                return false;
            }

            if (!_registry.TryGet(containerId, out var record) ||
                !(record.Store is ItemContainer container))
            {
                return false;
            }

            if (!_kinds.TryGet(record.Kind, out var kind) || kind.BaseSearchSeconds <= 0f)
            {
                return false;
            }

            _record = record;
            _container = container;
            _source = source;
            ScavengingLevel = scavenging;
            EnsureGenerated(BuildContext(record));
            _baseSeconds = kind.BaseSearchSeconds;
            _durationMultiplier = NormalizeDurationMultiplier(durationMultiplier);
            _duration = _baseSeconds * ContainerSearchTuning.ScavengingFactor(_scavenging) *
                        _durationMultiplier;
            _elapsed = 0f;
            _progress = 0f;
            _nextNoiseAt = ContainerSearchTuning.NoiseIntervalSeconds;
            _running = true;
            _completed = false;
            _cancelled = false;
            PublishNoise(kind);
            return true;
        }

        public float DurationSeconds(int scavenging)
        {
            return _baseSeconds * ContainerSearchTuning.ScavengingFactor(scavenging) *
                   _durationMultiplier;
        }

        public bool Tick(float deltaSeconds, out float progress01)
        {
            if (!_running)
            {
                progress01 = _progress;
                return false;
            }

            if (deltaSeconds > 0f)
            {
                _elapsed += deltaSeconds;
            }

            PublishDueNoises();
            if (_elapsed >= _duration)
            {
                _progress = 1f;
                progress01 = 1f;
                Finish();
                return false;
            }

            _progress = _duration > 0f ? Clamp01(_elapsed / _duration) : 1f;
            progress01 = _progress;
            return true;
        }

        public ContainerSearchResult Complete()
        {
            if (_completed)
            {
                return _result;
            }

            return new ContainerSearchResult(false, false, 0, string.Empty);
        }

        public ContainerSearchResult Cancel()
        {
            if (!_running)
            {
                return _cancelled
                    ? _result
                    : new ContainerSearchResult(false, false, 0, string.Empty);
            }

            _running = false;
            _cancelled = true;
            _progress = 0f;
            _result = new ContainerSearchResult(false, true, 0, "Search cancelled.");
            return _result;
        }

        private LootRollContext BuildContext(in ContainerRecord record)
        {
            var stage = _stages == null
                ? OutbreakStage.PreOutbreak
                : _stages.GetStage(record.Position);
            var wealth = 0;
            if (record.Owner.Kind == OwnerKind.Household && _residency != null)
            {
                _residency.TryGetHouseWealth(record.Owner.Key, out wealth);
            }

            return new LootRollContext(
                record.ContainerId,
                record.Kind,
                record.RoomType,
                record.RoomRole,
                record.ArchetypeKey,
                stage,
                wealth,
                record.WorldSeed);
        }

        private void EnsureGenerated(in LootRollContext ctx)
        {
            if (_container == null || _container.Generation != null)
            {
                return;
            }

            var seeded = new InventoryRandom(
                ContainerLootGenerator.SeedFor(ctx.WorldSeed, ctx.ContainerId));
            ContainerLootGenerator.Generate(
                _container,
                in ctx,
                _tables,
                _factory,
                seeded);
        }

        private void PublishDueNoises()
        {
            if (_noise == null || _kinds == null ||
                !_kinds.TryGet(_record.Kind, out var kind))
            {
                return;
            }

            var interval = ContainerSearchTuning.NoiseIntervalSeconds;
            while (_nextNoiseAt < _duration && _elapsed >= _nextNoiseAt)
            {
                PublishNoise(kind);
                _nextNoiseAt += interval;
            }
        }

        private void PublishNoise(ContainerKindDef kind)
        {
            if (_noise == null)
            {
                return;
            }

            _noise.Publish(_record.Position, kind.NoiseRadiusM, _source);
        }

        private void Finish()
        {
            _running = false;
            _completed = true;
            _cancelled = false;
            var count = CountItems();
            _result = new ContainerSearchResult(
                true,
                false,
                count,
                "Search complete: " + count + " item(s).");
        }

        private int CountItems()
        {
            var contents = _container == null ? null : _container.Contents;
            if (contents == null)
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < contents.Count; i++)
            {
                total += contents[i].Quantity;
            }

            return total;
        }

        private static float NormalizeDurationMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || multiplier < 0f)
            {
                return 1f;
            }

            if (multiplier < 0.1f)
            {
                return 0.1f;
            }

            return multiplier > 10f ? 10f : multiplier;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
