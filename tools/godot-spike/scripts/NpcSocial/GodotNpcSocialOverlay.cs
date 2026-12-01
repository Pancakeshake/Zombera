// GodotNpcSocialOverlay.cs — Milestone G53 (Lane A9): Interactive Crimson Containment NPC Social,
// Persuasion/Barter/Med-Help/Intimidation skill-check modal & G45 dynamic survivor recruitment UI,
// seamlessly bridged with G36 Faction Dialogue ([SHIFT+N] or button inside G36 Dialogue).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Economy;

namespace Zombera.GodotSpike.NpcSocial
{
    public sealed class GodotNpcSocialOverlay
    {
        private const float TalkPromptRangeM = 15f;
        private const int DefaultLeadershipSkill = 48;

        private ZomberaMain _host;
        private GodotNpcSocialAndRecruitSystem _system;
        private CanvasLayer _layer;

        private PanelContainer _modal, _promptBar, _factionPill;
        private VBoxContainer _rosterListBox;
        private Label _promptLbl, _nameLbl, _factionLbl, _metaLbl, _traitsLbl, _backstoryLbl;
        private Label _dispLbl, _jobsLbl, _outcomeLbl, _squadSummaryLbl;
        private ProgressBar _dispBar;
        private Button _persuadeBtn, _barterBtn, _medHelpBtn, _intimidateBtn, _recruitBtn, _dialogueBridgeBtn;
        private Button _filterAllBtn, _filterSquadBtn;

        private ProceduralNpcRecord _selected;
        private string _filterFaction = "";
        private bool _filterSquadOnly;
        private string _lastOutcomeText = "";
        private Color _lastOutcomeColor = GodotCrimsonTheme.AmberWarn;

        public bool IsOpen => _modal != null && GodotObject.IsInstanceValid(_modal) && _modal.Visible;
        public string SelectedNpcId => _selected?.NpcId ?? "";
        public string LastOutcomeText => _lastOutcomeText;

        public void Initialize(ZomberaMain host, GodotNpcSocialAndRecruitSystem system)
        {
            if (host == null || system == null || _layer != null) return;
            _host = host;
            _system = system;

            _layer = new CanvasLayer { Name = "CrimsonNpcSocialLayer", Layer = 13 };
            _layer.TreeExiting += ClearUiRefs;
            host.AddChild(_layer);

            BuildModal(_layer);
            BuildProximityPrompt(_layer);
        }

        public void Dispose()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            ClearUiRefs();
        }

        public bool OpenForNpc(string npcId)
        {
            var rec = _system?.GetNpc(npcId);
            if (rec == null) return false;
            _host?.NpcDialogueOverlay?.Close();
            _filterFaction = "";
            _filterSquadOnly = false;
            _selected = rec;
            _lastOutcomeText = "";
            ShowModal();
            return true;
        }

        public bool OpenForFaction(string factionId)
        {
            var rec = _system?.FindBestNpcForFaction(factionId) ?? (_system?.Roster.Count > 0 ? _system.Roster[0] : null);
            if (rec == null) return false;
            _host?.NpcDialogueOverlay?.Close();
            _filterFaction = factionId ?? "";
            _filterSquadOnly = false;
            _selected = rec;
            _lastOutcomeText = $"Showing {factionId} contacts — run skill checks or recruit into G45 Squad.";
            _lastOutcomeColor = GodotCrimsonTheme.Bone;
            ShowModal();
            return true;
        }

        public bool ToggleNearestOrDirectory(Vector3 playerPos)
        {
            if (IsOpen) { Close(); return true; }
            var near = _system?.FindNearestNpc(playerPos, 28f);
            var target = near ?? (_system?.Roster.Count > 0 ? _system.Roster[0] : null);
            return target != null && OpenForNpc(target.NpcId);
        }

        public void Close()
        {
            if (_modal != null && GodotObject.IsInstanceValid(_modal)) _modal.Visible = false;
        }

        public bool HandleInput(InputEvent @event, bool isPlaying, Vector3 playerPos)
        {
            if (@event is not InputEventKey key || !key.Pressed || key.Echo) return false;
            if (IsOpen)
            {
                if (key.Keycode == Key.Escape) { Close(); return true; }
                if (key.Keycode == Key.Key1) { RunSocialCheck(SocialCheckKind.Persuasion); return true; }
                if (key.Keycode == Key.Key2) { RunSocialCheck(SocialCheckKind.Barter); return true; }
                if (key.Keycode == Key.Key3) { RunSocialCheck(SocialCheckKind.MedHelp); return true; }
                if (key.Keycode == Key.Key4) { RunSocialCheck(SocialCheckKind.Intimidation); return true; }
                if (key.Keycode == Key.R) { RunRecruitSelected(); return true; }
                return false;
            }
            if (isPlaying && key.ShiftPressed && !key.CtrlPressed && !key.AltPressed && key.Keycode == Key.N)
                return ToggleNearestOrDirectory(playerPos);
            return false;
        }

        public void UpdateHud(Vector3 playerPos, bool isPlaying, bool hideHud)
        {
            if (_promptBar == null || !GodotObject.IsInstanceValid(_promptBar)) return;
            var allowPrompt = isPlaying && !hideHud && !IsOpen && _host?.NpcDialogueOverlay?.IsOpen != true;
            if (!allowPrompt || _system == null) { _promptBar.Visible = false; return; }

            var near = _system.FindNearestNpc(playerPos, TalkPromptRangeM);
            if (near == null) { _promptBar.Visible = false; return; }
            _promptLbl.Text = $"[SHIFT+N] Social / Recruit: {near.FullName} ({near.Occupation})";
            _promptBar.Visible = true;
        }

        public SocialAttemptResult RunSocialCheck(SocialCheckKind kind, float? forcedRoll01 = null)
        {
            if (_selected == null || _system == null)
                return new SocialAttemptResult(false, kind, Zombera.Social.SocialOutcome.Fail, 0, 0, 0, 0, false, "", "No survivor selected.");

            var skill = ResolvePlayerLeadershipSkill();
            var res = _system.AttemptSocialCheck(_selected.NpcId, kind, skill, forcedRoll01);
            _lastOutcomeColor = res.Success ? GodotCrimsonTheme.HpGood
                : res.HostileProvoked ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.AmberWarn;
            _lastOutcomeText = string.IsNullOrWhiteSpace(res.IntelRumor)
                ? res.Summary
                : $"{res.Summary} — {res.IntelRumor}";

            var reaction = res.Success
                ? (!string.IsNullOrWhiteSpace(res.IntelRumor) ? res.IntelRumor : "You make a solid point. Let's work together.")
                : (res.HostileProvoked ? "Back off right now before things turn ugly!" : "Not buying it. Try again another day.");
            _system.EmitReactionCrowdTalk(_selected, reaction);
            RefreshAll();
            return res;
        }

        public RecruitAttemptResult RunRecruitSelected()
        {
            if (_selected == null || _system == null)
                return new RecruitAttemptResult(false, "", "", 0, SquadJobType.HaulLoot, 0, "No survivor selected.");

            var cash = _host?.FactionsWanted?.PlayerCash ?? 1500;
            var squadCount = Math.Max(1, _host?.SquadJobs?.MemberCount ?? 1);
            var leadership = ResolvePlayerLeadershipSkill();
            var res = _system.AttemptRecruitSurvivor(_selected.NpcId, cash, squadCount, leadership);
            if (res.Success && res.CostPaid > 0)
                _host?.FactionsWanted?.TrySpendCash(res.CostPaid);

            _lastOutcomeColor = res.Success ? GodotCrimsonTheme.HpGood : GodotCrimsonTheme.AmberWarn;
            _lastOutcomeText = res.Reason;
            if (res.Success)
                _system.EmitReactionCrowdTalk(_selected, $"Count me in! Reporting for {res.AssignedJob} duty.");
            RefreshAll();
            return res;
        }

        private void ShowModal()
        {
            if (_modal != null && GodotObject.IsInstanceValid(_modal)) _modal.Visible = true;
            if (_promptBar != null && GodotObject.IsInstanceValid(_promptBar)) _promptBar.Visible = false;
            RefreshAll();
        }

        private void BuildModal(CanvasLayer parent)
        {
            _modal = new PanelContainer
            {
                Name = "NpcSocialRecruitModal", Visible = false,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -420, OffsetRight = 420, OffsetTop = -248, OffsetBottom = 248
            };
            _modal.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 16, 14, leftSlashW: 4));

            var rootVbox = new VBoxContainer();
            rootVbox.AddThemeConstantOverride("separation", 10);
            _modal.AddChild(rootVbox);

            rootVbox.AddChild(BuildTopBar());
            rootVbox.AddChild(GodotCrimsonTheme.MakeHairline());

            var split = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            split.AddThemeConstantOverride("separation", 14);
            split.AddChild(BuildRosterRail());
            split.AddChild(GodotCrimsonTheme.MakeHairline(vertical: true));
            split.AddChild(BuildDetailPane());
            rootVbox.AddChild(split);

            parent.AddChild(_modal);
        }

        private HBoxContainer BuildTopBar()
        {
            var top = new HBoxContainer();
            top.AddThemeConstantOverride("separation", 10);
            var title = GodotCrimsonTheme.MakeLabel("SURVIVOR NETWORK · SOCIAL & RECRUITMENT", 15, GodotCrimsonTheme.Bone);
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _squadSummaryLbl = GodotCrimsonTheme.MakeLabel("SQUAD: 0", 12, GodotCrimsonTheme.HpGood, HorizontalAlignment.Right);
            _squadSummaryLbl.VerticalAlignment = VerticalAlignment.Center;
            var closeBtn = GodotCrimsonTheme.MakeCompactButton("CLOSE [ESC]", false, 11, 26);
            closeBtn.Pressed += Close;
            top.AddChild(title);
            top.AddChild(_squadSummaryLbl);
            top.AddChild(closeBtn);
            return top;
        }

        private VBoxContainer BuildRosterRail()
        {
            var rail = new VBoxContainer { CustomMinimumSize = new Vector2(238, 0) };
            rail.AddThemeConstantOverride("separation", 6);

            var filterRow = new HBoxContainer();
            filterRow.AddThemeConstantOverride("separation", 6);
            _filterAllBtn = GodotCrimsonTheme.MakeCompactButton("ALL (24)", true, 11, 24);
            _filterAllBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _filterAllBtn.Pressed += () => { _filterFaction = ""; _filterSquadOnly = false; RefreshAll(); };
            _filterSquadBtn = GodotCrimsonTheme.MakeCompactButton("RECRUITED", false, 11, 24);
            _filterSquadBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _filterSquadBtn.Pressed += () => { _filterFaction = ""; _filterSquadOnly = true; RefreshAll(); };
            filterRow.AddChild(_filterAllBtn);
            filterRow.AddChild(_filterSquadBtn);
            rail.AddChild(filterRow);

            var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(234, 340) };
            _rosterListBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _rosterListBox.AddThemeConstantOverride("separation", 4);
            scroll.AddChild(_rosterListBox);
            rail.AddChild(scroll);
            return rail;
        }

        private VBoxContainer BuildDetailPane()
        {
            var pane = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            pane.AddThemeConstantOverride("separation", 8);

            var head = new HBoxContainer();
            head.AddThemeConstantOverride("separation", 8);
            _nameLbl = GodotCrimsonTheme.MakeLabel("SURVIVOR", 18, GodotCrimsonTheme.Bone);
            _nameLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _factionPill = new PanelContainer();
            _factionLbl = GodotCrimsonTheme.MakeLabel("TRADERS", 11, Colors.White, HorizontalAlignment.Center);
            _factionPill.AddChild(_factionLbl);
            head.AddChild(_nameLbl);
            head.AddChild(_factionPill);
            pane.AddChild(head);

            _metaLbl = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.Muted);
            _traitsLbl = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn);
            _backstoryLbl = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.Bone);
            _backstoryLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            pane.AddChild(_metaLbl);
            pane.AddChild(_traitsLbl);
            pane.AddChild(_backstoryLbl);

            var dispRow = new HBoxContainer();
            dispRow.AddThemeConstantOverride("separation", 8);
            _dispLbl = GodotCrimsonTheme.MakeLabel("DISPOSITION +0", 11, GodotCrimsonTheme.Bone);
            _dispLbl.CustomMinimumSize = new Vector2(180, 0);
            _dispBar = new ProgressBar { MinValue = -100, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(140, 10) };
            _dispBar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _dispBar.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            dispRow.AddChild(_dispLbl);
            dispRow.AddChild(_dispBar);
            pane.AddChild(dispRow);

            _jobsLbl = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.StaminaCol);
            pane.AddChild(_jobsLbl);
            pane.AddChild(GodotCrimsonTheme.MakeHairline());

            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 8);
            grid.AddThemeConstantOverride("v_separation", 6);
            _persuadeBtn = MakeCheckBtn("[1] PERSUADE", SocialCheckKind.Persuasion);
            _barterBtn = MakeCheckBtn("[2] BARTER", SocialCheckKind.Barter);
            _medHelpBtn = MakeCheckBtn("[3] MED-HELP", SocialCheckKind.MedHelp);
            _intimidateBtn = MakeCheckBtn("[4] INTIMIDATE", SocialCheckKind.Intimidation);
            grid.AddChild(_persuadeBtn);
            grid.AddChild(_barterBtn);
            grid.AddChild(_medHelpBtn);
            grid.AddChild(_intimidateBtn);
            pane.AddChild(grid);

            var actionRow = new HBoxContainer();
            actionRow.AddThemeConstantOverride("separation", 8);
            _recruitBtn = GodotCrimsonTheme.MakeNavButton("[R] RECRUIT TO SQUAD", primary: true, fontSize: 13);
            _recruitBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _recruitBtn.CustomMinimumSize = new Vector2(0, 34);
            _recruitBtn.Pressed += () => RunRecruitSelected();

            _dialogueBridgeBtn = GodotCrimsonTheme.MakeCompactButton("FACTION LEADER", false, 11, 34);
            _dialogueBridgeBtn.Pressed += OpenMatchingFactionDialogue;
            actionRow.AddChild(_recruitBtn);
            actionRow.AddChild(_dialogueBridgeBtn);
            pane.AddChild(actionRow);

            _outcomeLbl = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.AmberWarn);
            _outcomeLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _outcomeLbl.Visible = false;
            pane.AddChild(_outcomeLbl);
            return pane;
        }

        private Button MakeCheckBtn(string text, SocialCheckKind kind)
        {
            var btn = GodotCrimsonTheme.MakeCompactButton(text, false, 12, 32);
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            btn.Pressed += () => RunSocialCheck(kind);
            return btn;
        }

        private void BuildProximityPrompt(CanvasLayer parent)
        {
            _promptBar = new PanelContainer
            {
                Name = "NpcSocialPromptBar", Visible = false,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1.0f, AnchorBottom = 1.0f,
                OffsetLeft = -230, OffsetRight = 230, OffsetTop = -164, OffsetBottom = -132
            };
            _promptBar.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 12, 5, leftSlashW: 3));
            _promptLbl = GodotCrimsonTheme.MakeLabel("[SHIFT+N] Social", 12, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _promptBar.AddChild(_promptLbl);
            parent.AddChild(_promptBar);
        }

        private void RefreshAll()
        {
            if (_modal == null || !GodotObject.IsInstanceValid(_modal) || _system == null) return;
            var squadCount = _host?.SquadJobs?.MemberCount ?? _system.RecruitedIds.Count;
            var cash = _host?.FactionsWanted?.PlayerCash ?? 1500;
            _squadSummaryLbl.Text = $"RECRUITED: {_system.RecruitedIds.Count}  ·  G45 SQUAD: {squadCount}  ·  CASH ${CashFormat.Compact(cash)}";
            GodotCrimsonTheme.ApplyButtonTheme(_filterAllBtn, !_filterSquadOnly && string.IsNullOrEmpty(_filterFaction), 11, 8, 4);
            GodotCrimsonTheme.ApplyButtonTheme(_filterSquadBtn, _filterSquadOnly, 11, 8, 4);
            RebuildRosterRail();
            RefreshSelectedDetail(cash);
        }

        private void RebuildRosterRail()
        {
            foreach (var child in _rosterListBox.GetChildren()) child.QueueFree();
            var roster = _system.Roster;
            for (var i = 0; i < roster.Count; i++)
            {
                var r = roster[i];
                if (_filterSquadOnly && !r.Recruited) continue;
                if (!string.IsNullOrEmpty(_filterFaction) && !string.Equals(r.FactionId, _filterFaction, StringComparison.OrdinalIgnoreCase)) continue;
                var rec = r;
                var badge = rec.Recruited ? " [SQUAD]" : rec.Hostile ? " [HOSTILE]" : "";
                var btn = GodotCrimsonTheme.MakeCompactButton($"{rec.FullName}{badge} ({rec.Occupation})", _selected?.NpcId == rec.NpcId, 11, 26);
                btn.Alignment = HorizontalAlignment.Left;
                btn.Pressed += () => { _selected = rec; _lastOutcomeText = ""; RefreshAll(); };
                _rosterListBox.AddChild(btn);
            }
        }

        private void RefreshSelectedDetail(int cash)
        {
            if (_selected == null) return;
            var facCol = FactionRoster.GetBannerColor(_selected.FactionId);
            _nameLbl.Text = _selected.FullName.ToUpperInvariant();
            _factionLbl.Text = _selected.FactionId.ToUpperInvariant();
            _factionPill.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(facCol.Darkened(0.25f), facCol, 1, 2, 8, 3));
            var discText = _selected.TradeDiscountPct > 0 ? $"  ·  DISCOUNT {_selected.TradeDiscountPct}%" : "";
            _metaLbl.Text = $"{_selected.Occupation}  ·  {_selected.AssignedDistrict}{discText}";
            _traitsLbl.Text = $"TRAITS: {string.Join("  ·  ", _selected.Traits)}";
            _backstoryLbl.Text = $"\"{_selected.Backstory}\"";

            var dispSign = _selected.Disposition >= 0 ? "+" : "";
            var stateTag = _selected.Recruited ? "IN SQUAD" : _selected.Hostile ? "HOSTILE" : FactionRoster.FormatStandingLabel(_selected.Disposition);
            _dispLbl.Text = $"DISPOSITION {dispSign}{_selected.Disposition} ({stateTag})";
            _dispLbl.AddThemeColorOverride("font_color", _selected.Recruited ? GodotCrimsonTheme.HpGood : FactionRoster.GetStandingColor(_selected.Disposition));
            _dispBar.Value = _selected.Disposition;
            _jobsLbl.Text = $"G45 SQUAD JOBS: Primary [{_selected.PrimaryJob}]  ·  Secondary [{_selected.SecondaryJob}]";

            var skill = ResolvePlayerLeadershipSkill();
            _persuadeBtn.Text = $"[1] PERSUADE ({_system.PreviewCheckChancePct(_selected.NpcId, SocialCheckKind.Persuasion, skill)}%)";
            _barterBtn.Text = $"[2] BARTER ({_system.PreviewCheckChancePct(_selected.NpcId, SocialCheckKind.Barter, skill)}%)";
            _medHelpBtn.Text = $"[3] MED-HELP ({_system.PreviewCheckChancePct(_selected.NpcId, SocialCheckKind.MedHelp, skill)}%)";
            _intimidateBtn.Text = $"[4] INTIMIDATE ({_system.PreviewCheckChancePct(_selected.NpcId, SocialCheckKind.Intimidation, skill)}%)";

            _recruitBtn.Disabled = _selected.Recruited || _selected.Hostile || !_selected.Recruitable;
            _recruitBtn.Text = _selected.Recruited
                ? $"IN G45 SQUAD ({_selected.PrimaryJob})"
                : $"[R] RECRUIT (${_selected.RecruitCostCash} · CASH ${CashFormat.Compact(cash)})";

            _outcomeLbl.Visible = !string.IsNullOrWhiteSpace(_lastOutcomeText);
            _outcomeLbl.Text = _lastOutcomeText;
            _outcomeLbl.AddThemeColorOverride("font_color", _lastOutcomeColor);
        }

        private void OpenMatchingFactionDialogue()
        {
            if (_selected == null || _host?.FactionsWanted == null || _host.NpcDialogueOverlay == null) return;
            var npcs = _host.FactionsWanted.Npcs;
            for (var i = 0; i < npcs.Count; i++)
            {
                if (!string.Equals(npcs[i].FactionId, _selected.FactionId, StringComparison.OrdinalIgnoreCase)) continue;
                Close();
                _host.NpcDialogueOverlay.OpenDialogue(npcs[i].NpcId);
                return;
            }
        }

        private int ResolvePlayerLeadershipSkill()
        {
            var lvl = _host?.SquadJobs?.Level("player", SquadSkill.Leadership) ?? 0;
            return Math.Clamp(DefaultLeadershipSkill + lvl * 5, 10, 95);
        }

        private void ClearUiRefs()
        {
            _layer = null; _modal = null; _promptBar = null; _rosterListBox = null;
            _selected = null;
        }
    }
}
