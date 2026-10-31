namespace Zombera.World.Population
{
    public sealed partial class CrowdPopulationMaterializer
    {
        /// <summary>
        ///     Returns the body when the zombie materialiser still knows it; when it is already gone, the fallback
        ///     uses the record's stored position so the record cannot stay in Despawning.
        /// </summary>
        private void DespawnZombie(in MaterializationCommand command, MaterializationPlanner planner,
            in PopulationCityView view)
        {
            var x = view.Store.X[command.Person];
            var z = view.Store.Z[command.Person];
            if (_zombies != null && _zombies.IsAvailable
                && _zombies.TryDespawn(command.Person, out var bodyX, out var bodyZ))
            {
                x = bodyX;
                z = bodyZ;
            }

            planner.NotifyDespawned(command.Person, _now, x, z, true);
        }
    }
}
