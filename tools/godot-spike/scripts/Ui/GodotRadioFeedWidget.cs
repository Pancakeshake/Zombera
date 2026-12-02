// GodotRadioFeedWidget.cs — Milestone G17: Compact Crimson Containment live emergency radio
// dispatch ticker mounted on its own CanvasLayer (bottom-left above the action bar, toggleable
// with [J], auto-hidden on menus/panels/--hide-hud so zero impact on Gate 3 QA captures).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotRadioFeedWidget
    {
        private const int VisibleRowCount = 3;

        private sealed class DispatchRowUi
        {
            public PanelContainer Card;
            public ColorRect Stripe;
            public Label MetaLabel;
            public Label HeadlineLabel;
            public Label DetailLabel;
        }

        private readonly DispatchRowUi[] _rows = new DispatchRowUi[VisibleRowCount];
        private CanvasLayer _layer;
        private PanelContainer _panel;
        private ColorRect _liveDot;
        private Label _freqLabel, _eventBadgeLabel;
        private GodotWorldEventDirector _director;

        private bool _userEnabled; // #07 A5: hidden by default; [J] opens it on demand.
        private int _lastRevision = -1, _lastCountdownSec = -2;
        private float _blinkAccum;

        public bool IsUserEnabled => _userEnabled;

        /// Recent EBS broadcasts (newest first) for an F5/Missions Radio tab to display in-panel.
        public System.Collections.Generic.List<string> GetRecentBroadcastLines()
        {
            var lines = new System.Collections.Generic.List<string>(8);
            if (_director == null) return lines;
            for (var i = 0; i < 8; i++)
            {
                var d = _director.GetDispatchNewest(i);
                if (d == null) break;
                lines.Add($"{d.Channel} // {d.Timestamp} · {d.Headline}");
            }
            return lines;
        }

        public void Initialize(Node3D parent, GodotWorldEventDirector director)
        {
            _director = director;
            _layer = new CanvasLayer { Name = "CrimsonRadioFeedLayer", Layer = 6 };
            parent?.AddChild(_layer);

            var root = new Control { Name = "RadioFeedRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(root);

            _panel = new PanelContainer
            {
                Name = "RadioTickerCard",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0f, AnchorRight = 0f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = 18f, OffsetRight = 408f, OffsetTop = -318f, OffsetBottom = -114f
            };
            _panel.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(new Color(0.043f, 0.047f, 0.059f, 0.91f), GodotCrimsonTheme.Hairline, 1, 2, 10, 8, leftSlashW: 3));
            root.AddChild(_panel);

            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 5);
            _panel.AddChild(vbox);

            BuildHeader(vbox);
            BuildRows(vbox);
            _layer.Visible = false;
        }

        public void Toggle()
        {
            _userEnabled = !_userEnabled;
            if (!_userEnabled && _layer != null) _layer.Visible = false;
        }

        public void SetUserEnabled(bool enabled)
        {
            _userEnabled = enabled;
            if (!enabled && _layer != null) _layer.Visible = false;
        }

        public void Refresh(float dt, bool shouldShow)
        {
            if (_layer == null) return;
            var visible = shouldShow && _userEnabled && _director != null;
            _layer.Visible = visible;
            if (!visible) return;

            _blinkAccum += dt;
            if (_liveDot != null)
            {
                var pulse = 0.50f + 0.50f * MathF.Sin(_blinkAccum * 5.2f);
                _liveDot.Color = new Color(0.95f, 0.22f, 0.26f, 0.45f + pulse * 0.55f);
            }

            var active = _director.GetLatestActiveEvent();
            var countdownSec = active != null ? (int)MathF.Ceiling(active.RemainingSec) : -1;
            var rev = _director.DispatchRevision;
            if (rev == _lastRevision && countdownSec == _lastCountdownSec) return;

            _lastRevision = rev;
            _lastCountdownSec = countdownSec;
            UpdateEventBadge(active, countdownSec);
            UpdateDispatchRows();
        }

        private void BuildHeader(VBoxContainer parent)
        {
            var hdr = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            hdr.AddThemeConstantOverride("separation", 7);
            parent.AddChild(hdr);

            var dotWrap = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            _liveDot = new ColorRect { CustomMinimumSize = new Vector2(8f, 8f), Color = GodotCrimsonTheme.CrimsonBright, MouseFilter = Control.MouseFilterEnum.Ignore };
            dotWrap.AddChild(_liveDot);
            hdr.AddChild(dotWrap);

            var freqPill = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            freqPill.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(new Color(0.78f, 0.19f, 0.22f, 0.26f), GodotCrimsonTheme.Crimson, 1, 2, 6, 2));
            _freqLabel = GodotCrimsonTheme.MakeLabel("CH 104.7 // EBS", 10, GodotCrimsonTheme.Bone);
            freqPill.AddChild(_freqLabel);
            hdr.AddChild(freqPill);

            var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            hdr.AddChild(spacer);

            var badgePill = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            badgePill.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(new Color(0.11f, 0.10f, 0.13f, 0.92f), GodotCrimsonTheme.Hairline, 1, 2, 6, 2));
            _eventBadgeLabel = GodotCrimsonTheme.MakeLabel("STANDBY", 10, GodotCrimsonTheme.AmberWarn);
            badgePill.AddChild(_eventBadgeLabel);
            hdr.AddChild(badgePill);

            hdr.AddChild(GodotCrimsonTheme.MakeLabel("[J]", 10, GodotCrimsonTheme.Muted));
        }

        private void BuildRows(VBoxContainer parent)
        {
            for (var i = 0; i < VisibleRowCount; i++)
            {
                var card = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                card.AddThemeStyleboxOverride("panel",
                    GodotCrimsonTheme.MakeBox(new Color(0.075f, 0.073f, 0.088f, 0.88f), GodotCrimsonTheme.HairlineSoft, 1, 2, 6, 4));
                parent.AddChild(card);

                var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                row.AddThemeConstantOverride("separation", 7);
                card.AddChild(row);

                var stripe = new ColorRect { CustomMinimumSize = new Vector2(3f, 38f), Color = GodotCrimsonTheme.StaminaCol, MouseFilter = Control.MouseFilterEnum.Ignore };
                row.AddChild(stripe);

                var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
                col.AddThemeConstantOverride("separation", 1);
                row.AddChild(col);

                var meta = GodotCrimsonTheme.MakeLabel("", 9, GodotCrimsonTheme.Muted);
                var headline = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.Bone);
                headline.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                var detail = GodotCrimsonTheme.MakeLabel("", 10, new Color(0.76f, 0.75f, 0.72f, 0.92f));
                detail.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

                col.AddChild(meta);
                col.AddChild(headline);
                col.AddChild(detail);

                _rows[i] = new DispatchRowUi { Card = card, Stripe = stripe, MetaLabel = meta, HeadlineLabel = headline, DetailLabel = detail };
            }
        }

        private void UpdateEventBadge(ActiveWorldEventDto active, int countdownSec)
        {
            if (_eventBadgeLabel == null) return;
            if (active == null || countdownSec <= 0)
            {
                _eventBadgeLabel.Text = "MONITORING";
                _eventBadgeLabel.AddThemeColorOverride("font_color", GodotCrimsonTheme.Muted);
                return;
            }
            var mins = countdownSec / 60;
            var secs = countdownSec % 60;
            var shortTag = active.Type switch
            {
                "supply_drop" => "SUPPLY DROP",
                "horde_surge" => "HORDE SURGE",
                "trader_caravan" => "CARAVAN -20%",
                "storm_front" => "STORM FRONT",
                _ => "NIGHTFALL"
            };
            _eventBadgeLabel.Text = $"{shortTag} · {mins:D2}:{secs:D2}";
            var col = active.Type == "horde_surge" ? GodotCrimsonTheme.CrimsonBright
                : active.Type == "supply_drop" ? GodotCrimsonTheme.HpGood : GodotCrimsonTheme.AmberWarn;
            _eventBadgeLabel.AddThemeColorOverride("font_color", col);
        }

        private void UpdateDispatchRows()
        {
            for (var i = 0; i < VisibleRowCount; i++)
            {
                var d = _director.GetDispatchNewest(i);
                var ui = _rows[i];
                ui.Card.Visible = d != null;
                if (d == null) continue;

                ui.Stripe.Color = d.Severity switch
                {
                    "critical" => GodotCrimsonTheme.CrimsonBright,
                    "warn" => GodotCrimsonTheme.AmberWarn,
                    _ => GodotCrimsonTheme.StaminaCol
                };
                ui.MetaLabel.Text = $"{d.Channel} // {d.Timestamp}";
                ui.HeadlineLabel.Text = d.Headline;
                ui.DetailLabel.Text = d.Detail;
            }
        }
    }
}
