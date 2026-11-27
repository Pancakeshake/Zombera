using Zombera.World;

namespace Zombera.Core
{
    // Exposes the selected session owner for world interactions.
    public sealed partial class GameManager
    {
        public WorldManager ActiveWorldManager => worldManager;
    }
}
