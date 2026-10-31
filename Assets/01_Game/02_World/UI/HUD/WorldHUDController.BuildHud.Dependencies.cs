#region

using Zombera.BuildingSystem;

#endregion

namespace Zombera.UI
{
#pragma warning disable S101 // HUD is an intentional acronym in this project's naming convention
    public sealed partial class WorldHUDController
    {
        private enum BuildHudDependencyRefreshPolicy
        {
            CachedOnly,
            IfMissing,
            ForceSceneScan
        }


        private void ResolveEasyBuildReferences()
        {
            // B-1b removed the Easy Build placement components; build mode is stubbed until B3.
        }


        private void RefreshBuildDependenciesForTick()
        {
            // B-1b removed the Easy Build placement components; build mode is stubbed until B3.
        }


        private void RefreshBuildHudDependencies(BuildHudDependencyRefreshPolicy refreshPolicy)
        {
            // B-1b removed the Easy Build placement components; build mode is stubbed until B3.
        }


        private bool IsBuildModeActive()
        {
            return BuildModeState.IsActive;
        }
    }
}
