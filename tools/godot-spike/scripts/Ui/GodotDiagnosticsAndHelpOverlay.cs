// GodotDiagnosticsAndHelpOverlay.cs — Milestone G22 + Lane A23: [F10] Crimson Field Manual
// delegation (CanvasLayer 12 via GodotFieldManualOverlay) and [F11] Live Engine Performance &
// Network Diagnostics Strip (4 Hz, zero idle cost when hidden, CanvasLayer 9, OFF on boot).

using System;
using System.Globalization;
using System.Text;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed record DiagHelpSelfTestResult(bool Ok, int ControlsEntries, bool PerfStripReady)
    {
        public string FormatSmokeLine() =>
            $"[DiagHelp] SelfTest={(Ok ? "PASS" : "FAIL")} ControlsEntries={ControlsEntries} PerfStripReady={PerfStripReady}";
    }

    public sealed class GodotDiagnosticsAndHelpOverlay
    {
        private const float PerfUpdateIntervalSec = 0.25f;

        private readonly StringBuilder _perfSb = new(256);
        private CanvasLayer _layer;
        private PanelContainer _perfStrip;
        private Label _perfLineEngine, _perfLineNet;
        private GodotFieldManualOverlay _fieldManual;
        private ZomberaMain _host;

        private bool _perfOpen, _explicitScreenOverride;
        private float _perfAccum;

        public bool IsControlsOpen => _fieldManual?.IsOpen == true;
        public bool IsPerfOpen => _perfOpen;
        public GodotFieldManualOverlay FieldManual => _fieldManual;

        public void Initialize(Node3D parent, ZomberaMain host)
        {
            _host = host;
            _fieldManual = GodotFieldManualOverlay.Shared ?? new GodotFieldManualOverlay();
            _fieldManual.Initialize(parent, host);

            _layer = new CanvasLayer { Name = "CrimsonDiagHelpLayer", Layer = 9, Visible = false };
            parent?.AddChild(_layer);

            var root = new Control { Name = "DiagHelpRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(root);

            BuildPerfStrip(root);
            SyncVisibility();
        }

        public bool HandleKey(Key key)
        {
            if (key == Key.F10) { ToggleControls(); return true; }
            if (key == Key.F11) { TogglePerf(); return true; }
            if (key == Key.Escape && IsControlsOpen) { SetControlsOpen(false); return true; }
            return false;
        }

        public bool TryHandleUiScreen(string screenKey, Action ensurePlaying, Action closePanels)
        {
            if (screenKey == "controls" || screenKey == "help" || screenKey == "f10" || screenKey == "manual")
            {
                ensurePlaying?.Invoke();
                closePanels?.Invoke();
                _explicitScreenOverride = true;
                _fieldManual?.SetOpen(true, explicitOverride: true);
                return true;
            }
            if (screenKey == "perf_hud" || screenKey == "perf" || screenKey == "f11")
            {
                ensurePlaying?.Invoke();
                _explicitScreenOverride = true;
                SetPerfOpen(true);
                return true;
            }
            if (screenKey == "hud" || screenKey == "close")
                SetControlsOpen(false);
            return false;
        }

        public void ToggleControls() => _fieldManual?.Toggle();
        public void TogglePerf() => SetPerfOpen(!_perfOpen);

        public void SetControlsOpen(bool open, bool explicitOverride = false) =>
            _fieldManual?.SetOpen(open, explicitOverride);

        public void SetPerfOpen(bool open)
        {
            _perfOpen = open;
            if (open) { _perfAccum = 0f; RefreshPerfNow(); }
            SyncVisibility();
        }

        public void Update(float dt, bool qaHudHidden)
        {
            _fieldManual?.SetQaHudHidden(qaHudHidden);
            if (_layer == null) return;
            if (qaHudHidden && !_explicitScreenOverride)
            {
                if (_layer.Visible) _layer.Visible = false;
                return;
            }
            if (!_perfOpen) return;

            _perfAccum += dt;
            if (_perfAccum < PerfUpdateIntervalSec) return;
            _perfAccum = 0f;
            RefreshPerfNow();
        }

        public DiagHelpSelfTestResult RunHeadlessSelfTest()
        {
            var prevCtrl = IsControlsOpen;
            var prevPerf = _perfOpen;
            SetControlsOpen(true, explicitOverride: true);
            SetPerfOpen(true);
            var perfReady = _perfStrip != null && _perfLineEngine != null && !string.IsNullOrWhiteSpace(_perfLineEngine.Text)
                && _perfLineNet != null && !string.IsNullOrWhiteSpace(_perfLineNet.Text);
            var entries = _fieldManual?.EntryCount ?? 0;
            var ok = _fieldManual != null && _fieldManual.IsOpen && entries >= 24 &&
                     _fieldManual.LiveBadgeCount >= 6 && perfReady;
            SetControlsOpen(prevCtrl);
            SetPerfOpen(prevPerf);
            return new DiagHelpSelfTestResult(ok, entries, perfReady);
        }

        private void SyncVisibility()
        {
            if (_perfStrip != null) _perfStrip.Visible = _perfOpen;
            if (_layer != null) _layer.Visible = _perfOpen;
        }

        private void RefreshPerfNow()
        {
            if (_perfLineEngine == null || _perfLineNet == null || _host == null) return;
            var inv = CultureInfo.InvariantCulture;
            var s = _host.GetPerfSnapshot();
            var coop = _host.CoopSession?.GetStatus();
            var paths = _host.AssetPaths;

            _perfSb.Clear();
            _perfSb.Append("FPS ").Append(s.SmoothedFps.ToString("F1", inv))
                .Append("  |  ").Append(s.FrameMs.ToString("F1", inv)).Append(" ms")
                .Append("  |  SIM ").Append(s.SimStepMs.ToString("F2", inv)).Append(" ms")
                .Append("  |  DRAWS ").Append(s.DrawCalls)
                .Append("  |  VRAM ").Append(s.VramMb.ToString("F0", inv)).Append(" MB")
                .Append("  |  BLDGS ").Append(s.Buildings)
                .Append("  |  ZOMBIES ").Append(s.Zombies);
            _perfLineEngine.Text = _perfSb.ToString();

            var fpsCol = s.SmoothedFps >= 58.0 ? CT.HpGood : s.SmoothedFps >= 42.0 ? CT.AmberWarn : CT.CrimsonBright;
            _perfLineEngine.AddThemeColorOverride("font_color", fpsCol);

            var netState = coop == null ? "OFFLINE" : coop.IsHost ? "HOSTING" : coop.IsConnected ? "CONNECTED" : "STANDBY";
            var backend = coop?.Backend ?? "ENet";
            var rtt = coop != null ? coop.RttMs.ToString("F1", inv) : "0.0";
            var mode = paths?.IsStandalone == true ? "Standalone" : "Dev";
            var seed = string.IsNullOrWhiteSpace(s.SeedLabel) ? "seed-1" : s.SeedLabel;

            _perfSb.Clear();
            _perfSb.Append("NET ").Append(netState).Append(" (").Append(backend).Append(" · ").Append(rtt).Append(" ms)")
                .Append("  |  MODE ").Append(mode)
                .Append("  |  SEED ").Append(seed)
                .Append("  |  [F11] HIDE");
            _perfLineNet.Text = _perfSb.ToString();
        }

        private void BuildPerfStrip(Control root)
        {
            _perfStrip = new PanelContainer
            {
                Name = "LivePerfDiagnosticsStrip",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0f, AnchorRight = 0f, AnchorTop = 0f, AnchorBottom = 0f,
                OffsetLeft = 18f, OffsetTop = 50f, OffsetRight = 760f, OffsetBottom = 104f,
                Visible = false
            };
            _perfStrip.AddThemeStyleboxOverride("panel",
                CT.MakeBox(new Color(0.039f, 0.043f, 0.055f, 0.90f), CT.Hairline, 1, 2, 10, 6, leftSlashW: 3));
            root.AddChild(_perfStrip);

            var col = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            col.AddThemeConstantOverride("separation", 3);
            _perfStrip.AddChild(col);

            var topRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            topRow.AddThemeConstantOverride("separation", 8);
            col.AddChild(topRow);

            var tag = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            tag.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.85f, 0.17f, 0.23f, 0.24f), CT.Crimson, 1, 2, 6, 1));
            tag.AddChild(CT.MakeLabel("F11 // DIAG", 10, CT.Bone));
            topRow.AddChild(tag);

            _perfLineEngine = CT.MakeLabel("FPS 60.0 | 16.7 ms | SIM 0.50 ms", 11, CT.HpGood);
            topRow.AddChild(_perfLineEngine);

            _perfLineNet = CT.MakeLabel("NET STANDBY (ENet · 0.0 ms) | MODE Dev", 10, CT.Muted);
            col.AddChild(_perfLineNet);
        }
    }
}
