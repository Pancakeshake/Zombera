// Partial scope: idempotent provisioning of the world tile content streamer on the WorldManager
// GameObject. The serialized collaborator field lives in WorldManager.cs; RuntimeReferences calls this.
using UnityEngine;

namespace Zombera.World
{
    public partial class WorldManager
    {
        private void EnsureWorldTileContentStreamer()
        {
            var host = gameObject;
            if (host == null) return;

            // One streamer per world: a second WorldManager must adopt the existing instance, not add another.
            var existing = FindFirstObjectByType<WorldTileContentStreamer>(FindObjectsInactive.Include);
            if (existing != null)
            {
                worldTileContentStreamer = existing;
                return;
            }

            var existed = host.GetComponent<WorldTileContentStreamer>() != null;
            worldTileContentStreamer = ProvisionComponent<WorldTileContentStreamer>(host);
            if (existed || worldTileContentStreamer == null) return;

            Debug.Log("[WorldManager] added WorldTileContentStreamer to " + host.name);
        }
    }
}
