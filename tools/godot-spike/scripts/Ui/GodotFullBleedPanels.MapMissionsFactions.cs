// GodotFullBleedPanels.MapMissionsFactions.cs — Partial class owning clean real-player
// F4 World Map (scrollable all-settlement index, style & layer toggles, heatmap off by default),
// F5 Missions (Operations + Regional Radio & Objective Log), and F8 Factions (Bandits Hostile,
// wary starting standings, authentic player radio/outpost/rules actions).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.Missions;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly string[] DiplomaticFactions =
            { "Government", "Ironhaven", "Bandits", "Scavengers", "Free Traders" };

        private readonly List<Button> _dynamicSiteBtns = new(32);
        private VBoxContainer _siteListBox;
        private int _selSiteIndex;

        private Label _opsLogLbl;
        private ProgressBar _diplomaticBar;
        private Label _diplomaticLbl;
        private Button _rulesToggleBtn;
        private bool _showStandingRules;

        private Control BuildWorldMapView(Control p)
        {
            var row = MakeFullRow(p, 10);
            var idxCol = MakeCol(row, 220, "SETTLEMENT INDEX");
            var idxScroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            _siteListBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _siteListBox.AddThemeConstantOverride("separation", 4);
            idxScroll.AddChild(_siteListBox);
            idxCol.AddChild(idxScroll);

            var mid = MakeCol(row, 0, "DEEP-ZOOM VECTOR ATLAS", true);
            var st = new HBoxContainer();
            st.AddThemeConstantOverride("separation", 6);
            mid.AddChild(st);
            MakeCompactRow(st, new[] { "ILLUSTRATED", "TACTICAL", "ATLAS" }, _mapStyleBtns,
                idx => { if (_seedMap != null) _seedMap.MapStyle = idx; SetActive(_mapStyleBtns, idx); }, 0);
            _heatmapToggleBtn = null;
            if (_heatmapToggleBtn != null) _heatmapToggleBtn.Visible = false;

            _seedMap = new GodotSeedMapControl { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _seedMap.SiteSelected += (name, norm, kind) => _pinInfo = $"{name} ({kind}) @ [{norm.X:F2}, {norm.Y:F2}]";
            WireSeedMapWaypointEvents();
            BuildMapLayerToggleRow(mid);
            _seedMap.LoadSeed(_repoRoot, _seedId, _liveHost?.WorldScene);
            mid.AddChild(_seedMap);
            ApplyLiveWorldBindingToMap();

            _outbreakOverlay = new GodotOutbreakMapOverlay();
            _seedMap.AddChild(_outbreakOverlay);
            if (_outbreakBridge != null) _outbreakOverlay.Bind(_seedMap, _outbreakBridge);
            _outbreakOverlay.HeatmapEnabled = false;

            var intelCol = MakeCol(row, 268, "SECTOR INTEL & WAYPOINT");
            _mapIntel = MakeBody(intelCol, true);
            BuildWaypointSidebarControls(intelCol);
            return row;
        }

        private Control BuildMissionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 320, "STAGE GOALS & SANDBOX CONTRACTS"), Missions, null, _missionBtns,
                idx => { _selMission = idx; RefreshStaticSelections(); }, 0);
            var rightCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            rightCol.AddThemeConstantOverride("separation", 10);
            row.AddChild(rightCol);
            var opCol = MakeCol(rightCol, 0, "OPERATION BRIEFING, OBJECTIVES & REWARDS", true);
            _missionLbl = MakeBody(opCol, true);
            BuildContractsActionControls(opCol);
            BuildRegionalRadioAndOpsLogCard(rightCol);
            return row;
        }

        private void BuildRegionalRadioAndOpsLogCard(VBoxContainer parent)
        {
            var card = MakeCol(parent, 0, "REGIONAL RADIO & OBJECTIVE LOG", true);
            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            _opsLogLbl = CT.MakeLabel("", 12, CT.Bone);
            _opsLogLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _opsLogLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(_opsLogLbl);
            card.AddChild(scroll);
        }

        private void RefreshRegionalRadioAndOpsLog(GameSimFrame frame)
        {
            if (_opsLogLbl == null) return;
            _sb.Clear();
            var sys = _liveHost?.MissionsSystem;
            var active = sys?.ActiveContract;
            if (active != null)
            {
                _sb.AppendLine($"ACTIVE OP: {active.Title.ToUpperInvariant()} ({FactionRoster.GetDisplayName(active.FactionId)})");
                for (var i = 0; i < active.Stages.Count; i++)
                {
                    var st = active.Stages[i];
                    var mark = st.Completed ? "[DONE]" : (i == active.CurrentStageIndex ? "[ACTIVE]" : "[NEXT]");
                    _sb.AppendLine($"  {mark} {st.Title} ({st.CurrentCount}/{st.RequiredCount})");
                }
            }
            else
            {
                var done = sys?.CompletedContractIds?.Count ?? 0;
                _sb.AppendLine($"ACTIVE OP: None tracked · Completed {done} · Earned ${sys?.TotalCashEarned ?? 0} / +{sys?.TotalFactionRepEarned ?? 0} Rep");
            }

            var feed = _liveHost?.WorldEvents?.GetFeedSnapshot();
            _sb.AppendLine($"\nREGIONAL EBS RADIO ({feed?.FrequencyLabel ?? "EBS 104.7 MHz"}):");
            if (feed?.Dispatches != null && feed.Dispatches.Count > 0)
            {
                var shown = 0;
                for (var i = feed.Dispatches.Count - 1; i >= 0 && shown < 4; i--, shown++)
                {
                    var d = feed.Dispatches[i];
                    _sb.AppendLine($"  [{d.Channel} {d.Timestamp}] {d.Headline}");
                }
            }
            else
            {
                _sb.AppendLine($"  [EBS D{frame?.DayNumber ?? 1} {frame?.ClockText ?? "08:30"}] Regional relay standing by.");
            }

            if (sys?.OpsLog != null && sys.OpsLog.Count > 0)
            {
                _sb.AppendLine("\nOBJECTIVE LOG:");
                for (var i = sys.OpsLog.Count - 1; i >= Math.Max(0, sys.OpsLog.Count - 5); i--)
                    _sb.AppendLine($"  {sys.OpsLog[i]}");
            }
            _opsLogLbl.Text = _sb.ToString();
        }

        private Control BuildFactionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 270, "DIPLOMATIC ROSTER"), DiplomaticFactions, null, _factionBtns,
                idx => { _selFaction = idx; RefreshStaticSelections(); RefreshDiplomaticFactions(_lastPlaytest); }, 0);

            var right = MakeCol(row, 0, "STANDING, WANTED & TRADE DOSSIER", true);
            _standBg = CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 2, 0, 0);
            _standAllyFill = CT.MakeBox(CT.HpGood, CT.HpGood, 0, 2, 0, 0);
            _standNeutralFill = CT.MakeBox(CT.AmberWarn, CT.AmberWarn, 0, 2, 0, 0);
            _standHostileFill = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 0, 2, 0, 0);

            _diplomaticBar = new ProgressBar { MinValue = -100, MaxValue = 100, Value = -10, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 20) };
            _diplomaticBar.AddThemeStyleboxOverride("background", _standBg);
            _diplomaticBar.AddThemeStyleboxOverride("fill", _standNeutralFill);
            right.AddChild(_diplomaticBar);
            _diplomaticLbl = MakeBody(right, true);
            BuildDiplomaticFactionActions(right);

            row.VisibilityChanged += () => { if (row.Visible) RefreshDiplomaticFactions(_lastPlaytest); };
            var liveTimer = new Timer { WaitTime = 0.4, Autostart = true };
            liveTimer.Timeout += () => { if (_activeIndex == 7 && Visible) RefreshDiplomaticFactions(_lastPlaytest); };
            row.AddChild(liveTimer);
            return row;
        }

        private void BuildDiplomaticFactionActions(VBoxContainer right)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            right.AddChild(row);

            AddCallbackBtn(row, "RADIO CONTACT / TALK", OnFactionRadioContactPressed, true);
            AddCallbackBtn(row, "PLOT OUTPOST TO [F4] MAP", OnPlotFactionOutpostPressed, false);
            _rulesToggleBtn = CT.MakeCompactButton("STANDING & BOUNTY RULES", false, 11, 28);
            _rulesToggleBtn.Pressed += () =>
            {
                _showStandingRules = !_showStandingRules;
                CT.ApplyButtonTheme(_rulesToggleBtn, _showStandingRules, 11, 8, 4);
                RefreshDiplomaticFactions(_lastPlaytest);
            };
            row.AddChild(_rulesToggleBtn);
        }

        private void RefreshDiplomaticFactions(PlaytestStateSnapshot pt)
        {
            if (_diplomaticLbl == null) return;
            var idx = Math.Clamp(_selFaction, 0, DiplomaticFactions.Length - 1);
            var displayName = DiplomaticFactions[idx];
            var canonId = FactionRoster.CanonicalId(displayName);
            var fw = _liveHost?.FactionsWanted;
            var st = fw != null ? fw.GetReputation(canonId) : FactionRoster.GetDefaultStanding(canonId);

            if (_diplomaticBar != null)
            {
                _diplomaticBar.Value = st;
                _diplomaticBar.AddThemeStyleboxOverride("fill",
                    st >= 15 ? _standAllyFill : (st >= -35 ? _standNeutralFill : _standHostileFill));
            }

            var tier = FactionRoster.FormatStandingLabel(st);
            var tradeState = st < -35 ? "HOSTILE — BLOCKED" : (st < 0 ? "WARY — SURCHARGE" : "OPEN");
            var w = fw?.WantedState;
            var m = pt?.WorldMeta;
            var stars = w?.WantedLevel ?? m?.WantedStars ?? 0;
            var heat = w?.Heat ?? m?.WantedHeat ?? 0;
            var bounty = w != null ? w.FormatBountyCash() : "$0";
            var response = w != null ? w.ResponseTier.ToString() : (m?.WantedDispatchSummary ?? "Clear");
            var custody = w is { IsImprisoned: true } ? $"In Custody ({w.SentenceSec:F0}s · Bail {w.FormatBailCash()})" : (m?.PrisonStatus ?? "Free");

            _sb.Clear();
            _sb.AppendLine($"{displayName.ToUpperInvariant()}  //  {tier}");
            _sb.AppendLine($"Standing: {st:+#;-#;0} / +100  |  Trade: {tradeState}");
            if (fw != null && fw.TryGetOutpostForFaction(canonId, out var op))
                _sb.AppendLine($"Outpost: {op.OutpostId} near {op.SettlementName} ({op.GuardCount} guards)");
            else
                _sb.AppendLine(canonId == FactionRoster.Scavengers
                    ? "Presence: Roaming salvage crews across outer suburbs & industrial blocks"
                    : "Presence: Regional patrols & checkpoints active");
            _sb.AppendLine($"\nLAW & WANTED: {stars}* (Heat {heat}) · Tier: {response} · Bounty: {bounty}");
            _sb.AppendLine($"CUSTODY: {custody}  |  Trader Reserve: ${m?.TraderCash ?? 1500}");
            if (_showStandingRules)
            {
                _sb.AppendLine("\nSTANDING & BOUNTY RULES:");
                _sb.AppendLine("• Most factions start WARY (-5 to -20); Bandits are HOSTILE (-80 KOS).");
                _sb.AppendLine("• Complete [F5] Contracts, clear infected, and trade to earn Friendly/Allied standing.");
                _sb.AppendLine("• Theft, assault, and trespassing raise Wanted (1-5*) and trigger Cruiser/SWAT/Guard waves.");
                _sb.Append("• Pay bounties or surrender at Government Precinct Watch to clear custody cleanly.");
            }
            _diplomaticLbl.Text = _sb.ToString();
        }

        private void OnFactionRadioContactPressed()
        {
            var name = DiplomaticFactions[Math.Clamp(_selFaction, 0, DiplomaticFactions.Length - 1)];
            var canonId = FactionRoster.CanonicalId(name);
            var fw = _liveHost?.FactionsWanted;
            if (canonId == FactionRoster.Bandits)
            {
                StatusToastRequested?.Invoke("BANDITS channel: Hostile raiders shoot on sight (-80 standing).");
                return;
            }
            var leaderId = fw?.GetLeaderNpcIdForFaction(canonId) ?? "";
            if (!string.IsNullOrEmpty(leaderId) && _liveHost?.NpcDialogueOverlay?.OpenDialogue(leaderId) == true)
            {
                CloseRequested?.Invoke();
                StatusToastRequested?.Invoke($"Opened direct comms with {name} outpost command.");
                return;
            }
            StatusToastRequested?.Invoke($"{name} radio relay: Complete [F5] contracts or visit a checkpoint to raise standing.");
        }

        private void OnPlotFactionOutpostPressed()
        {
            var name = DiplomaticFactions[Math.Clamp(_selFaction, 0, DiplomaticFactions.Length - 1)];
            var canonId = FactionRoster.CanonicalId(name);
            var fw = _liveHost?.FactionsWanted;
            if (fw != null && fw.TryGetOutpostForFaction(canonId, out var op) && _liveHost?.Waypoints != null)
            {
                _liveHost.Waypoints.SetWaypointXZ(op.CenterXZ.X, op.CenterXZ.Y, $"{name} Outpost", "Faction");
                _pinInfo = $"{name} Outpost ({op.SettlementName})";
                _seedMap?.QueueRedraw();
                StatusToastRequested?.Invoke($"[F4] GPS plotted -> {name} Outpost near {op.SettlementName}");
                return;
            }
            StatusToastRequested?.Invoke($"No fixed {name} outpost charted in this sector — watch roaming patrols.");
        }

        private void SyncSiteIndex()
        {
            if (_seedMap == null || _siteListBox == null) return;
            for (var i = _siteListBox.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = _siteListBox.GetChild(i);
                _siteListBox.RemoveChild(ch);
                ch.QueueFree();
            }
            _dynamicSiteBtns.Clear();
            Array.Clear(_siteBtns, 0, _siteBtns.Length);

            var sites = _seedMap.Sites;
            var count = sites != null && sites.Count > 0 ? sites.Count : 1;
            for (var i = 0; i < count; i++)
            {
                var idx = i;
                var hasSite = sites != null && i < sites.Count;
                var label = hasSite ? sites[i].Name : "Sector 1";
                var b = CT.MakeCompactButton(label, i == _selSiteIndex, 11, 28);
                b.ClipText = true;
                b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                if (hasSite) b.TooltipText = $"{sites[i].Name} ({sites[i].Type})";
                b.Pressed += () =>
                {
                    _selSiteIndex = idx;
                    OnSiteIndexClicked(label);
                    HighlightDynamicSite(idx);
                };
                _siteListBox.AddChild(b);
                _dynamicSiteBtns.Add(b);
                if (i < _siteBtns.Length) _siteBtns[i] = b;
            }
            if (!string.IsNullOrEmpty(_seedMap.SelectedSiteName)) _pinInfo = _seedMap.SelectedSiteName;
        }

        private void HighlightDynamicSite(int activeIdx)
        {
            for (var i = 0; i < _dynamicSiteBtns.Count; i++)
                if (_dynamicSiteBtns[i] != null) CT.ApplyButtonTheme(_dynamicSiteBtns[i], i == activeIdx, 11, 8, 4);
        }
    }
}
