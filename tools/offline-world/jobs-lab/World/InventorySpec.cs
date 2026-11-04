// InventorySpec.cs — the JSON shape of the lab's real Inventory setup: item defs, weighted stores,
// registered containers, and each worker's carry capacity.
using System.Collections.Generic;

namespace Zombera.JobsLab.World
{
    internal sealed class InventorySpec
    {
        public List<ItemSpec> Items { get; set; } = new();
        public List<StoreSpec> Stores { get; set; } = new();
        public List<ContainerSpec> Containers { get; set; } = new();
    }

    internal sealed class ItemSpec
    {
        public string Id { get; set; }
        public string Tag { get; set; } = "Materials";
        public float WeightKg { get; set; } = 1f;
        public bool Stackable { get; set; } = true;
        public int MaxStack { get; set; } = 999;
    }

    internal sealed class StoreSpec
    {
        public string Id { get; set; }
        public float CapacityKg { get; set; } = 1000f;
        public float X { get; set; }
        public float Z { get; set; }
        public List<StackSpec> Items { get; set; } = new();
    }

    internal sealed class ContainerSpec
    {
        public string Id { get; set; }
        public string Kind { get; set; } = "Crate";
        public float CapacityKg { get; set; } = 500f;
        public float X { get; set; }
        public float Z { get; set; }

        // False starts unregistered: no search job until a scenario step registers it.
        public bool Registered { get; set; } = true;
        public List<StackSpec> Items { get; set; } = new();
    }

    internal sealed class StackSpec
    {
        public string DefId { get; set; }
        public int Quantity { get; set; }
    }
}
