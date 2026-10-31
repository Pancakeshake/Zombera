#region

using UnityEngine;
using Zombera.BuildingSystem;

#endregion

namespace Zombera.UI
{
#pragma warning disable S101 // HUD is an intentional acronym in this project's naming convention
    public sealed partial class WorldHUDController
    {
        private void OnBuildModeChanged(BuildModeChangedEvent evt)
        {
            var isActive = evt.IsActive && BuildModeState.IsActive;
            if (isActive == _showingBuildItems) return;

            HandleBuildModeVisibilityTransition(isActive);
        }


        private void TickBottomBuildModeState()
        {
            RefreshBuildDependenciesForTick();

            if (_showingBuildItems)
            {
                if (_pausedByMenuTab)
                    ReleaseMenuPauseIfOwned();

                UpdateBuildCatalogStateForCurrentFrame();
                RefreshBottomBuildItemHighlights();
            }
        }


        private void HandleBuildModeVisibilityTransition(bool showBuildItems)
        {
            BuildLog($"Build mode visibility changed: {_showingBuildItems} -> {showBuildItems}");
            _showingBuildItems = showBuildItems;

            if (_showingBuildItems)
                PrepareBuildCatalogStateForModeEnter();
            else
                ResetBuildCatalogStateForModeExit();

            MarkBuildUiDirty(includeFilter: true);
            ApplyBottomSquadsExpandedVisualState();
            UpdateLayoutForTabState(ActiveTab != TabId.None);
        }


        private void PrepareBuildCatalogStateForModeEnter()
        {
            RefreshBuildHudDependencies(BuildHudDependencyRefreshPolicy.IfMissing);
        }


        private void ResetBuildCatalogStateForModeExit()
        {
            _explicitBuildItemBoxIndex = -2;
            _filteredBuildSourceIndices.Clear();
            _buildItemPageOffset = 0;
        }


        private void HideBuildPageIndicatorVisual()
        {
            if (_buildPageIndicatorRoot != null && _buildPageIndicatorRoot.gameObject.activeSelf)
                _buildPageIndicatorRoot.gameObject.SetActive(false);
        }


        private void BuildLog(string message, bool verbose = false)
        {
            if (!enableBuildDebugLogs) return;
            if (verbose && !verboseBuildDebugLogs) return;

            Debug.Log($"[WorldHUD][Build] {message}", this);
        }
    }
}
