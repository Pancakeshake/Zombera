using System;

namespace Zombera.Inventory
{
    /// <summary>
    /// Save v2 root: every unit bag/equipment plus every touched container. Reservations are
    /// deliberately absent (transient by design) and untouched containers are never listed.
    /// </summary>
    [Serializable]
    public sealed class InventorySaveDataV2
    {
        public int version = 2;
        public long nextInstanceId = 1L;
        public UnitInventorySaveData[] units = Array.Empty<UnitInventorySaveData>();
        public ContainerSaveData[] containers = Array.Empty<ContainerSaveData>();
    }
}
