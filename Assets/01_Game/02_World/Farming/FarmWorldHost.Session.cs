// Session half of FarmWorldHost: a return to the menu drops everything the next save must not inherit.
using UnityEngine;
using Zombera.Farming;

namespace Zombera.World.Farming
{
    public sealed partial class FarmWorldHost
    {
        /// <summary>
        ///     Ends the live session without destroying this host. The root survives on DontDestroyOnLoad,
        ///     so the world and every remembered structure id are dropped here; the next world state builds
        ///     a fresh world through <see cref="EnsureWorld" />. Safe to call when no world exists.
        /// </summary>
        private void EndSession()
        {
            _bridge?.Dispose();
            _bridge = null;
            _poster = null;
            RebindGeneratorEvents(null);

            FarmWorldAccess.Unbind(World);
            World = null;
            _lastSeed = 0;

            // Structure ids are per save and collide across saves: a replay of old ids would create phantoms.
            FarmStructureBridge.Reset();
            CropPlotVisual.RefreshAll(null);
        }
    }
}
