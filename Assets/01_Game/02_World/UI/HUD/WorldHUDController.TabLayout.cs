#region

using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.UI
{
    public sealed partial class WorldHUDController
    {

        private void ApplyTab(TabId tab)
        {
            ActiveTab = tab;

            if (squadPanel) squadPanel.SetActive(tab == TabId.Squad);
            if (inventoryPanel) inventoryPanel.SetActive(tab == TabId.Inventory);
            if (craftingPanel) craftingPanel.SetActive(tab == TabId.Crafting);
            if (mapPanel) mapPanel.SetActive(tab == TabId.Map);
            if (missionsPanel) missionsPanel.SetActive(tab == TabId.Missions);
            if (formationsPanel) formationsPanel.SetActive(tab == TabId.Formations);
            if (jobsPanel) jobsPanel.SetActive(tab == TabId.Jobs);
            if (factionsPanel) factionsPanel.SetActive(tab == TabId.Factions);

            if (tab == TabId.Crafting && _craftingTab != null)
            {
                var unit = portraitStrip != null ? portraitStrip.SelectedUnit : null;
                _craftingTab.SetContext(unit, unit != null ? unit.Inventory : null);
                _craftingTab.SetContextSurvivor(unit != null ? unit.name : null);
            }

            RefreshFormationsJobsTab(tab);
            RefreshFactionsTab(tab);

            var panelOpen = tab != TabId.None;
            ApplyOverlayState(panelOpen);

            UpdateLayoutForTabState(panelOpen);
            ApplyMenuPauseState(panelOpen);

            topBar?.SetActiveTabHighlight(tab);
            OnTabChanged?.Invoke(tab);
        }


        /// <summary>
        ///     Toggles the two full-screen layers that only exist while a menu tab is open: the opaque
        ///     <see cref="backdropOverlay" /> base surface, and the older <see cref="dimOverlay" /> world dim.
        ///     Both are driven from the SAME boolean so they can never disagree.
        /// </summary>
        private void ApplyOverlayState(bool panelOpen)
        {
            if (backdropOverlay != null)
            {
                backdropOverlay.gameObject.SetActive(panelOpen);

                var backdrop = backdropOverlay.color;
                backdrop.a = panelOpen ? backdropColor.a : 0f;
                backdropOverlay.color = backdrop;
            }

            if (dimOverlay == null) return;

            dimOverlay.gameObject.SetActive(panelOpen);

            var dim = dimOverlay.color;
            dim.a = panelOpen ? dimAlpha : 0f;
            dimOverlay.color = dim;
        }


        private void ApplyMenuPauseState(bool panelOpen)
        {
            if (!pauseGameWhenMenuOpen)
            {
                if (!panelOpen) _pausedByMenuTab = false;

                return;
            }

            // Build placement must stay interactive; never let HUD tab pause suspend it.
            if (IsBuildModeActive())
            {
                if (_pausedByMenuTab)
                    ReleaseMenuPauseIfOwned();

                return;
            }

            var timeSystem = ResolveTimeSystem();
            if (timeSystem == null)
            {
                if (!panelOpen) _pausedByMenuTab = false;

                return;
            }

            if (panelOpen)
            {
                if (_pausedByMenuTab || timeSystem.IsPaused) return;

                timeSystem.RequestPause();
                _pausedByMenuTab = true;
                return;
            }

            ReleaseMenuPauseIfOwned();
        }


        private void ReleaseMenuPauseIfOwned()
        {
            if (!_pausedByMenuTab) return;

            _pausedByMenuTab = false;

            if (!pauseGameWhenMenuOpen) return;

            var timeSystem = ResolveTimeSystem();
            if (timeSystem == null || !timeSystem.IsPaused) return;

            if (GameManager.Instance is { CurrentState: var state }
                && state is not (GameState.Playing or GameState.Paused))
                return;

            timeSystem.RequestResume();
        }


        private TimeSystem ResolveTimeSystem()
        {
            if (_timeSystem == null) _timeSystem = FindFirstObjectByType<TimeSystem>();

            return _timeSystem;
        }


        private void InitializeLayoutState()
        {
            if (panelsRoot == null && squadPanel != null) panelsRoot = squadPanel.transform.parent as RectTransform;

            if (bottomBarRoot == null && portraitStrip != null)
                bottomBarRoot = portraitStrip.transform.parent as RectTransform;

            EnsureBottomDayTimeLayout();
            EnsureBottomSquadTabRowLayout(_bottomBarExpanded);

            if (panelsRoot == null) return;

            _panelsBottomInsetWhenBottomBarVisible = panelsRoot.offsetMin.y;
            _layoutInitialized = true;
        }


        private void EnsureBottomDayTimeLayout()
        {
            if (bottomBarRoot == null) return;

            _bottomDayTimeRoot ??= bottomBarRoot.Find("DayTimeBottomRight") as RectTransform;
            if (_bottomDayTimeRoot == null) return;

            _bottomDayTimePlate ??= bottomBarRoot.Find(DayTimePlateName) as RectTransform;

            var tabsRoot = bottomBarRoot.Find("SquadPageTabs") as RectTransform;
            var rowInsetFromTop = tabsRoot != null
                ? Mathf.Abs(tabsRoot.anchoredPosition.y)
                : 6f;
            var rowHeight = tabsRoot != null && tabsRoot.sizeDelta.y > 0f
                ? tabsRoot.sizeDelta.y
                : Mathf.Max(bottomSquadsTabHeight, 24f);

            // WIDTH FROM THE PLATE. Normally that means the sprite's own aspect, so the art is never stretched - the
            // same rule the two bars' buttons follow. dayTimePlateAspect overrides it, because the clock's plate has
            // to be wider than its art to give the text room. With no plate bound the readout keeps its old width.
            var plateImage = _bottomDayTimePlate != null ? _bottomDayTimePlate.GetComponent<Image>() : null;
            var readoutWidth = 240f;
            if (plateImage != null && plateImage.sprite != null)
            {
                var aspect = dayTimePlateAspect > 0f
                    ? dayTimePlateAspect
                    : plateImage.sprite.rect.width / plateImage.sprite.rect.height;
                readoutWidth = rowHeight * aspect;
            }

            // BOTH NODES TAKE THE SAME RECT, so the plate stays exactly behind the text it frames.
            ApplyDayTimeRect(_bottomDayTimeRoot, rowInsetFromTop, readoutWidth, rowHeight);
            if (_bottomDayTimePlate != null)
                ApplyDayTimeRect(_bottomDayTimePlate, rowInsetFromTop, readoutWidth, rowHeight);

            var label = _bottomDayTimeRoot.GetComponent<TextMeshProUGUI>();
            if (label != null)
                label.alignment = TextAlignmentOptions.MidlineRight;
        }


        /// <summary>Pins one of the clock's two nodes to the bar's top-right corner.</summary>
        private static void ApplyDayTimeRect(RectTransform node, float inset, float width, float height)
        {
            node.anchorMin = new Vector2(1f, 1f);
            node.anchorMax = new Vector2(1f, 1f);
            node.pivot = new Vector2(1f, 1f);
            node.anchoredPosition = new Vector2(-12f, -inset);
            node.sizeDelta = new Vector2(width, height);
        }


        private void EnsureBottomSquadTabRowLayout(bool bottomBarExpanded)
        {
            if (bottomBarRoot == null) return;

            var bottomBarImage = bottomBarRoot.GetComponent<Image>();
            if (bottomBarImage != null)
                bottomBarImage.raycastTarget = false;

            var tabsRoot = bottomBarRoot.Find("SquadPageTabs") as RectTransform;
            if (tabsRoot == null) return;

            var rowHeight = Mathf.Max(bottomSquadsTabHeight, 24f);
            const float horizontalInset = 8f;
            const float verticalInset = 6f;

            if (bottomBarExpanded)
            {
                tabsRoot.anchorMin = new Vector2(0f, 1f);
                tabsRoot.anchorMax = new Vector2(0f, 1f);
                tabsRoot.pivot = new Vector2(0f, 1f);
                tabsRoot.anchoredPosition = new Vector2(horizontalInset, -verticalInset);
            }
            else
            {
                tabsRoot.anchorMin = new Vector2(0f, 0f);
                tabsRoot.anchorMax = new Vector2(0f, 0f);
                tabsRoot.pivot = new Vector2(0f, 0f);
                tabsRoot.anchoredPosition = new Vector2(horizontalInset, verticalInset);
            }

            tabsRoot.sizeDelta = new Vector2(tabsRoot.sizeDelta.x, rowHeight);

            var tabsLayout = tabsRoot.GetComponent<HorizontalLayoutGroup>();
            if (tabsLayout != null)
            {
                tabsLayout.childAlignment = TextAnchor.MiddleLeft;
                tabsLayout.childControlHeight = true;
                tabsLayout.childForceExpandHeight = true;
            }

            portraitStrip?.EnsureBottomHudTabHitAreas();

            if (_bottomSquadsTabRoot != null)
                EnsureBottomHudButtonHitArea(_bottomSquadsTabRoot);
        }


        private void UpdateLayoutForTabState(bool panelOpen)
        {
            if (!_layoutInitialized) InitializeLayoutState();

            var showBottomBar = !panelOpen;

            if (bottomBarRoot != null)
            {
                bottomBarRoot.gameObject.SetActive(showBottomBar);
                if (showBottomBar)
                {
                    var size = bottomBarRoot.sizeDelta;
                    var targetHeight = _bottomBarExpanded
                        ? _bottomBarExpandedHeight
                        : Mathf.Max(bottomBarCollapsedHeight, bottomSquadsTabHeight + 6f);

                    if (!Mathf.Approximately(size.y, targetHeight))
                        bottomBarRoot.sizeDelta = new Vector2(size.x, targetHeight);
                }
            }

            ApplyBottomContentMode(showBottomBar);
            EnsureBottomDayTimeLayout();
            EnsureBottomSquadTabRowLayout(_bottomBarExpanded);
            if (_bottomSquadsTabRoot != null) _bottomSquadsTabRoot.gameObject.SetActive(!panelOpen);

            var showBuildExtras = _showingBuildItems && !panelOpen && _bottomBarExpanded;
            ApplyBuildSearchFieldState(showBuildExtras);
            ApplyBuildCommandStripState(showBuildExtras);
            ApplyBuildControlsPopupState(_showingBuildItems && !panelOpen);
            ApplyLegacyTopTabButtonsState(!showBuildExtras);

            var showQuickFormations = showBottomBar && _bottomBarExpanded && !showBuildExtras;
            portraitStrip?.SetQuickFormationStripVisible(showQuickFormations);

            if (panelsRoot == null) return;

            var collapsedInset = Mathf.Max(bottomBarCollapsedHeight, bottomSquadsTabHeight + 6f);
            var targetInset = 0f;
            if (showBottomBar) targetInset = _bottomBarExpanded ? _panelsBottomInsetWhenBottomBarVisible : collapsedInset;

            var min = panelsRoot.offsetMin;
            min.y = targetInset;
            panelsRoot.offsetMin = min;
        }


        private void ApplyLegacyTopTabButtonsState(bool visible)
        {
            if (_bottomSquadsTabRoot == null) return;

            var tabsRoot = _bottomSquadsTabRoot.parent as RectTransform;
            if (tabsRoot == null) return;

            for (var i = 0; i < tabsRoot.childCount; i++)
            {
                var child = tabsRoot.GetChild(i) as RectTransform;
                if (child == null) continue;

                if (child == _bottomSquadsTabRoot || child == _buildSearchFieldRoot || child == _buildPageIndicatorRoot
                    || child == _buildCommandStripRoot
                    || string.Equals(child.name, "QuickFormationStrip", StringComparison.Ordinal)
                    || string.Equals(child.name, "AddSquadTab", StringComparison.Ordinal)
                    || string.Equals(child.name, "SquadTabRenameInput", StringComparison.Ordinal))
                    continue;

                if (!child.name.StartsWith("SquadTab_", StringComparison.Ordinal))
                    continue;

                if (child.gameObject.activeSelf != visible)
                    child.gameObject.SetActive(visible);
            }
        }


        private void ApplyBottomContentMode(bool showBottomBar)
        {
            var showExpandedBottomContent = showBottomBar && _bottomBarExpanded;
            var showPortraits = showExpandedBottomContent && !_showingBuildItems;
            var showBuildItems = showExpandedBottomContent && _showingBuildItems;

            if (portraitStrip != null) portraitStrip.gameObject.SetActive(showPortraits);

            if (_bottomBuildItemsRoot == null && showBuildItems)
                EnsureBottomBuildItemsStrip();

            if (_bottomBuildItemsRoot != null)
                _bottomBuildItemsRoot.gameObject.SetActive(showBuildItems);

            if (showBuildItems)
                RefreshBottomBuildItemHighlights();
        }


        private void SetAllPanels(bool active)
        {
            if (squadPanel) squadPanel.SetActive(active);
            if (inventoryPanel) inventoryPanel.SetActive(active);
            if (craftingPanel) craftingPanel.SetActive(active);
            if (mapPanel) mapPanel.SetActive(active);
            if (missionsPanel) missionsPanel.SetActive(active);
            if (formationsPanel) formationsPanel.SetActive(active);
            if (jobsPanel) jobsPanel.SetActive(active);
        }
    }
}
