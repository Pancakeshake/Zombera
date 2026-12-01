// GodotNpcDialogueOverlay.Wanted.cs — Crisp Crimson Containment Wanted 0->5 Star Escalation Badge,
// heat progression meter, response-tier dispatch readout, and Prison Custody / Bail / Escape flow.

using System;
using Godot;
using Zombera.Economy;
using Zombera.Wanted;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotNpcDialogueOverlay
    {
        private const int MaxWantedStars = 5;

        private PanelContainer _wantedBox;
        private readonly PanelContainer[] _starPips = new PanelContainer[MaxWantedStars];
        private readonly Label[] _starLabels = new Label[MaxWantedStars];
        private Label _wantedTierLbl, _wantedMetaLbl, _wantedCrimeLbl, _wantedFeedbackLbl;
        private ProgressBar _heatBar;
        private Button _bailBtn, _surrenderBtn, _escapeBtn;

        public string LastWantedFeedback { get; private set; } = "";

        private void BuildWantedStarHud(CanvasLayer parent)
        {
            _wantedBox = new PanelContainer
            {
                Name = "WantedStarHud", Visible = false,
                AnchorLeft = 1.0f, AnchorRight = 1.0f, AnchorTop = 0.0f, AnchorBottom = 0.0f,
                OffsetLeft = -318, OffsetRight = -16, OffsetTop = 62, OffsetBottom = 216
            };
            _wantedBox.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 12, 10, leftSlashW: 4));

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 5);
            _wantedBox.AddChild(vbox);

            // Top row: Escalation Tier badge + 5 styled star pips
            var topRow = new HBoxContainer();
            topRow.AddThemeConstantOverride("separation", 6);
            _wantedTierLbl = GodotCrimsonTheme.MakeLabel("CLEAR", 11, GodotCrimsonTheme.Bone);
            _wantedTierLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            topRow.AddChild(_wantedTierLbl);

            var starsRow = new HBoxContainer();
            starsRow.AddThemeConstantOverride("separation", 3);
            for (var i = 0; i < MaxWantedStars; i++)
            {
                var pip = new PanelContainer { CustomMinimumSize = new Vector2(24, 24) };
                pip.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, GodotCrimsonTheme.HairlineSoft, 1, 2, 0, 0));
                var lbl = GodotCrimsonTheme.MakeLabel("☆", 14, GodotCrimsonTheme.Muted, HorizontalAlignment.Center);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                pip.AddChild(lbl);
                _starPips[i] = pip;
                _starLabels[i] = lbl;
                starsRow.AddChild(pip);
            }
            topRow.AddChild(starsRow);
            vbox.AddChild(topRow);

            // Heat / Sentence progress bar
            _heatBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8) };
            vbox.AddChild(_heatBar);

            _wantedMetaLbl = GodotCrimsonTheme.MakeLabel("BOUNTY $0", 11, GodotCrimsonTheme.Bone);
            _wantedCrimeLbl = GodotCrimsonTheme.MakeLabel("", 10, GodotCrimsonTheme.Muted);
            _wantedCrimeLbl.Visible = false;
            _wantedFeedbackLbl = GodotCrimsonTheme.MakeLabel("", 10, GodotCrimsonTheme.AmberWarn);
            _wantedFeedbackLbl.Visible = false;
            vbox.AddChild(_wantedMetaLbl);
            vbox.AddChild(_wantedCrimeLbl);
            vbox.AddChild(_wantedFeedbackLbl);

            // Prison / Bail / Surrender action bar
            var btns = new HBoxContainer();
            btns.AddThemeConstantOverride("separation", 6);
            _surrenderBtn = GodotCrimsonTheme.MakeCompactButton("SURRENDER", false, 11, 26);
            _surrenderBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _surrenderBtn.Pressed += OnSurrenderClicked;

            _escapeBtn = GodotCrimsonTheme.MakeCompactButton("BREAK OUT", false, 11, 26);
            _escapeBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _escapeBtn.Pressed += OnEscapeClicked;

            _bailBtn = GodotCrimsonTheme.MakeCompactButton("PAY BAIL", true, 11, 26);
            _bailBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _bailBtn.Pressed += OnPayBailClicked;

            btns.AddChild(_surrenderBtn);
            btns.AddChild(_escapeBtn);
            btns.AddChild(_bailBtn);
            vbox.AddChild(btns);
            parent.AddChild(_wantedBox);
        }

        public bool TriggerSurrenderFromUi()
        {
            var ok = _system?.SurrenderOrArrest() ?? false;
            LastWantedFeedback = ok ? "Surrendered to Precinct Custody." : "No active warrant to surrender.";
            return ok;
        }

        public bool TriggerPayBailFromUi()
        {
            if (_system == null) return false;
            var cost = _system.WantedState.IsImprisoned ? _system.WantedState.BailAmount : _system.WantedState.BountyAmount;
            var ok = _system.PayBail();
            LastWantedFeedback = ok
                ? $"Cleared record (${CashFormat.Compact(cost)} paid)."
                : $"Need ${CashFormat.Compact(cost)} (have ${CashFormat.Compact(_system.PlayerCash)}).";
            return ok;
        }

        public bool TriggerEscapeFromUi()
        {
            var ok = _system?.AttemptPrisonEscape() ?? false;
            LastWantedFeedback = _system?.WantedState?.LastStatusMessage ?? (ok ? "Escaped custody!" : "Escape failed.");
            return ok;
        }

        private void OnSurrenderClicked() => TriggerSurrenderFromUi();
        private void OnPayBailClicked() => TriggerPayBailFromUi();
        private void OnEscapeClicked() => TriggerEscapeFromUi();

        private void UpdateWantedBadge(bool allowVisible)
        {
            if (_wantedBox == null || !GodotObject.IsInstanceValid(_wantedBox) || _system == null) return;
            var w = _system.WantedState;
            var show = allowVisible && (w.WantedLevel > 0 || w.IsImprisoned);
            _wantedBox.Visible = show;
            if (!show) return;

            var stars = Math.Clamp(w.WantedLevel, 0, MaxWantedStars);
            var flashPhase = ((int)(_pulseAccum * 4.0f) % 2) == 0;
            var borderCol = w.IsImprisoned ? GodotCrimsonTheme.AmberWarn
                : w.HasLineOfSight ? (flashPhase ? GodotCrimsonTheme.CrimsonBright : new Color(0.24f, 0.56f, 0.96f))
                : GodotCrimsonTheme.Crimson;
            _wantedBox.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, borderCol, 1, 2, 12, 10, leftSlashW: 4));

            UpdateStarPips(stars, w.HasLineOfSight, flashPhase);

            if (w.IsImprisoned)
            {
                _wantedTierLbl.Text = "IN CUSTODY · HOLDING CELL";
                _wantedTierLbl.AddThemeColorOverride("font_color", GodotCrimsonTheme.AmberWarn);
                _heatBar.MaxValue = Math.Max(15f, w.SentenceSec);
                _heatBar.Value = w.SentenceSec;
                _wantedMetaLbl.Text = $"SENTENCE {w.SentenceSec:F0}s  ·  BAIL {w.FormatBailCash()}  ·  CASH ${CashFormat.Compact(_system.PlayerCash)}";
            }
            else
            {
                _wantedTierLbl.Text = $"{stars}★ {FormatTierLabel(w.ResponseTier)}";
                _wantedTierLbl.AddThemeColorOverride("font_color", stars >= 3 ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.AmberWarn);
                _heatBar.MaxValue = 100f;
                _heatBar.Value = Math.Clamp(w.Heat, 0, 100);
                var status = w.HasLineOfSight ? "LOS ACTIVE" : $"EVADE {w.LosCooldownSec:F0}s";
                _wantedMetaLbl.Text = $"BOUNTY {w.FormatBountyCash()}  ·  UNITS {w.ActiveResponseUnits}  ·  {status}";
            }

            var hasCrime = w.CrimeLog.Count > 0;
            _wantedCrimeLbl.Visible = hasCrime;
            if (hasCrime)
            {
                var last = w.CrimeLog[^1];
                _wantedCrimeLbl.Text = $"LAST: {last.Summary} (+{last.HeatAdded} heat)";
            }

            _wantedFeedbackLbl.Visible = !string.IsNullOrWhiteSpace(LastWantedFeedback);
            _wantedFeedbackLbl.Text = LastWantedFeedback;

            _surrenderBtn.Visible = !w.IsImprisoned && w.WantedLevel > 0;
            _escapeBtn.Visible = w.IsImprisoned;
            var bailCost = w.IsImprisoned ? w.BailAmount : w.BountyAmount;
            var canAfford = _system.PlayerCash >= bailCost;
            _bailBtn.Text = w.IsImprisoned ? $"PAY BAIL ({w.FormatBailCash()})" : $"PAY BOUNTY ({w.FormatBountyCash()})";
            _bailBtn.Disabled = !canAfford && bailCost > 0;
        }

        private void UpdateStarPips(int stars, bool hasLos, bool flashPhase)
        {
            for (var i = 0; i < MaxWantedStars; i++)
            {
                var active = i < stars;
                _starLabels[i].Text = active ? "★" : "☆";
                var starCol = !active ? GodotCrimsonTheme.Muted
                    : (hasLos && flashPhase) ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.CrimsonBright;
                _starLabels[i].AddThemeColorOverride("font_color", starCol);
                var bg = active ? new Color(0.24f, 0.06f, 0.08f, 0.95f) : GodotCrimsonTheme.PanelCard;
                var bd = active ? starCol : GodotCrimsonTheme.HairlineSoft;
                _starPips[i].AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(bg, bd, 1, 2, 0, 0));
            }
        }

        private static string FormatTierLabel(WantedResponseTier tier) => tier switch
        {
            WantedResponseTier.LocalOfficer => "LOCAL OFFICER",
            WantedResponseTier.CruiserUnit => "CRUISER UNIT",
            WantedResponseTier.SWAT => "SWAT RESPONSE",
            WantedResponseTier.NationalGuard => "NATIONAL GUARD",
            _ => "CLEAR"
        };
    }
}
