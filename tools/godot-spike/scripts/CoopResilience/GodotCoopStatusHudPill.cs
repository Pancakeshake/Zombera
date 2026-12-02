// GodotCoopStatusHudPill.cs — G57 compact Crimson Containment Co-op Resilience HUD badge:
// displays Host/Client role & ping, live 140m AOI zombie sync count, interactive Pause/Speed vote chip,
// 45s reconnect grace countdown bar (auto-illuminates when a peer disconnects), and Keybinds toggle chip.
using System;
using System.Collections.Generic;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCoopStatusHudPill : Control
    {
        private const float RefreshIntervalSec = 0.25f;
        private const int MaxZombieSampleCap = 512;
        private const float PillTopY = 112f;
        private const float PillCompactBottomY = 146f;
        private const float PillGraceBottomY = 172f;

        private readonly Vector2[] _zombiePosBuf = new Vector2[MaxZombieSampleCap];
        private readonly List<int> _relevantScratch = new(128);

        private ZomberaMain _host;
        private GodotCoopResilienceSystem _coop;
        private PanelContainer _pill;
        private ColorRect _statusDot;
        private Label _rolePingLbl;
        private Label _aoiLbl;
        private Button _speedChipBtn;
        private Button _keysBtn;
        private VBoxContainer _graceBox;
        private Label _graceLbl;
        private ProgressBar _graceBar;
        private float _accumSec;

        public event Action ToggleKeybindsRequested;

        public string RolePingText => _rolePingLbl?.Text ?? string.Empty;
        public string AoiSummaryText => _aoiLbl?.Text ?? string.Empty;
        public string SpeedVoteText => _speedChipBtn?.Text ?? string.Empty;
        public bool GraceBarVisible => _graceBox?.Visible == true;
        public bool IsPillVisible => _pill?.Visible == true;
        public float GraceRemainingSec { get; private set; }
        public float GraceWindowSec { get; private set; } = PeerReconnectSession.DefaultGraceWindowSec;

        public void Initialize(ZomberaMain host, GodotCoopResilienceSystem coop)
        {
            _host = host;
            _coop = coop;
            Name = "CoopResilienceStatusHost";
            ProcessPriority = 50;
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);

            if (host != null)
            {
                var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
                if (hudLayer != null) hudLayer.AddChild(this);
                else { var fb = new CanvasLayer { Name = "CoopResilienceHudLayer", Layer = 5 }; host.AddChild(fb); fb.AddChild(this); }
            }

            BuildPillLayout();
            RefreshNow();
        }

        public void BindSystem(GodotCoopResilienceSystem coop)
        {
            _coop = coop;
            RefreshNow();
        }

        public void Tick(float dt)
        {
            if (_pill == null) return;
            SyncVisibility();
            _accumSec += MathF.Max(0f, dt);
            if (_accumSec < RefreshIntervalSec) return;
            _accumSec = 0f;
            RefreshNow();
        }

        public override void _Process(double delta) => SyncVisibility();

        public void RefreshNow()
        {
            if (_pill == null || _coop == null) return;
            SyncVisibility();
            UpdateRoleAndPing();
            UpdateAoiZombieSummary();
            UpdateSpeedChip();
            UpdateReconnectGraceBar();
        }

        private void BuildPillLayout()
        {
            // Seated cleanly below top-left TopBar (0..42) and Diagnostics/Debug strip (50..104) with zero overlap.
            _pill = new PanelContainer
            {
                Name = "CoopResiliencePill",
                AnchorLeft = 0f, AnchorRight = 0f, AnchorTop = 0f, AnchorBottom = 0f,
                OffsetLeft = 12f, OffsetRight = 376f, OffsetTop = PillTopY, OffsetBottom = PillCompactBottomY,
                MouseFilter = MouseFilterEnum.Stop
            };
            _pill.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelBg, CT.Hairline, 1, 2, 8, 4, leftSlashW: 3));
            AddChild(_pill);

            var outer = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            outer.AddThemeConstantOverride("separation", 4);
            _pill.AddChild(outer);

            var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            topRow.AddThemeConstantOverride("separation", 6);
            outer.AddChild(topRow);

            _statusDot = new ColorRect { Color = CT.HpGood, CustomMinimumSize = new Vector2(8f, 8f), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            topRow.AddChild(_statusDot);

            _rolePingLbl = CT.MakeLabel("HOST · 0ms", 11, CT.Bone);
            topRow.AddChild(_rolePingLbl);
            topRow.AddChild(CT.MakeHairline(vertical: true, thickness: 1f));

            _aoiLbl = CT.MakeLabel("AOI 0/0 Z", 11, CT.Muted);
            _aoiLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            topRow.AddChild(_aoiLbl);

            _speedChipBtn = CT.MakeCompactButton("1x", active: false, fontSize: 11, minH: 22);
            _speedChipBtn.CustomMinimumSize = new Vector2(58f, 22f);
            _speedChipBtn.Pressed += OnSpeedChipPressed;
            topRow.AddChild(_speedChipBtn);

            _keysBtn = CT.MakeCompactButton("KEYS", active: false, fontSize: 11, minH: 22);
            _keysBtn.CustomMinimumSize = new Vector2(48f, 22f);
            _keysBtn.Pressed += () => ToggleKeybindsRequested?.Invoke();
            topRow.AddChild(_keysBtn);

            BuildGraceBar(outer);
        }

        private void BuildGraceBar(VBoxContainer outer)
        {
            _graceBox = new VBoxContainer { Name = "ReconnectGraceBox", Visible = false };
            _graceBox.AddThemeConstantOverride("separation", 2);
            outer.AddChild(_graceBox);

            _graceLbl = CT.MakeLabel("RECONNECT GRACE 45s", 10, CT.AmberWarn);
            _graceBox.AddChild(_graceLbl);

            _graceBar = new ProgressBar
            {
                MinValue = 0f,
                MaxValue = PeerReconnectSession.DefaultGraceWindowSec,
                Value = 0f,
                ShowPercentage = false,
                CustomMinimumSize = new Vector2(0f, 6f)
            };
            _graceBar.AddThemeStyleboxOverride("background", CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 1, 0, 0));
            _graceBar.AddThemeStyleboxOverride("fill", CT.MakeBox(CT.CrimsonBright, CT.Crimson, 0, 1, 0, 0));
            _graceBox.AddChild(_graceBar);
        }

        private void UpdateRoleAndPing()
        {
            var session = _host?.CoopSession;
            var isLiveCoop = session is { IsActive: true };
            var peers = Math.Max(1, _coop.ConnectedPeerCount);
            var pingMs = isLiveCoop ? Mathf.RoundToInt((float)session.LastRttMs) : 0;
            var role = isLiveCoop ? (peers > 1 ? $"CO-OP {peers}P" : "CLIENT") : (peers > 1 ? $"HOST {peers}P" : "HOST");
            _rolePingLbl.Text = $"{role} · {pingMs}ms";
            _statusDot.Color = pingMs > 160 ? CT.CrimsonBright : (pingMs > 80 ? CT.AmberWarn : CT.HpGood);
        }

        private void UpdateAoiZombieSummary()
        {
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies != null && zombies.Count > 0)
            {
                var count = Math.Min(zombies.Count, MaxZombieSampleCap);
                for (var i = 0; i < count; i++)
                    _zombiePosBuf[i] = new Vector2(zombies[i].X, zombies[i].Z);
                _coop.FilterZombiesForPeer(1, _zombiePosBuf.AsSpan(0, count), _relevantScratch);
            }

            var aoi = _coop.LastAoiFilter;
            _aoiLbl.Text = $"AOI {aoi.RelevantZombies}/{aoi.TotalZombies} Z";
        }

        private void UpdateSpeedChip()
        {
            var chip = _coop.FormatSpeedVoteChip();
            _speedChipBtn.Text = chip;
            var isHighlight = _coop.EffectiveSimScale <= 0.01f || _coop.CurrentSpeedVote.UnanimousRequired;
            CT.ApplyButtonTheme(_speedChipBtn, isHighlight, fontSize: 11, padH: 6, padV: 2);
        }

        private void UpdateReconnectGraceBar()
        {
            if (_coop.TryGetActiveReconnectGrace(out var peerId, out var remaining, out var window))
            {
                GraceRemainingSec = remaining;
                GraceWindowSec = MathF.Max(1f, window);
                _graceBox.Visible = true;
                _graceBar.MaxValue = GraceWindowSec;
                _graceBar.Value = remaining;
                _graceLbl.Text = $"P{peerId} RECONNECT GRACE {Mathf.CeilToInt(remaining)}s / {Mathf.RoundToInt(GraceWindowSec)}s";
                _statusDot.Color = CT.AmberWarn;
                _pill.OffsetBottom = PillGraceBottomY;
            }
            else
            {
                GraceRemainingSec = 0f;
                _graceBox.Visible = false;
                _pill.OffsetBottom = PillCompactBottomY;
            }
        }

        private void OnSpeedChipPressed()
        {
            if (_coop == null) return;
            var cur = _coop.EffectiveSimScale;
            var next = cur <= 0.01f ? 1.0f : (cur < 1.5f ? 2.0f : (cur < 3.0f ? 4.0f : 0.0f));
            _coop.CastSpeedVote(1, next);
            UpdateSpeedChip();
        }

        private void SyncVisibility()
        {
            if (_pill == null) return;
            if (_host == null) { _pill.Visible = !GodotNpcDialogueOverlay.AnyFullBleedPanelOpen; return; }
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var fullBleedOpen = GodotNpcDialogueOverlay.AnyFullBleedPanelOpen
                || pt?.IsAnyUiOverlayOpen == true
                || (pt?.CrimsonUi != null && pt.CrimsonUi.ActivePanelIndex >= 0);
            _pill.Visible = _host.IsHudVisible && !_host.IsQaHudHidden && pt?.IsMenuActive != true && !fullBleedOpen;
        }
    }
}
