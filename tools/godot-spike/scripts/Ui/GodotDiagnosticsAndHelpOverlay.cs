// GodotDiagnosticsAndHelpOverlay.cs — Milestone G22: [F10] Crimson Tactical Keybind
// Quick-Reference Modal (3-column) and [F11] Live Engine Performance & Network Diagnostics
// Strip (4 Hz, zero idle cost when hidden). Mounted on CanvasLayer 9, OFF by default on boot.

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

        private static readonly (string Title, (string Key, string Desc)[] Entries)[] ControlColumns =
        {
            ("COMBAT & SQUAD", new[]
            {
                ("LMB / RMB", "Attack / Fire · RTS Squad Move Order"),
                ("1 – 4", "Select Squad Member & Hotbar Slot"),
                ("SPACE", "Tactical Pause / Resume (|| / 1x)"),
                ("Q / G", "Melee Block · Evasive Dodge Roll"),
                ("R / H", "Reload Weapon · Apply Bandage Heal"),
                ("U", "Cycle Squad Formation & Combat Stance")
            }),
            ("WORLD & BASE", new[]
            {
                ("B", "Base Build Mode (Tab Cycle, R Rotate)"),
                ("T", "Trade Panel · Terrain Sculpt / Trench"),
                ("F", "Claim Supply Drop / Loot Container"),
                ("E / M", "Enter Vehicle · Mount / Dismount Horse"),
                ("L / K", "Vehicle Headlights · Field Repair"),
                ("V", "Toggle Follow-Player / Tactical RTS Cam")
            }),
            ("PANELS & MULTIPLAYER", new[]
            {
                ("F1 – F8", "Squad, Inv, Craft, Map, Ops, Form, Jobs, Factions"),
                ("F9", "Co-op Lobby (Steamworks SDR / ENet LAN)"),
                ("N", "Toggle Tactical Minimap & Compass"),
                ("J", "Toggle Emergency Radio Feed (CH 104.7)"),
                ("F10", "Toggle Tactical Controls Quick-Reference"),
                ("F11 / ESC", "Live Perf/Net Strip · Pause & Save Menu")
            })
        };

        private readonly StringBuilder _perfSb = new(256);
        private CanvasLayer _layer;
        private Control _controlsModal;
        private PanelContainer _perfStrip;
        private Label _perfLineEngine, _perfLineNet;
        private ZomberaMain _host;

        private bool _controlsOpen, _perfOpen, _explicitScreenOverride;
        private int _controlsEntryCount;
        private float _perfAccum;

        public bool IsControlsOpen => _controlsOpen;
        public bool IsPerfOpen => _perfOpen;

        public void Initialize(Node3D parent, ZomberaMain host)
        {
            _host = host;
            _layer = new CanvasLayer { Name = "CrimsonDiagHelpLayer", Layer = 9, Visible = false };
            parent?.AddChild(_layer);

            var root = new Control { Name = "DiagHelpRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(root);

            BuildControlsModal(root);
            BuildPerfStrip(root);
            SyncVisibility();
        }

        public bool HandleKey(Key key)
        {
            if (key == Key.F10) { ToggleControls(); return true; }
            if (key == Key.F11) { TogglePerf(); return true; }
            if (key == Key.Escape && _controlsOpen) { SetControlsOpen(false); return true; }
            return false;
        }

        public bool TryHandleUiScreen(string screenKey, Action ensurePlaying, Action closePanels)
        {
            if (screenKey == "controls" || screenKey == "help" || screenKey == "f10")
            {
                ensurePlaying?.Invoke();
                closePanels?.Invoke();
                _explicitScreenOverride = true;
                SetControlsOpen(true);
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

        public void ToggleControls() => SetControlsOpen(!_controlsOpen);
        public void TogglePerf() => SetPerfOpen(!_perfOpen);

        public void SetControlsOpen(bool open)
        {
            _controlsOpen = open;
            SyncVisibility();
        }

        public void SetPerfOpen(bool open)
        {
            _perfOpen = open;
            if (open) { _perfAccum = 0f; RefreshPerfNow(); }
            SyncVisibility();
        }

        public void Update(float dt, bool qaHudHidden)
        {
            if (_layer == null) return;
            if (qaHudHidden && !_explicitScreenOverride)
            {
                if (_layer.Visible) _layer.Visible = false;
                return;
            }
            if (!_controlsOpen && !_perfOpen) return;
            if (!_perfOpen) return;

            _perfAccum += dt;
            if (_perfAccum < PerfUpdateIntervalSec) return;
            _perfAccum = 0f;
            RefreshPerfNow();
        }

        public DiagHelpSelfTestResult RunHeadlessSelfTest()
        {
            var prevCtrl = _controlsOpen;
            var prevPerf = _perfOpen;
            SetControlsOpen(true);
            SetPerfOpen(true);
            var perfReady = _perfStrip != null && _perfLineEngine != null && !string.IsNullOrWhiteSpace(_perfLineEngine.Text)
                && _perfLineNet != null && !string.IsNullOrWhiteSpace(_perfLineNet.Text);
            var ok = _controlsModal != null && _controlsEntryCount >= 18 && perfReady;
            SetControlsOpen(prevCtrl);
            SetPerfOpen(prevPerf);
            return new DiagHelpSelfTestResult(ok, _controlsEntryCount, perfReady);
        }

        private void SyncVisibility()
        {
            if (_controlsModal != null) _controlsModal.Visible = _controlsOpen;
            if (_perfStrip != null) _perfStrip.Visible = _perfOpen;
            if (_layer != null) _layer.Visible = _controlsOpen || _perfOpen;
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

        private void BuildControlsModal(Control root)
        {
            var backdrop = new ColorRect
            {
                Name = "ControlsQuickRefBackdrop",
                Color = new Color(0.02f, 0.02f, 0.03f, 0.62f),
                MouseFilter = Control.MouseFilterEnum.Stop,
                Visible = false
            };
            backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            root.AddChild(backdrop);
            _controlsModal = backdrop;

            var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            backdrop.AddChild(center);

            var card = new PanelContainer { CustomMinimumSize = new Vector2(1240f, 520f) };
            card.AddThemeStyleboxOverride("panel",
                CT.MakeBox(new Color(0.043f, 0.047f, 0.059f, 0.96f), CT.Crimson, 1, 2, 18, 16, leftSlashW: 4));
            center.AddChild(card);

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 12);
            card.AddChild(vbox);

            BuildControlsHeader(vbox);

            var colsRow = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            colsRow.AddThemeConstantOverride("separation", 12);
            vbox.AddChild(colsRow);

            _controlsEntryCount = 0;
            for (var c = 0; c < ControlColumns.Length; c++)
                colsRow.AddChild(BuildControlColumn(ControlColumns[c].Title, ControlColumns[c].Entries));

            var foot = CT.MakeLabel("GODOT 4.7.2 FORWARD+ D3D12  ·  JOLT PHYSICS  ·  TIER-1 ZOMBERA.SIM  ·  PRESS [F10] OR [ESC] TO CLOSE", 10, CT.Muted);
            foot.HorizontalAlignment = HorizontalAlignment.Center;
            vbox.AddChild(foot);
        }

        private void BuildControlsHeader(VBoxContainer parent)
        {
            var hdr = new HBoxContainer();
            hdr.AddThemeConstantOverride("separation", 10);
            parent.AddChild(hdr);

            var titleCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            titleCol.AddThemeConstantOverride("separation", 2);
            titleCol.AddChild(CT.MakeLabel("F10 // TACTICAL KEYBIND & CONTROLS QUICK-REFERENCE", 16, CT.Bone));
            titleCol.AddChild(CT.MakeLabel("Complete Zombera combat, RTS squad, base-building, landscaping, vehicle & multiplayer bindings", 11, CT.Muted));
            hdr.AddChild(titleCol);

            var closeBtn = CT.MakeCompactButton("CLOSE [F10 / ESC]", true, 11, 30);
            closeBtn.Pressed += () => SetControlsOpen(false);
            hdr.AddChild(closeBtn);
        }

        private PanelContainer BuildControlColumn(string title, (string Key, string Desc)[] entries)
        {
            var box = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            box.AddThemeStyleboxOverride("panel",
                CT.MakeBox(new Color(0.067f, 0.067f, 0.082f, 0.94f), CT.Hairline, 1, 2, 12, 10));

            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation", 8);
            box.AddChild(col);

            var hdrLbl = CT.MakeLabel(title, 12, CT.CrimsonBright);
            col.AddChild(hdrLbl);
            col.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = CT.Hairline });

            for (var i = 0; i < entries.Length; i++)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 10);
                col.AddChild(row);

                var cap = new PanelContainer { CustomMinimumSize = new Vector2(88f, 26f) };
                cap.AddThemeStyleboxOverride("panel",
                    CT.MakeBox(new Color(0.11f, 0.11f, 0.14f, 0.96f), CT.Crimson, 1, 2, 6, 3));
                var capLbl = CT.MakeLabel(entries[i].Key, 10, CT.Bone);
                capLbl.HorizontalAlignment = HorizontalAlignment.Center;
                cap.AddChild(capLbl);
                row.AddChild(cap);

                var desc = CT.MakeLabel(entries[i].Desc, 11, new Color(0.86f, 0.85f, 0.82f, 0.96f));
                desc.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                desc.VerticalAlignment = VerticalAlignment.Center;
                desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                row.AddChild(desc);
                _controlsEntryCount++;
            }
            return box;
        }
    }
}
