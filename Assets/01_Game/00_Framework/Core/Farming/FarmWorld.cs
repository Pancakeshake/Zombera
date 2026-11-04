// One pure object for the Unity host to tick and save: field, orders, water, generator fuel, catalog,
// and the resolved shut-off day. Base Building's placed/removed events drive it; placement is idempotent.
using System;
using System.Collections.Generic;
using Zombera.Needs;

namespace Zombera.Farming
{
    public sealed class FarmWorld
    {
        private readonly CropCatalog _catalog;
        private readonly int _worldSeed;
        private readonly LivestockCatalog _livestockCatalog;
        private readonly Dictionary<long, string> _waterDefs = new Dictionary<long, string>();

        private FarmField _field = new FarmField();
        private FarmOrders _orders = new FarmOrders();
        private GeneratorFuelPump _pump = new GeneratorFuelPump();
        private WaterNetwork _water;
        private LivestockHerd _livestock;
        private int _shutoffDay;

        public FarmWorld(CropCatalog catalog, int worldSeed, LivestockCatalog livestockCatalog = null)
        {
            _catalog = catalog;
            _worldSeed = worldSeed;
            _livestockCatalog = livestockCatalog;
            _water = new WaterNetwork(_pump);
            _livestock = new LivestockHerd(livestockCatalog);
            _shutoffDay = ShutoffRules.DayFor(worldSeed);
        }

        public FarmField Field
        {
            get { return _field; }
        }

        public FarmOrders Orders
        {
            get { return _orders; }
        }

        public WaterNetwork Water
        {
            get { return _water; }
        }

        public GeneratorFuelPump Generator
        {
            get { return _pump; }
        }

        public LivestockHerd Livestock
        {
            get { return _livestock; }
        }

        public GeneratorFuelPump Pump
        {
            get { return _pump; }
        }

        public CropCatalog Catalog
        {
            get { return _catalog; }
        }

        public int WorldSeed
        {
            get { return _worldSeed; }
        }

        public int ShutoffDay
        {
            get { return _shutoffDay; }
        }

        public void OnStructurePlaced(long structureId, string defId, string houseKey, double nowHours)
        {
            if (defId == FarmStructureDefs.FarmPlot)
            {
                _field.AddPlot(structureId, nowHours);
                _orders.MarkManaged(structureId);
                return;
            }

            if (defId == FarmStructureDefs.RainBarrel)
            {
                _water.AddBarrel(structureId);
                _waterDefs[structureId] = FarmStructureDefs.RainBarrel;
                return;
            }

            if (defId == FarmStructureDefs.RainTank)
            {
                _water.AddTank(structureId, houseKey);
                _waterDefs[structureId] = FarmStructureDefs.RainTank;
                return;
            }

            if (defId == FarmStructureDefs.Generator)
            {
                _water.AddGenerator(structureId, houseKey);
                _waterDefs[structureId] = FarmStructureDefs.Generator;
            }
        }

        public void OnStructureRemoved(long structureId)
        {
            _field.RemovePlot(structureId);
            _orders.Clear(structureId);
            _orders.UnmarkManaged(structureId);
            _water.Remove(structureId);
            _waterDefs.Remove(structureId);
        }

        // Field, water and herd advance together; all three cores iterate without allocating.
        public void AdvanceTo(double nowHours, float rain01)
        {
            _field.AdvanceTo(nowHours, rain01);
            _water.AdvanceTo(nowHours, rain01);
            _livestock.AdvanceTo(nowHours);
        }

        public FarmWorldSaveData ToSave()
        {
            return new FarmWorldSaveData
            {
                farm = _field.ToSave(),
                orders = _orders.ToSave(),
                livestock = _livestock.ToSave(),
                water = new WaterSaveData
                {
                    hasShutoffDay = true,
                    shutoffDay = _shutoffDay,
                    levels = _water.ToSaveLevels(),
                    fuel = _pump.ToSave()
                }
            };
        }

        public int Restore(FarmWorldSaveData data, List<string> warnings)
        {
            var warningList = warnings ?? new List<string>();
            if (data == null)
            {
                Reset();
                return 0;
            }

            _shutoffDay = data.water != null
                ? WaterSaveData.ResolveShutoffDay(data.water, _worldSeed)
                : ShutoffRules.DayFor(_worldSeed);

            if (data.water != null)
            {
                _pump.Restore(data.water.fuel);
                EnsureWaterVessels(data.water.levels);
                _water.RestoreLevels(data.water.levels);
            }

            if (data.livestock != null)
            {
                _livestock.Restore(data.livestock, _livestockCatalog, warningList);
            }
            else
            {
                _livestock = new LivestockHerd(_livestockCatalog);
            }

            var restored = _field.Restore(data.farm, _catalog, warningList);
            _orders.Restore(data.orders, _catalog, warningList);
            return restored;
        }

        private void Reset()
        {
            _field = new FarmField();
            _orders = new FarmOrders();
            _pump = new GeneratorFuelPump();
            _water = new WaterNetwork(_pump);
            _livestock = new LivestockHerd(_livestockCatalog);
            _waterDefs.Clear();
            _shutoffDay = ShutoffRules.DayFor(_worldSeed);
        }

        // Levels are keyed by structure id, so a restore before placements must recreate the vessels.
        private void EnsureWaterVessels(WaterLevelSaveData[] levels)
        {
            if (levels == null)
            {
                return;
            }

            for (var i = 0; i < levels.Length; i++)
            {
                var row = levels[i];
                if (row == null)
                {
                    continue;
                }

                string defId;
                if (_waterDefs.TryGetValue(row.id, out defId) && defId == FarmStructureDefs.RainTank)
                {
                    _water.AddTank(row.id, row.houseKey);
                    continue;
                }

                if (_waterDefs.TryGetValue(row.id, out defId) && defId == FarmStructureDefs.RainBarrel)
                {
                    _water.AddBarrel(row.id);
                    continue;
                }

                if (string.IsNullOrEmpty(row.houseKey))
                {
                    _water.AddBarrel(row.id);
                }
                else
                {
                    _water.AddTank(row.id, row.houseKey);
                }
            }
        }
    }
}
