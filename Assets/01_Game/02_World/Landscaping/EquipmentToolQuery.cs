// Inventory equipment adapter (PLAN §8.2/§8.3): reads the worker's equipped core slots, maps the
// item's TAGS and toolTier (never its defId) through ToolQueryMapping, and applies one durability use
// per worked game-hour through the live ItemDurability.ApplyWear.
//
// Resolution is per call from the WorkManager roster, never a per-frame scene scan.
using Zombera.Characters;
using Zombera.Characters.Work;
using Zombera.Inventory;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class EquipmentToolQuery : IWorkerToolQuery, IWorkerToolWear
    {
        private static readonly EquipSlot[] Slots =
        {
            EquipSlot.Tool, EquipSlot.Primary, EquipSlot.Secondary, EquipSlot.Melee, EquipSlot.Holster
        };

        public ToolInfo Get(long workerId)
        {
            if (!TryGetEquipment(workerId, out UnitEquipment equipment))
            {
                return ToolInfo.Hands;
            }

            for (int i = 0; i < Slots.Length; i++)
            {
                if (!equipment.TryGet(Slots[i], out ItemInstance instance) || instance == null)
                {
                    continue;
                }

                if (!InventoryRuntime.Catalog.TryGet(instance.DefId, out ItemDef def))
                {
                    continue;
                }

                ToolInfo tool = ToolQueryMapping.FromDef(def, (int)instance.Quality);
                if (tool.HasDig || tool.HasBreak)
                {
                    return tool;
                }
            }

            return ToolInfo.Hands;
        }

        public void Wear(long workerId, int uses)
        {
            if (uses <= 0 || !TryGetEquipment(workerId, out UnitEquipment equipment))
            {
                return;
            }

            for (int i = 0; i < Slots.Length; i++)
            {
                if (!equipment.TryGet(Slots[i], out ItemInstance instance) || instance == null)
                {
                    continue;
                }

                if (InventoryRuntime.Catalog.TryGet(instance.DefId, out ItemDef def))
                {
                    ToolInfo tool = ToolQueryMapping.FromDef(def, (int)instance.Quality);
                    if (!tool.HasDig && !tool.HasBreak)
                    {
                        continue;
                    }

                    ItemDurability.ApplyWear(instance, def, uses);
                    return;
                }
            }
        }

        private static bool TryGetEquipment(long workerId, out UnitEquipment equipment)
        {
            equipment = null;
            WorkManager manager = WorkManager.Instance;
            if (manager == null || workerId == 0L || !manager.TryGetWorkerUnit(workerId, out Unit unit) ||
                unit == null)
            {
                return false;
            }

            EquipmentSystem system = unit.GetComponent<EquipmentSystem>();
            equipment = system != null ? system.CoreEquipment : null;
            return equipment != null;
        }
    }
}
