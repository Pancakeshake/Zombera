// Scope: the stable-id seam the stray spawner uses before a horse has ever been saved.
namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse
    {
        /// <summary>
        ///     Adopts the spawner's stable id. Awake already generated a guid for a hand-placed horse; a stray
        ///     replaces it so a reload of the same tile maps back to the same save row.
        /// </summary>
        public void SetPersistentId(string id)
        {
            if (string.IsNullOrEmpty(id)) return;

            _persistentId = id;
        }
    }
}
