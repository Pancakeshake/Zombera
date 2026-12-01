// GodotSettingsView.cs — Crimson Containment 6-Tab Settings screen (docs/agents/ui-toolkit-crimson.md §1.4):
// full-bleed MainMenu/main_peace.jpg backdrop + left scrim keeping survivor/campfire open on the right,
// left-anchored smoked-glass frame (66% width), 6 tabs (GENERAL, GRAPHICS, AUDIO, CONTROLS, GAMEPLAY,
// ACCESSIBILITY), interactive controls mapped to GodotSettingsState, and RESET / BACK / APPLY footer.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSettingsView : Control
    {
        private static readonly string[] TabNames =
            { "GENERAL", "GRAPHICS", "AUDIO", "CONTROLS", "GAMEPLAY", "ACCESSIBILITY" };

        private static readonly string[] Resolutions =
            { "1280 × 720 (HD)", "1600 × 900 (Default)", "1920 × 1080 (FHD)", "2560 × 1440 (QHD)" };

        private static readonly (string Key, string Desc)[] Keybinds =
        {
            ("WASD", "Pan Tactical Camera / Move Survivor"),
            ("RMB", "Orbit Camera / Issue Squad Move Order"),
            ("LMB", "Select Survivor / Place Base Piece"),
            ("Space", "Execute Melee Attack / Combat Action"),
            ("F", "Interact / Loot Nearby Container"),
            ("B", "Toggle Base Build Mode & Ghost Preview"),
            ("V", "Toggle RTS Tactical vs. Follow Camera"),
            ("T", "Cycle Time Speed (Pause / 1x / 2x / 4x)"),
            ("F1 – F8", "Open Squad, Inventory, Craft, Map, Missions, Formations, Jobs, Factions"),
            ("Esc", "Close Active Drawer / Open Pause Menu")
        };

        private readonly Button[] _tabButtons = new Button[6];
        private readonly VBoxContainer[] _tabPages = new VBoxContainer[6];

        private string _repoRoot = "";
        private TextureRect _backdrop;
        private bool _artLoaded;
        private GodotSettingsState _draft = new();
        private int _activeTab;
        private bool _suppressCallbacks;
        private Label _tabHeaderTag;

        private CheckButton _chkDebugTelemetry, _chkReducedGlitch, _chkVsync, _chkEdgeScroll;
        private CheckButton _chkPauseOnBlur, _chkAutoCutaway, _chkSquadBarks;
        private CheckButton _chkHighContrastVitals, _chkReducedShake, _chkLargeHudFont;
        private OptionButton _optGfxPreset, _optDisplayMode, _optResolution;
        private HSlider _sldUiScale, _sldMaster, _sldSfx, _sldMusic, _sldCamSens;
        private Label _lblUiScale, _lblMaster, _lblSfx, _lblMusic, _lblCamSens;

        public event Action<GodotSettingsState> SettingsApplied;
        public event Action BackRequested;

        public bool PauseOnFocusLoss => _chkPauseOnBlur?.ButtonPressed ?? true;
        public bool AutoCutawayInteriors => _chkAutoCutaway?.ButtonPressed ?? true;
        public bool SquadTacticalBarks => _chkSquadBarks?.ButtonPressed ?? true;
        public bool HighContrastVitals => _chkHighContrastVitals?.ButtonPressed ?? false;
        public bool ReducedCameraShake => _chkReducedShake?.ButtonPressed ?? false;
        public bool LargeHudFont => _chkLargeHudFont?.ButtonPressed ?? false;

        public void Initialize(string repoRoot, GodotSettingsState initialState)
        {
            Name = "SettingsView";
            SetAnchorsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Stop;

            BuildBackdrop(repoRoot);
            BuildSettingsFrame();
            SelectTab(0);
            RefreshFromState(initialState ?? new GodotSettingsState());
        }

        public void RefreshFromState(GodotSettingsState state)
        {
            _draft = CloneState(state ?? new GodotSettingsState());
            _suppressCallbacks = true;

            _chkDebugTelemetry.ButtonPressed = _draft.ShowDebugTelemetry;
            _chkReducedGlitch.ButtonPressed = _draft.ReducedGlitch;
            _sldUiScale.Value = Math.Clamp(_draft.UiScale, 0.85f, 1.25f);
            _lblUiScale.Text = $"{Mathf.RoundToInt((float)_sldUiScale.Value * 100f)}%";

            _optGfxPreset.Selected = _draft.HighGraphics ? 0 : 1;
            _optDisplayMode.Selected = _draft.Fullscreen ? 1 : 0;
            _chkVsync.ButtonPressed = _draft.Vsync;
            _optResolution.Selected = Math.Clamp(_draft.ResolutionIndex, 0, Resolutions.Length - 1);

            SetPercentSlider(_sldMaster, _lblMaster, _draft.MasterVolume);
            SetPercentSlider(_sldSfx, _lblSfx, _draft.SfxVolume);
            SetPercentSlider(_sldMusic, _lblMusic, _draft.MusicVolume);

            _sldCamSens.Value = Math.Clamp(_draft.CameraSensitivity, 0.4f, 2.2f);
            _lblCamSens.Text = $"{_sldCamSens.Value:F2}x";
            _chkEdgeScroll.ButtonPressed = _draft.EdgeScroll;

            _suppressCallbacks = false;
        }

        public void EnsureArtLoaded()
        {
            if (_artLoaded) return;
            _artLoaded = true;
            if (_backdrop != null) _backdrop.Texture = GodotCrimsonTheme.LoadArt(_repoRoot, "MainMenu/main_peace.jpg");
        }

        private void BuildBackdrop(string repoRoot)
        {
            _repoRoot = repoRoot ?? "";
            var fill = new ColorRect { Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            fill.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(fill);
            _backdrop = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "SettingsBackdrop");
            GodotCrimsonTheme.CreateLeftScrim(this, 0.90f, 0.45f);
        }

        private void BuildSettingsFrame()
        {
            var frame = new PanelContainer
            {
                Name = "SettingsFrame",
                AnchorLeft = 0f, AnchorRight = 0.66f, AnchorTop = 0f, AnchorBottom = 1f,
                OffsetLeft = 52f, OffsetTop = 44f, OffsetRight = 0f, OffsetBottom = -44f
            };
            frame.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 0, 0, leftSlashW: 3));
            AddChild(frame);

            var root = new VBoxContainer();
            root.AddThemeConstantOverride("separation", 0);
            frame.AddChild(root);

            BuildHeaderBar(root);
            root.AddChild(GodotCrimsonTheme.MakeHairline());
            BuildBodySplit(root);
            root.AddChild(GodotCrimsonTheme.MakeHairline());
            BuildFooterBar(root);
        }

        private void BuildHeaderBar(VBoxContainer parent)
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 54) };
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, Colors.Transparent, 0, 0, 22, 12));
            parent.AddChild(bar);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            bar.AddChild(row);
            row.AddChild(GodotCrimsonTheme.MakeLabel("SETTINGS", 24, GodotCrimsonTheme.Bone));
            _tabHeaderTag = GodotCrimsonTheme.MakeLabel("// GENERAL", 13, GodotCrimsonTheme.CrimsonBright);
            _tabHeaderTag.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(_tabHeaderTag);
        }

        private void BuildBodySplit(VBoxContainer parent)
        {
            var split = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            split.AddThemeConstantOverride("separation", 0);
            parent.AddChild(split);

            var railMargin = CreateMargin(14, 16);
            railMargin.CustomMinimumSize = new Vector2(210, 0);
            split.AddChild(railMargin);

            var rail = new VBoxContainer();
            rail.AddThemeConstantOverride("separation", 6);
            railMargin.AddChild(rail);
            for (var i = 0; i < TabNames.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeNavButton(TabNames[i], i == 0, null, 13);
                btn.Pressed += () => SelectTab(idx);
                rail.AddChild(btn);
                _tabButtons[i] = btn;
            }

            split.AddChild(GodotCrimsonTheme.MakeHairline(vertical: true));

            var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            split.AddChild(scroll);

            var contentMargin = CreateMargin(24, 18);
            contentMargin.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(contentMargin);

            var pagesHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            contentMargin.AddChild(pagesHost);

            _tabPages[0] = BuildGeneralPage(pagesHost);
            _tabPages[1] = BuildGraphicsPage(pagesHost);
            _tabPages[2] = BuildAudioPage(pagesHost);
            _tabPages[3] = BuildControlsPage(pagesHost);
            _tabPages[4] = BuildGameplayPage(pagesHost);
            _tabPages[5] = BuildAccessibilityPage(pagesHost);
        }

        private VBoxContainer BuildGeneralPage(VBoxContainer host)
        {
            var p = CreatePage(host, "GENERAL SYSTEM OPTIONS");
            _chkDebugTelemetry = AddToggleRow(p, "Debug Telemetry Overlay", "Show live FPS, draw calls, VRAM & sim step metrics", false, v => _draft.ShowDebugTelemetry = v);
            _chkReducedGlitch = AddToggleRow(p, "Reduced Menu Glitch", "Disable Peace <-> Nightmare flash transitions on Main Menu", false, v => _draft.ReducedGlitch = v);
            (_sldUiScale, _lblUiScale) = AddSliderRow(p, "UI Scale", "Scale interface typography and container framing", 0.85, 1.25, 0.05, 1.0,
                v => { _draft.UiScale = (float)v; return $"{Mathf.RoundToInt((float)v * 100f)}%"; });
            return p;
        }

        private VBoxContainer BuildGraphicsPage(VBoxContainer host)
        {
            var p = CreatePage(host, "FORWARD+ RENDERING & DISPLAY");
            _optGfxPreset = AddOptionRow(p, "Forward+ Quality Preset", "Lighting, volumetric fog, SSAO & 4-cascade shadows",
                new[] { "High (SSAO+VolFog+CSM4)", "Performance" }, idx => _draft.HighGraphics = idx == 0);
            _optDisplayMode = AddOptionRow(p, "Display Mode", "Switch between bordered window and exclusive fullscreen",
                new[] { "Windowed", "Fullscreen" }, idx => _draft.Fullscreen = idx == 1);
            _chkVsync = AddToggleRow(p, "Vertical Sync (VSync)", "Synchronize frame presentation with display refresh rate", true, v => _draft.Vsync = v);
            _optResolution = AddOptionRow(p, "Window Resolution", "Target viewport dimensions in windowed mode",
                Resolutions, idx => _draft.ResolutionIndex = idx);
            return p;
        }

        private VBoxContainer BuildAudioPage(VBoxContainer host)
        {
            var p = CreatePage(host, "AUDIO MIXER");
            (_sldMaster, _lblMaster) = AddSliderRow(p, "Master Volume", "Global output attenuation across all buses", 0.0, 1.0, 0.01, 0.85,
                v => { _draft.MasterVolume = (float)v; return $"{Mathf.RoundToInt((float)v * 100f)}%"; });
            (_sldSfx, _lblSfx) = AddSliderRow(p, "SFX Volume", "Gunfire, melee impacts, vehicles & ambient rain", 0.0, 1.0, 0.01, 0.80,
                v => { _draft.SfxVolume = (float)v; return $"{Mathf.RoundToInt((float)v * 100f)}%"; });
            (_sldMusic, _lblMusic) = AddSliderRow(p, "Music Volume", "Adaptive atmospheric tension & safehouse score", 0.0, 1.0, 0.01, 0.65,
                v => { _draft.MusicVolume = (float)v; return $"{Mathf.RoundToInt((float)v * 100f)}%"; });
            return p;
        }

        private VBoxContainer BuildControlsPage(VBoxContainer host)
        {
            var p = CreatePage(host, "CAMERA & INPUT BINDINGS");
            (_sldCamSens, _lblCamSens) = AddSliderRow(p, "Camera Orbit / Pan Sensitivity", "Multiplier for mouse orbit and WASD tactical panning", 0.4, 2.2, 0.05, 1.0,
                v => { _draft.CameraSensitivity = (float)v; return $"{v:F2}x"; });
            _chkEdgeScroll = AddToggleRow(p, "Viewport Edge Scroll", "Pan RTS camera when cursor reaches viewport borders", true, v => _draft.EdgeScroll = v);

            p.AddChild(GodotCrimsonTheme.MakeHairline());
            p.AddChild(GodotCrimsonTheme.MakeLabel("KEYBIND REFERENCE", 12, GodotCrimsonTheme.CrimsonBright));
            var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 18);
            grid.AddThemeConstantOverride("v_separation", 6);
            p.AddChild(grid);

            for (var i = 0; i < Keybinds.Length; i++)
            {
                var kLbl = GodotCrimsonTheme.MakeLabel(Keybinds[i].Key, 12, GodotCrimsonTheme.Bone);
                kLbl.CustomMinimumSize = new Vector2(110, 0);
                grid.AddChild(kLbl);
                var dLbl = GodotCrimsonTheme.MakeLabel(Keybinds[i].Desc, 12, GodotCrimsonTheme.Muted);
                dLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                grid.AddChild(dLbl);
            }
            return p;
        }

        private VBoxContainer BuildGameplayPage(VBoxContainer host)
        {
            var p = CreatePage(host, "SANDBOX & TACTICAL PREFERENCES");
            _chkPauseOnBlur = AddToggleRow(p, "Pause on Focus Loss", "Automatically pause simulation when window loses focus", true, null);
            _chkAutoCutaway = AddToggleRow(p, "Auto-Cutaway Interiors", "Slice building roofs automatically when entering indoor sectors", true, null);
            _chkSquadBarks = AddToggleRow(p, "Squad Tactical Bark Subtitles", "Display compact callout subtitles for flanks and contacts", true, null);
            return p;
        }

        private VBoxContainer BuildAccessibilityPage(VBoxContainer host)
        {
            var p = CreatePage(host, "READABILITY & COMFORT");
            _chkHighContrastVitals = AddToggleRow(p, "High-Contrast Vitals", "Boost contrast on health, stamina, hunger & thirst bars", false, null);
            _chkReducedShake = AddToggleRow(p, "Reduced Camera Shake", "Dampen impulse camera shake during explosions and heavy hits", false, null);
            _chkLargeHudFont = AddToggleRow(p, "Large HUD Font", "Increase gameplay HUD label legibility across wide monitors", false, null);
            return p;
        }

        private void BuildFooterBar(VBoxContainer parent)
        {
            var bar = new PanelContainer();
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, Colors.Transparent, 0, 0, 20, 12));
            parent.AddChild(bar);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            bar.AddChild(row);

            var resetBtn = GodotCrimsonTheme.MakeCompactButton("RESET TO DEFAULTS", false, 12, 36);
            resetBtn.Pressed += ResetDefaults;
            row.AddChild(resetBtn);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

            var backBtn = GodotCrimsonTheme.MakeCompactButton("BACK", false, 13, 36);
            backBtn.Pressed += () => BackRequested?.Invoke();
            row.AddChild(backBtn);

            var applyBtn = GodotCrimsonTheme.MakeCompactButton("APPLY", true, 13, 36);
            applyBtn.Pressed += () => SettingsApplied?.Invoke(CloneState(_draft));
            row.AddChild(applyBtn);
        }

        private void SelectTab(int index)
        {
            _activeTab = Math.Clamp(index, 0, TabNames.Length - 1);
            if (_tabHeaderTag != null) _tabHeaderTag.Text = $"// {TabNames[_activeTab]}";
            for (var i = 0; i < TabNames.Length; i++)
            {
                if (_tabPages[i] != null) _tabPages[i].Visible = i == _activeTab;
                if (_tabButtons[i] != null) GodotCrimsonTheme.ApplyButtonTheme(_tabButtons[i], i == _activeTab, 13);
            }
        }

        private void ResetDefaults()
        {
            RefreshFromState(new GodotSettingsState());
            _chkPauseOnBlur.ButtonPressed = true;
            _chkAutoCutaway.ButtonPressed = true;
            _chkSquadBarks.ButtonPressed = true;
            _chkHighContrastVitals.ButtonPressed = false;
            _chkReducedShake.ButtonPressed = false;
            _chkLargeHudFont.ButtonPressed = false;
        }

        private static VBoxContainer CreatePage(VBoxContainer host, string heading)
        {
            var p = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
            p.AddThemeConstantOverride("separation", 10);
            p.AddChild(GodotCrimsonTheme.MakeLabel(heading, 13, GodotCrimsonTheme.CrimsonBright));
            p.AddChild(GodotCrimsonTheme.MakeHairline());
            host.AddChild(p);
            return p;
        }

        private CheckButton AddToggleRow(VBoxContainer page, string title, string desc, bool initial, Action<bool> onChanged)
        {
            var row = CreateRowHeader(page, title, desc);
            var chk = new CheckButton { ButtonPressed = initial, FocusMode = FocusModeEnum.None };
            chk.Toggled += v => { if (!_suppressCallbacks) onChanged?.Invoke(v); };
            row.AddChild(chk);
            return chk;
        }

        private (HSlider, Label) AddSliderRow(
            VBoxContainer page, string title, string desc, double min, double max, double step, double initial, Func<double, string> onChanged)
        {
            var row = CreateRowHeader(page, title, desc);
            var valLbl = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.Bone, HorizontalAlignment.Right);
            valLbl.CustomMinimumSize = new Vector2(54, 0);
            var sld = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = initial, CustomMinimumSize = new Vector2(180, 22), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            sld.ValueChanged += v => { if (!_suppressCallbacks) valLbl.Text = onChanged != null ? onChanged(v) : $"{v:F2}"; };
            row.AddChild(sld);
            row.AddChild(valLbl);
            return (sld, valLbl);
        }

        private OptionButton AddOptionRow(VBoxContainer page, string title, string desc, string[] items, Action<int> onChanged)
        {
            var row = CreateRowHeader(page, title, desc);
            var opt = new OptionButton { CustomMinimumSize = new Vector2(220, 32), FocusMode = FocusModeEnum.None };
            opt.AddThemeStyleboxOverride("normal", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 4));
            opt.AddThemeColorOverride("font_color", GodotCrimsonTheme.Bone);
            opt.AddThemeFontSizeOverride("font_size", 12);
            for (var i = 0; i < items.Length; i++) opt.AddItem(items[i], i);
            opt.ItemSelected += idx => { if (!_suppressCallbacks) onChanged?.Invoke((int)idx); };
            row.AddChild(opt);
            return opt;
        }

        private static HBoxContainer CreateRowHeader(VBoxContainer page, string title, string desc)
        {
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, GodotCrimsonTheme.HairlineSoft, 1, 2, 14, 10));
            page.AddChild(card);

            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 12);
            card.AddChild(row);

            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 2);
            col.AddChild(GodotCrimsonTheme.MakeLabel(title, 13, GodotCrimsonTheme.Bone));
            col.AddChild(GodotCrimsonTheme.MakeLabel(desc, 11, GodotCrimsonTheme.Muted));
            row.AddChild(col);
            return row;
        }

        private static MarginContainer CreateMargin(int h, int v)
        {
            var m = new MarginContainer();
            m.AddThemeConstantOverride("margin_left", h); m.AddThemeConstantOverride("margin_right", h);
            m.AddThemeConstantOverride("margin_top", v); m.AddThemeConstantOverride("margin_bottom", v);
            return m;
        }

        private static void SetPercentSlider(HSlider slider, Label lbl, float val)
        {
            var c = Math.Clamp(val, 0f, 1f);
            slider.Value = c;
            lbl.Text = $"{Mathf.RoundToInt(c * 100f)}%";
        }

        private static GodotSettingsState CloneState(GodotSettingsState s) => new()
        {
            HighGraphics = s.HighGraphics, Vsync = s.Vsync, Fullscreen = s.Fullscreen,
            ResolutionIndex = s.ResolutionIndex, MasterVolume = s.MasterVolume, SfxVolume = s.SfxVolume,
            MusicVolume = s.MusicVolume, CameraSensitivity = s.CameraSensitivity, EdgeScroll = s.EdgeScroll,
            ShowDebugTelemetry = s.ShowDebugTelemetry, ReducedGlitch = s.ReducedGlitch, UiScale = s.UiScale
        };
    }
}
