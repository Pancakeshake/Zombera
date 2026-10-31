#region

using System;
using UnityEngine;

#endregion

namespace Zombera.UI
{
#pragma warning disable S101 // HUD is an intentional acronym in this project's naming convention
    public sealed partial class WorldHUDController
    {
        private void MarkBuildUiDirty(bool includeFilter)
        {
            if (includeFilter)
                _buildFilterDirty = true;

            _buildVisualsDirty = true;
            _buildPageIndicatorDirty = true;
        }


        private void UpdateBuildCatalogStateForCurrentFrame()
        {
            TryApplyPendingBuildSearchQuery();
            EnsureBuildUiFresh();
        }


        private void TryApplyPendingBuildSearchQuery()
        {
            if (!BuildCatalogStateService.TryConsumePendingSearch(
                    Time.unscaledTime,
                    ref _hasPendingBuildSearchQuery,
                    _buildSearchApplyAt,
                    _pendingBuildSearchQuery,
                    _buildSearchQuery,
                    out var nextQuery))
                return;

            _buildSearchQuery = nextQuery;
            _explicitBuildItemBoxIndex = -2;
            _buildItemPageOffset = 0;
            MarkBuildUiDirty(includeFilter: true);
            BuildLog($"Search updated to '{_buildSearchQuery}'");
        }


        private void EnsureBuildUiFresh()
        {
            if (_buildFilterDirty)
            {
                RebuildFilteredBuildSourceIndices();
                _buildFilterDirty = false;
                _buildVisualsDirty = true;
                _buildPageIndicatorDirty = true;
            }

            if (_buildVisualsDirty)
            {
                RefreshBottomBuildItemVisuals();
                _buildVisualsDirty = false;
            }

            if (_buildPageIndicatorDirty)
            {
                RefreshBuildPageIndicator();
                _buildPageIndicatorDirty = false;
            }
        }


        private void RebuildFilteredBuildSourceIndices()
        {
            // B-1b removed the Easy Build catalog source; build mode is stubbed until B3.
            _filteredBuildSourceIndices.Clear();
            _buildItemPageOffset = 0;
        }


        private int ResolveBuildSourceItemIndex(int visibleItemIndex)
        {
            return BuildCatalogStateService.ResolveBuildSourceItemIndex(
                visibleItemIndex,
                _buildItemPageOffset,
                _filteredBuildSourceIndices,
                BuildHudItemsPerPage);
        }


        private static class BuildCatalogStateService
        {
            internal static bool TryConsumePendingSearch(
                float now,
                ref bool hasPending,
                float applyAt,
                string pendingSearchQuery,
                string currentSearchQuery,
                out string nextSearchQuery)
            {
                nextSearchQuery = currentSearchQuery;
                if (!hasPending)
                    return false;

                if (now < applyAt)
                    return false;

                hasPending = false;
                nextSearchQuery = pendingSearchQuery ?? string.Empty;
                return !string.Equals(currentSearchQuery, nextSearchQuery, StringComparison.Ordinal);
            }


            internal static int ResolveBuildSourceItemIndex(
                int visibleItemIndex,
                int pageOffset,
                System.Collections.Generic.IReadOnlyList<int> filteredSourceIndices,
                int itemsPerPage)
            {
                if (visibleItemIndex < 0 || visibleItemIndex >= Mathf.Max(1, itemsPerPage)) return -1;
                if (filteredSourceIndices == null || filteredSourceIndices.Count == 0) return -1;

                var listIndex = pageOffset + visibleItemIndex;
                if (listIndex < 0 || listIndex >= filteredSourceIndices.Count) return -1;

                return filteredSourceIndices[listIndex];
            }
        }
    }
}
