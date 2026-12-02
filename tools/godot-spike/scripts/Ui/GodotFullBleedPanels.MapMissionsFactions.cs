// GodotFullBleedPanels.MapMissionsFactions.cs — Partial class owning F4 World Map, F5 Missions,
// and F8 Factions panel construction + site index sync (split from GodotFullBleedPanels.cs so
// every partial stays well under 500 lines and clean to maintain independently).

using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private Control BuildWorldMapView(Control p)
        {
            var row = MakeFullRow(p, 10);
            var idxCol = MakeCol(row, 214, "SETTLEMENT INDEX");
            for (var i = 0; i < _siteBtns.Length; i++)
            {
                var idx = i; var b = CT.MakeCompactButton($"Sector {i + 1}", i == 0, 11, 28); b.ClipText = true;
                b.Pressed += () => { OnSiteIndexClicked(b.Text); SetActive(_siteBtns, idx); }; idxCol.AddChild(b); _siteBtns[i] = b;
            }
            var mid = MakeCol(row, 0, "DEEP-ZOOM VECTOR ATLAS", true);
            var st = new HBoxContainer(); st.AddThemeConstantOverride("separation", 6); mid.AddChild(st);
            MakeCompactRow(st, new[] { "ILLUSTRATED", "TACTICAL", "ATLAS" }, _mapStyleBtns, idx => { if (_seedMap != null) _seedMap.MapStyle = idx; SetActive(_mapStyleBtns, idx); }, 0);
            _heatmapToggleBtn = CT.MakeCompactButton("OUTBREAK HEATMAP", true, 11, 26);
            _heatmapToggleBtn.Pressed += () => { if (_outbreakOverlay == null) return; _outbreakOverlay.HeatmapEnabled = !_outbreakOverlay.HeatmapEnabled; CT.ApplyButtonTheme(_heatmapToggleBtn, _outbreakOverlay.HeatmapEnabled, 11, 8, 2); };
            st.AddChild(_heatmapToggleBtn);
            BuildFogOfWarToggle(st);
            var surgeBtn = CT.MakeCompactButton("SIMULATE NOISE SURGE", false, 11, 26);
            surgeBtn.Pressed += () => { _outbreakBridge?.TriggerNoiseEvent(_outbreakBridge.CenterX + 85f, _outbreakBridge.CenterZ - 65f, 114f, "F4 Tactical Siren", true); _outbreakOverlay?.QueueRedraw(); };
            st.AddChild(surgeBtn);
            _seedMap = new GodotSeedMapControl { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _seedMap.SiteSelected += (name, norm, kind) => _pinInfo = $"{name} ({kind}) @ [{norm.X:F2}, {norm.Y:F2}]";
            WireSeedMapWaypointEvents();
            BuildMapLayerToggleRow(mid);
            _seedMap.LoadSeed(_repoRoot, _seedId, _liveHost?.WorldScene); mid.AddChild(_seedMap);
            ApplyLiveWorldBindingToMap();
            _outbreakOverlay = new GodotOutbreakMapOverlay();
            _seedMap.AddChild(_outbreakOverlay);
            if (_outbreakBridge != null) _outbreakOverlay.Bind(_seedMap, _outbreakBridge);
            var intelCol = MakeCol(row, 268, "SECTOR INTEL & WAYPOINT");
            _mapIntel = MakeBody(intelCol, true);
            BuildWaypointSidebarControls(intelCol);
            return row;
        }

        private Control BuildMissionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 320, "STAGE GOALS & SANDBOX CONTRACTS"), Missions, null, _missionBtns, idx => { _selMission = idx; RefreshStaticSelections(); }, 0);
            var rightCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            rightCol.AddThemeConstantOverride("separation", 10);
            row.AddChild(rightCol);
            var opCol = MakeCol(rightCol, 0, "OPERATION BRIEFING, OBJECTIVES & REWARDS", true);
            _missionLbl = MakeBody(opCol, true);
            BuildContractsActionControls(opCol);
            BuildBaseSystemsCard(rightCol);
            return row;
        }

        private Control BuildFactionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 270, "DIPLOMATIC ROSTER"), Factions, null, _factionBtns, idx => { _selFaction = idx; RefreshStaticSelections(); }, 0);
            var right = MakeCol(row, 0, "STANDING, WANTED & TRADE DOSSIER", true);
            _standBg = CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 2, 0, 0);
            _standAllyFill = CT.MakeBox(CT.HpGood, CT.HpGood, 0, 2, 0, 0);
            _standNeutralFill = CT.MakeBox(CT.AmberWarn, CT.AmberWarn, 0, 2, 0, 0);
            _standHostileFill = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 0, 2, 0, 0);
            _factionBar = new ProgressBar { MinValue = -100, MaxValue = 100, Value = 20, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 20) };
            _factionBar.AddThemeStyleboxOverride("background", _standBg); _factionBar.AddThemeStyleboxOverride("fill", _standAllyFill);
            right.AddChild(_factionBar); _factionLbl = MakeBody(right, true);
            BuildFactionActions(right);
            return row;
        }

        private void SyncSiteIndex()
        {
            if (_seedMap == null) return;
            var sites = _seedMap.Sites;
            for (var i = 0; i < _siteBtns.Length; i++) { if (_siteBtns[i] == null) continue; var has = sites != null && i < sites.Count; _siteBtns[i].Visible = has || i == 0; if (has) _siteBtns[i].Text = sites[i].Name; }
            if (!string.IsNullOrEmpty(_seedMap.SelectedSiteName)) _pinInfo = _seedMap.SelectedSiteName;
        }
    }
}
