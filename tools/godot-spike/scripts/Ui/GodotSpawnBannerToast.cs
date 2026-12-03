// GodotSpawnBannerToast.cs — Crimson Containment top-right spawn arrival toast banner.
// Replaces permanent 3D floating "OWNED HOME" text with a brief, non-intrusive HUD toast
// positioned cleanly below the top command bar (0.25s slide/pop-in, 3.5s hold, 0.6s fade-out).

using System;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSpawnBannerToast : Control
    {
        private const float TopOffsetPx = 52f;
        private const float RightMarginDefaultPx = 14f;
        private const float RightMarginWithMinimapPx = 232f;
        private const float CardWidthPx = 336f;
        private const float SlideDistancePx = 22f;

        private const float PopInSec = 0.25f;
        private const float HoldSec = 3.50f;
        private const float FadeOutSec = 0.60f;
        private const float MaxWaitForPlaySec = 30.0f;

        private enum ToastPhase { Hidden, WaitingForPlay, PopIn, Hold, FadeOut }

        private static readonly Color HomeAccent = new(0.24f, 0.90f, 0.56f, 1.0f);
        private static readonly Color CardBg = new(0.043f, 0.047f, 0.059f, 0.92f);

        private ZomberaMain _host;
        private CanvasLayer _layer;
        private CanvasLayer _bootMenuLayer;
        private PanelContainer _card;
        private Label _eyebrowLbl;
        private Label _titleLbl;
        private Label _subtitleLbl;
        private StyleBoxFlat _homeStyle;
        private StyleBoxFlat _scavengeStyle;

        private ToastPhase _phase = ToastPhase.Hidden;
        private float _phaseElapsed;
        private float _waitElapsed;

        public bool IsShowing => _phase is ToastPhase.PopIn or ToastPhase.Hold or ToastPhase.FadeOut;

        public void Initialize(ZomberaMain host)
        {
            if (host == null || _layer != null) return;
            _host = host;
            Name = "SpawnBannerToastHost";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);

            _homeStyle = CT.MakeBox(CardBg, HomeAccent, borderW: 1, radius: 3, padH: 14, padV: 9, leftSlashW: 3);
            _scavengeStyle = CT.MakeBox(CardBg, CT.CrimsonBright, borderW: 1, radius: 3, padH: 14, padV: 9, leftSlashW: 3);

            _layer = new CanvasLayer { Name = "SpawnBannerToastLayer", Layer = 5, Visible = false };
            host.AddChild(_layer);
            _layer.AddChild(this);

            BuildCard();
            SetProcess(true);
        }

        public void ShowToast(string title, string subtitle, bool ownsHome)
        {
            if (_card == null || _layer == null || !GodotObject.IsInstanceValid(_card)) return;
            if (_host == null || _host.HideHud || _host.IsQaHudHidden)
            {
                HideNow();
                return;
            }

            _eyebrowLbl.Text = ownsHome ? "SAFEHOUSE DEPLOYMENT" : "SURVIVAL DEPLOYMENT";
            _eyebrowLbl.AddThemeColorOverride("font_color", ownsHome ? HomeAccent : CT.CrimsonBright);
            _titleLbl.Text = string.IsNullOrWhiteSpace(title) ? "SURVIVAL SECTOR" : title;
            _subtitleLbl.Text = subtitle ?? "";
            _subtitleLbl.Visible = !string.IsNullOrWhiteSpace(subtitle);
            _card.AddThemeStyleboxOverride("panel", ownsHome ? _homeStyle : _scavengeStyle);

            _phaseElapsed = 0f;
            _waitElapsed = 0f;
            if (IsGameplayReady())
                BeginPopIn();
            else
            {
                _phase = ToastPhase.WaitingForPlay;
                _layer.Visible = false;
            }
        }

        public void HideNow()
        {
            _phase = ToastPhase.Hidden;
            _phaseElapsed = 0f;
            _waitElapsed = 0f;
            if (_card != null && GodotObject.IsInstanceValid(_card))
                _card.Visible = false;
            if (_layer != null && GodotObject.IsInstanceValid(_layer))
                _layer.Visible = false;
        }

        public override void _Process(double delta)
        {
            if (_phase == ToastPhase.Hidden || _layer == null || _card == null) return;
            var dt = Math.Clamp((float)delta, 0.001f, 0.1f);

            if (_host == null || !GodotObject.IsInstanceValid(_host) || _host.HideHud || _host.IsQaHudHidden)
            {
                HideNow();
                return;
            }

            if (_phase == ToastPhase.WaitingForPlay)
            {
                TickWaiting(dt);
                return;
            }

            if (GodotNpcDialogueOverlay.AnyFullBleedPanelOpen || IsBootMenuVisible())
            {
                _layer.Visible = false;
                return;
            }

            _layer.Visible = true;
            AdvanceActivePhase(dt);
        }

        private void TickWaiting(float dt)
        {
            _waitElapsed += dt;
            if (_waitElapsed >= MaxWaitForPlaySec)
            {
                HideNow();
                return;
            }
            if (IsGameplayReady())
                BeginPopIn();
        }

        private void BeginPopIn()
        {
            _phase = ToastPhase.PopIn;
            _phaseElapsed = 0f;
            _card.Visible = true;
            _layer.Visible = true;
            ApplyCardVisualState(0f, SlideDistancePx);
        }

        private void AdvanceActivePhase(float dt)
        {
            _phaseElapsed += dt;
            switch (_phase)
            {
                case ToastPhase.PopIn:
                {
                    var u = Math.Clamp(_phaseElapsed / PopInSec, 0f, 1f);
                    var inv = 1f - u;
                    var eased = 1f - inv * inv * inv;
                    ApplyCardVisualState(eased, (1f - eased) * SlideDistancePx);
                    if (u >= 1f) { _phase = ToastPhase.Hold; _phaseElapsed = 0f; }
                    break;
                }
                case ToastPhase.Hold:
                {
                    ApplyCardVisualState(1f, 0f);
                    if (_phaseElapsed >= HoldSec) { _phase = ToastPhase.FadeOut; _phaseElapsed = 0f; }
                    break;
                }
                case ToastPhase.FadeOut:
                {
                    var u = Math.Clamp(_phaseElapsed / FadeOutSec, 0f, 1f);
                    var alpha = 1f - u * u * (3f - 2f * u);
                    ApplyCardVisualState(alpha, u * 10f);
                    if (u >= 1f) HideNow();
                    break;
                }
            }
        }

        private void ApplyCardVisualState(float alpha, float slideX)
        {
            var rightMargin = _host?.TacticalMinimap?.IsUserEnabled == true
                ? RightMarginWithMinimapPx
                : RightMarginDefaultPx;
            _card.OffsetRight = -rightMargin + slideX;
            _card.OffsetLeft = -rightMargin - CardWidthPx + slideX;
            _card.OffsetTop = TopOffsetPx;
            _card.Modulate = new Color(1f, 1f, 1f, Math.Clamp(alpha, 0f, 1f));
        }

        private bool IsGameplayReady() =>
            _host != null && GodotObject.IsInstanceValid(_host)
            && !_host.HideHud && !_host.IsQaHudHidden
            && !GodotNpcDialogueOverlay.AnyFullBleedPanelOpen
            && !IsBootMenuVisible();

        private bool IsBootMenuVisible()
        {
            if (_host == null || !GodotObject.IsInstanceValid(_host)) return false;
            if (_bootMenuLayer == null || !GodotObject.IsInstanceValid(_bootMenuLayer))
                _bootMenuLayer = _host.GetNodeOrNull<CanvasLayer>("CrimsonBootMenuLayer");
            return _bootMenuLayer != null && GodotObject.IsInstanceValid(_bootMenuLayer) && _bootMenuLayer.Visible;
        }

        private void BuildCard()
        {
            _card = new PanelContainer
            {
                Name = "SpawnBannerToastCard",
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 1f,
                AnchorRight = 1f,
                AnchorTop = 0f,
                AnchorBottom = 0f,
                OffsetLeft = -(RightMarginDefaultPx + CardWidthPx),
                OffsetRight = -RightMarginDefaultPx,
                OffsetTop = TopOffsetPx,
                OffsetBottom = TopOffsetPx + 66f
            };
            _card.AddThemeStyleboxOverride("panel", _homeStyle);
            AddChild(_card);

            var vbox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 2);
            _card.AddChild(vbox);

            _eyebrowLbl = CT.MakeLabel("SAFEHOUSE DEPLOYMENT", 9, HomeAccent);
            _eyebrowLbl.MouseFilter = MouseFilterEnum.Ignore;
            vbox.AddChild(_eyebrowLbl);

            _titleLbl = CT.MakeLabel("OWNED HOME", 13, CT.Bone);
            _titleLbl.MouseFilter = MouseFilterEnum.Ignore;
            _titleLbl.ClipText = true;
            vbox.AddChild(_titleLbl);

            _subtitleLbl = CT.MakeLabel("", 11, CT.Muted);
            _subtitleLbl.MouseFilter = MouseFilterEnum.Ignore;
            _subtitleLbl.ClipText = true;
            vbox.AddChild(_subtitleLbl);
        }
    }
}
