using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public interface IContainerRegistry
    {
        event Action<ContainerRegistryChange> Changed;

        bool TryGet(string containerId, out ContainerRecord record);
        void Register(ContainerRecord record);
        void Unregister(string containerId);
        bool Destroy(string containerId, bool dropContents);
        void CopyNear(in WorldPoint p, float radiusM, List<ContainerRecord> results);
        void CopyForBase(int baseId, float radiusM, List<ContainerRecord> results);
        bool TryGetBaseCenter(int baseId, out WorldPoint center);
    }
}
