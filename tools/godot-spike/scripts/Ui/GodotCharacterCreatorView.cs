// GodotCharacterCreatorView.cs — Step 03 / SURVIVORS (Var B Dual-Dossier Live, Style 05).
// 3-column layout: Left Appearance/Outfit/9 DNA sliders, Center 3D SubViewport UMA turntable +
// Household portrait dock, Right Editable Name/Attributes/Skills with RimWorld passion badges.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.AtlasUiParity;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterCreatorView : Control
    {
        private static readonly string[] DnaNames = { "Height", "Build", "Shoulders", "Torso", "Arms", "Legs", "Jaw", "Head", "Posture" };
        private static readonly string[] AttrNames = { "STR", "AGI", "END", "INT", "PER", "WIL" };
        private static readonly string[] JacketNames = { "Field Parka", "Tactical Vest", "Flannel Overcoat", "Biker Leather" };
        private static readonly string[] PantsNames = { "Cargo BDU", "Work Denim", "Tactical Ripstop" };
        private static readonly Color[] JacketColors = { new(0.24f, 0.30f, 0.25f), new(0.20f, 0.22f, 0.26f), new(0.46f, 0.18f, 0.18f), new(0.32f, 0.26f, 0.20f) };
        private static readonly Color[] HairColors = { new(0.12f, 0.10f, 0.09f), new(0.32f, 0.20f, 0.12f), new(0.68f, 0.56f, 0.34f), new(0.52f, 0.22f, 0.14f), new(0.56f, 0.58f, 0.62f) };
        private static readonly string[] ExtraNames = { "Jordan Vance", "Tessa Lind", "Devon Park", "Nora Reyes" };

        public event Action BackSeedRequested;
        public event Action<GodotNewWorldConfig> DeployWorldRequested;

        private readonly HSlider[] _dnaSliders = new HSlider[9];
        private readonly ProgressBar[] _attrBars = new ProgressBar[6];
        private readonly Label[] _attrVals = new Label[6];
        private readonly Label[] _skillLevels = new Label[15];
        private readonly Label[] _skillPassions = new Label[15];
        private readonly List<StandardMaterial3D> _previewMats = new(8);
        private StandardMaterial3D _hairMatte;
        private readonly Random _rng = new();

        private string _repoRoot = "";
        private ZomberaAssetPaths _paths;
        private GodotNewWorldConfig _config;
        private int _selectedMember;
        private bool _suppressSignals, _loadedIsFemale, _draggingOrbit, _previewLoaded;
        private float _orbitYaw = 0.14f, _breathPhase;
        private Button _maleBtn, _femaleBtn, _jacketCycleBtn, _pantsCycleBtn, _focusToggleBtn;
        private LineEdit _nameEdit;
        private Label _roleBadge;
        private HBoxContainer _rosterRow;
        private Node3D _turntablePivot, _previewActor;
        private Camera3D _studioCam;
        private string _cameraFocus = "full";
        private Skeleton3D _previewSkeleton;
        private readonly GodotGarmentLibrary _garments = new();

        public void Initialize(string repoRoot, ZomberaAssetPaths paths, GodotNewWorldConfig config)
        {
            _repoRoot = repoRoot ?? ""; _paths = paths; _config = config ?? new GodotNewWorldConfig();
            Name = "GodotCharacterCreatorView";
            SetAnchorsPreset(LayoutPreset.FullRect);
            var bg = new ColorRect { Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            bg.SetAnchorsPreset(LayoutPreset.FullRect); AddChild(bg);

            var root = new VBoxContainer();
            root.SetAnchorsPreset(LayoutPreset.FullRect); root.AddThemeConstantOverride("separation", 0);
            AddChild(root);
            root.AddChild(BuildStepperBar());
            root.AddChild(BuildThreeColumns());
            root.AddChild(BuildFooterBar());
            SyncFromConfig(_config);
        }

        public void EnsurePreviewLoaded()
        {
            if (_previewLoaded) return;
            _previewLoaded = true;
            _garments.Initialize(_paths);
            RebuildRosterDock();
            LoadSelectedMemberIntoUi(true);
        }

        public void SyncFromConfig(GodotNewWorldConfig config)
        {
            if (config != null) _config = config;
            if (_config.Household.Count == 0) _config.Household.Add(new GodotSurvivorDraft());
            _selectedMember = Math.Clamp(_selectedMember, 0, _config.Household.Count - 1);
            RebuildRosterDock();
            LoadSelectedMemberIntoUi(_previewLoaded);
        }

        public float PreviewYawDeg => Mathf.RadToDeg(_orbitYaw);
        public string CameraFocus => _cameraFocus;
        public bool IsFaceFocus => _cameraFocus == "face";

        public void SetPreviewYawDeg(float deg)
        {
            _orbitYaw = Mathf.DegToRad(deg);
            if (_turntablePivot != null) _turntablePivot.Rotation = new Vector3(0f, _orbitYaw, 0f);
        }

        public void RotatePreviewByDeg(float deltaDeg) => SetPreviewYawDeg(PreviewYawDeg + deltaDeg);

        public string SetCameraFocus(string mode)
        {
            _cameraFocus = GodotCharacterCreatorBridge.NormalizeCameraFocus(mode);
            if (_focusToggleBtn != null) _focusToggleBtn.Text = IsFaceFocus ? "FULL BODY" : "FACE CLOSE-UP";
            ApplyStudioCameraTransform();
            return _cameraFocus;
        }

        private void ApplyStudioCameraTransform()
        {
            if (_studioCam == null) return;
            if (IsFaceFocus)
            {
                var hScale = CurrentDraft?.BodyDna is { Length: > 0 } dna ? 0.90f + dna[0] * 0.22f : 1.01f;
                var targetY = (_loadedIsFemale ? 1.50f : 1.59f) + (hScale - 1.01f) * 1.48f;
                var eye = new Vector3(0.06f, targetY + 0.03f, 1.06f);
                _studioCam.Fov = 32f; _studioCam.Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, targetY, 0f) - eye).Normalized(), Vector3.Up), eye);
                return;
            }
            var fullEye = new Vector3(0f, 1.08f, 3.48f);
            _studioCam.Fov = 35f; _studioCam.Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 0.98f, 0f) - fullEye).Normalized(), Vector3.Up), fullEye);
        }

        public void TickTurntable(float dt)
        {
            if (_turntablePivot == null || dt <= 0f) return;
            _breathPhase = (_breathPhase + dt * 1.9f) % Mathf.Tau;
            _turntablePivot.Rotation = new Vector3(0f, _orbitYaw, 0f);
            if (_previewActor == null) return;
            var pos = _previewActor.Position; pos.Y = 0.08f + MathF.Sin(_breathPhase) * 0.008f; _previewActor.Position = pos;
            GodotLiveCharacterStudio.SyncHeadSpaceOnSkinMaterials(_previewActor, _previewSkeleton, _loadedIsFemale);
        }

        private GodotSurvivorDraft CurrentDraft => _config.Household[Math.Clamp(_selectedMember, 0, _config.Household.Count - 1)];

        private static Control BuildStepperBar()
        {
            var bar = MakePanel(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 0, 24, 10, 1, new Vector2(0, 48));
            var row = MakeRow(18);
            row.AddChild(GodotCrimsonTheme.MakeLabel("NEW WORLD //", 12, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("01  START SCENARIO", false)); row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("02  WORLD SEED", false)); row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("03  SURVIVORS", true)); bar.AddChild(row); return bar;
        }

        private static Control MakeStepBadge(string text, bool active)
        {
            var pill = MakePanel(active ? GodotCrimsonTheme.CrimsonFill : GodotCrimsonTheme.PanelCard, active ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.HairlineSoft, 2, 12, 4, active ? 3 : 1);
            pill.AddChild(GodotCrimsonTheme.MakeLabel(text, 12, active ? Colors.White : GodotCrimsonTheme.Muted)); return pill;
        }

        private Control BuildThreeColumns()
        {
            var margin = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            margin.AddThemeConstantOverride("margin_left", 14); margin.AddThemeConstantOverride("margin_right", 14);
            margin.AddThemeConstantOverride("margin_top", 10); margin.AddThemeConstantOverride("margin_bottom", 10);
            var row = MakeRow(12); row.SizeFlagsVertical = SizeFlags.ExpandFill;
            row.AddChild(BuildLeftAppearanceColumn()); row.AddChild(BuildCenterTurntableColumn()); row.AddChild(BuildRightDossierColumn());
            margin.AddChild(row); return margin;
        }

        private Control BuildLeftAppearanceColumn()
        {
            var col = CreateGlassScrollColumn(330, out var panel);
            col.AddChild(GodotCrimsonTheme.MakeLabel("APPEARANCE & DNA", 12, GodotCrimsonTheme.CrimsonBright));

            var gRow = MakeRow(6);
            _maleBtn = GodotCrimsonTheme.MakeCompactButton("MALE", true, 12, 29); _maleBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _maleBtn.Pressed += () => { CurrentDraft.IsFemale = false; LoadSelectedMemberIntoUi(true); };
            _femaleBtn = GodotCrimsonTheme.MakeCompactButton("FEMALE", false, 12, 29); _femaleBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _femaleBtn.Pressed += () => { CurrentDraft.IsFemale = true; LoadSelectedMemberIntoUi(true); };
            gRow.AddChild(_maleBtn); gRow.AddChild(_femaleBtn); col.AddChild(gRow);

            _jacketCycleBtn = GodotCrimsonTheme.MakeCompactButton("JACKET: Field Parka", false, 11, 27);
            _jacketCycleBtn.Pressed += () => { CurrentDraft.JacketIdx = (CurrentDraft.JacketIdx + 1) % JacketNames.Length; RebuildPreviewGarments(); ApplyAppearanceToPreview(); };
            _pantsCycleBtn = GodotCrimsonTheme.MakeCompactButton("PANTS: Cargo BDU", false, 11, 27);
            _pantsCycleBtn.Pressed += () => { CurrentDraft.PantsIdx = (CurrentDraft.PantsIdx + 1) % PantsNames.Length; RebuildPreviewGarments(); ApplyAppearanceToPreview(); };
            col.AddChild(_jacketCycleBtn); col.AddChild(_pantsCycleBtn);

            col.AddChild(BuildColorWheelSection("HAIR COLOR", HairColors,
                i => { CurrentDraft.HairTintIdx = i; CurrentDraft.HairColorHex = ""; ApplyAppearanceToPreview(); },
                c => { CurrentDraft.HairColorHex = "#" + c.ToHtml(false); ApplyAppearanceToPreview(); }));
            col.AddChild(BuildColorWheelSection("JACKET COLOR", JacketColors,
                i => { CurrentDraft.JacketIdx = i; CurrentDraft.JacketColorHex = ""; RebuildPreviewGarments(); ApplyAppearanceToPreview(); },
                c => { CurrentDraft.JacketColorHex = "#" + c.ToHtml(false); ApplyAppearanceToPreview(); }));
            col.AddChild(GodotCrimsonTheme.MakeLabel("SKIN TONE", 10, GodotCrimsonTheme.Muted));
            col.AddChild(BuildSwatchRow(SkinColors, i => { CurrentDraft.SkinTintIdx = i; ApplySkinTone(); }));
            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("BODY DNA MORPHS", 10, GodotCrimsonTheme.Muted));

            for (var i = 0; i < DnaNames.Length; i++)
            {
                var idx = i;
                var line = MakeRow(6);
                var lbl = GodotCrimsonTheme.MakeLabel(DnaNames[i], 11, GodotCrimsonTheme.Bone); lbl.CustomMinimumSize = new Vector2(74, 0);
                var sl = new HSlider { MinValue = 0.0, MaxValue = 1.0, Step = 0.02, Value = 0.5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
                sl.ValueChanged += v => { if (_suppressSignals) return; CurrentDraft.BodyDna[idx] = (float)v; ApplyAppearanceToPreview(); };
                _dnaSliders[i] = sl; line.AddChild(lbl); line.AddChild(sl); col.AddChild(line);
            }
            return panel;
        }

        private static Control BuildSwatchRow(Color[] colors, Action<int> onPick)
        {
            var row = MakeRow(6);
            for (var i = 0; i < colors.Length; i++)
            {
                var idx = i; var btn = new Button { CustomMinimumSize = new Vector2(26, 22), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
                btn.AddThemeStyleboxOverride("normal", GodotCrimsonTheme.MakeBox(colors[i], GodotCrimsonTheme.Hairline, 1, 2, 2, 2));
                btn.AddThemeStyleboxOverride("hover", GodotCrimsonTheme.MakeBox(colors[i], GodotCrimsonTheme.CrimsonBright, 2, 2, 2, 2));
                btn.Pressed += () => onPick(idx); row.AddChild(btn);
            }
            return row;
        }

        private Control BuildCenterTurntableColumn()
        {
            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            vbox.AddThemeConstantOverride("separation", 8);
            var stageFrame = MakePanel(GodotCrimsonTheme.Obsidian, GodotCrimsonTheme.Hairline, 2, 0, 0, 1);
            stageFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill; stageFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
            var vpContainer = new SubViewportContainer { Stretch = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Drag };
            vpContainer.GuiInput += OnTurntableInput;
            var vp = new SubViewport { OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible };
            BuildStudioScene(vp); vpContainer.AddChild(vp); stageFrame.AddChild(vpContainer);
            vbox.AddChild(stageFrame); vbox.AddChild(BuildViewHintRow()); vbox.AddChild(BuildHouseholdDock());
            return vbox;
        }

        private void BuildStudioScene(SubViewport vp)
        {
            var root = new Node3D { Name = "CreatorStudioRoot" }; vp.AddChild(root);
            root.AddChild(new WorldEnvironment { Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.048f, 0.050f, 0.064f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.42f, 0.44f, 0.50f),
                AmbientLightEnergy = 0.40f, TonemapMode = Godot.Environment.ToneMapper.Aces
            }});
            // Soft 3/4 portrait rig: warm key + balanced cool fill + warm crimson rim for crisp full-body & close-up relief.
            AddStudioDirLight(root, "StudioKeyLight", new Color(1f, 0.94f, 0.86f), 1.12f, new Vector3(2.15f, 2.25f, 2.55f), new Vector3(0f, 1.52f, 0f));
            AddStudioDirLight(root, "StudioFillLight", new Color(0.74f, 0.84f, 0.98f), 0.48f, new Vector3(-2.35f, 1.65f, 1.85f), new Vector3(0f, 1.45f, 0f));
            var rimPos = new Vector3(-1.75f, 2.10f, -2.20f);
            root.AddChild(new SpotLight3D { Name = "StudioRimLight", LightColor = new Color(0.95f, 0.34f, 0.38f), LightEnergy = 2.15f, SpotRange = 10f, SpotAngle = 44f,
                Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.45f, 0f) - rimPos).Normalized(), Vector3.Up), rimPos) });
            root.AddChild(new MeshInstance3D { Name = "StudioPedestal", Position = new Vector3(0f, 0.01f, 0f),
                Mesh = new CylinderMesh { TopRadius = 0.78f, BottomRadius = 0.86f, Height = 0.14f, RadialSegments = 40 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.11f, 0.12f, 0.15f), Roughness = 0.52f, Metallic = 0.32f } });
            _studioCam = new Camera3D { Name = "CreatorStudioCamera", Fov = 35f, Current = true };
            root.AddChild(_studioCam);
            ApplyStudioCameraTransform();
            _turntablePivot = new Node3D { Name = "SurvivorTurntable" }; root.AddChild(_turntablePivot);
        }

        private static void AddStudioDirLight(Node3D root, string name, Color color, float energy, Vector3 fromPos, Vector3 lookTarget) =>
            root.AddChild(new DirectionalLight3D { Name = name, LightColor = color, LightEnergy = energy, ShadowEnabled = false,
                Transform = new Transform3D(Basis.LookingAt((lookTarget - fromPos).Normalized(), Vector3.Up), Vector3.Zero) });

        private Control BuildViewHintRow()
        {
            var row = MakePanel(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 2, 10, 4, 1, new Vector2(0, 28));
            var inner = MakeRow(8);
            inner.AddChild(GodotCrimsonTheme.MakeLabel("Drag to rotate", 10, GodotCrimsonTheme.Muted));
            inner.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _focusToggleBtn = GodotCrimsonTheme.MakeCompactButton("FACE CLOSE-UP", false, 10, 22);
            _focusToggleBtn.Pressed += () => SetCameraFocus(IsFaceFocus ? "full" : "face");
            inner.AddChild(_focusToggleBtn);
            var reset = GodotCrimsonTheme.MakeCompactButton("RESET VIEW", false, 10, 22);
            reset.Pressed += () => { _orbitYaw = 0.14f; if (_turntablePivot != null) _turntablePivot.Rotation = new Vector3(0f, _orbitYaw, 0f); SetCameraFocus("full"); };
            inner.AddChild(reset); row.AddChild(inner); return row;
        }

        private Control BuildHouseholdDock()
        {
            var dock = MakePanel(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 2, 10, 8, 3, new Vector2(0, 86));
            var row = MakeRow(8);
            _rosterRow = MakeRow(8); _rosterRow.SizeFlagsHorizontal = SizeFlags.ExpandFill; row.AddChild(_rosterRow);

            var actCol = new VBoxContainer(); actCol.AddThemeConstantOverride("separation", 6);
            var randBtn = GodotCrimsonTheme.MakeCompactButton("RANDOMIZE", false, 11, 29);
            randBtn.Pressed += RandomizeCurrentSurvivor;
            actCol.AddChild(randBtn);
            row.AddChild(actCol); dock.AddChild(row); return dock;
        }

        private Control BuildFooterBar()
        {
            var bar = MakePanel(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 0, 24, 10, 1, new Vector2(0, 62));
            var row = MakeRow(0);
            var backBtn = GodotCrimsonTheme.MakeNavButton("←  WORLD SEED", false, null, 13);
            backBtn.CustomMinimumSize = new Vector2(180, 40); backBtn.Alignment = HorizontalAlignment.Center; backBtn.Pressed += () => BackSeedRequested?.Invoke();
            var deployBtn = GodotCrimsonTheme.MakeNavButton("DEPLOY INTO WORLD  →", true, null, 14);
            deployBtn.CustomMinimumSize = new Vector2(250, 42); deployBtn.Alignment = HorizontalAlignment.Center; deployBtn.Pressed += () => DeployWorldRequested?.Invoke(_config);
            row.AddChild(backBtn); row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore }); row.AddChild(deployBtn);
            bar.AddChild(row); return bar;
        }

        private void OnTurntableInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left) _draggingOrbit = mb.Pressed;
            else if (@event is InputEventMouseMotion mm && _draggingOrbit) _orbitYaw += mm.Relative.X * 0.012f;
        }

        private void RebuildRosterDock()
        {
            ClearChildren(_rosterRow);
            var headless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < _config.Household.Count; i++)
            {
                var idx = i; var d = _config.Household[i]; var selected = i == _selectedMember;
                var card = MakePanel(selected ? GodotCrimsonTheme.CrimsonFill : GodotCrimsonTheme.PanelCard,
                    selected ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.Hairline, 2, 4, 4, selected ? 3 : 1, new Vector2(118, 72));
                var overlay = new Control { CustomMinimumSize = new Vector2(110, 64), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
                card.AddChild(overlay);
                var vcol = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                vcol.SetAnchorsPreset(LayoutPreset.FullRect); vcol.AddThemeConstantOverride("separation", 2);
                overlay.AddChild(vcol);
                if (_previewLoaded && !headless)
                {
                    var head = GodotLiveCharacterStudio.CreateLiveHeadshotControl(d, _paths, 64);
                    head.CustomMinimumSize = new Vector2(0, 44); head.SizeFlagsHorizontal = SizeFlags.ExpandFill; head.SizeFlagsVertical = SizeFlags.ExpandFill; head.MouseFilter = MouseFilterEnum.Ignore;
                    vcol.AddChild(head);
                }
                else
                {
                    var spacer = new ColorRect { Color = GodotCrimsonTheme.Obsidian, CustomMinimumSize = new Vector2(0, 42), SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
                    vcol.AddChild(spacer);
                }
                var nameLbl = GodotCrimsonTheme.MakeLabel(d.Name, 10, selected ? Colors.White : GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
                nameLbl.ClipText = true; nameLbl.MouseFilter = MouseFilterEnum.Ignore;
                vcol.AddChild(nameLbl);
                var hit = new Button { Flat = true, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
                hit.SetAnchorsPreset(LayoutPreset.FullRect);
                hit.Pressed += () => { _selectedMember = idx; RebuildRosterDock(); LoadSelectedMemberIntoUi(false); };
                overlay.AddChild(hit);
                _rosterRow.AddChild(card);
            }
        }

        private void LoadSelectedMemberIntoUi(bool forceReloadModel)
        {
            var d = CurrentDraft; EnsureDraftArrays(d); _suppressSignals = true;
            _nameEdit.Text = d.Name; _roleBadge.Text = $"ROLE // {d.Role.ToUpperInvariant()}";
            GodotCrimsonTheme.ApplyButtonTheme(_maleBtn, !d.IsFemale, 12, 8, 4);
            GodotCrimsonTheme.ApplyButtonTheme(_femaleBtn, d.IsFemale, 12, 8, 4);
            for (var i = 0; i < _dnaSliders.Length; i++) _dnaSliders[i].Value = d.BodyDna[i];
            for (var i = 0; i < _attrBars.Length; i++) { _attrBars[i].Value = d.Attributes[i]; _attrVals[i].Text = d.Attributes[i].ToString(); }
            for (var i = 0; i < _skillLevels.Length; i++)
            {
                _skillLevels[i].Text = $"Lv {d.SkillLevels[i]}";
                var insp = d.SkillInspirations[i];
                _skillPassions[i].Text = insp == 2 ? "●● 2.25x" : (insp == 1 ? "● 1.5x" : "");
                _skillPassions[i].AddThemeColorOverride("font_color", insp == 2 ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.AmberWarn);
            }
            _suppressSignals = false;
            if (!_previewLoaded) return;
            if (forceReloadModel || _previewActor == null || _loadedIsFemale != d.IsFemale) ReloadPreviewModel(d.IsFemale);
            else RebuildPreviewGarments();
            ApplyAppearanceToPreview();
        }

        private void ReloadPreviewModel(bool isFemale)
        {
            _loadedIsFemale = isFemale; _previewMats.Clear(); _hairMatte = null; _previewSkeleton = null; ClearChildren(_turntablePivot);
            var glbPath = isFemale ? _paths?.FemaleGlbPath : _paths?.PlayerGlbPath;
            _previewActor = GodotGlbMeshExtractor.LoadScene(glbPath);
            if (_previewActor != null)
            {
                _previewActor.Position = new Vector3(0f, 0.08f, 0f);
                _turntablePivot.AddChild(_previewActor);
                PlayIdleIfAvailable(_previewActor);
                _previewSkeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(_previewActor);
                RebuildPreviewGarments();
            }
            else
            {
                Mesh mesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(glbPath, 0, out _, out _, out _);
                var fallback = new MeshInstance3D { Mesh = mesh ?? new CapsuleMesh { Radius = 0.24f, Height = 1.66f } };
                var mat = new StandardMaterial3D { AlbedoColor = JacketColors[0], Roughness = 0.68f };
                fallback.MaterialOverride = mat; _previewMats.Add(mat); _previewActor = fallback;
                _previewActor.Position = new Vector3(0f, 0.08f, 0f); _turntablePivot.AddChild(_previewActor);
            }
            ApplyStudioCameraTransform();
        }

        private void RebuildPreviewGarments()
        {
            if (_previewActor == null || _previewSkeleton == null) return;
            var d = CurrentDraft;
            _previewMats.Clear(); _hairMatte = null;
            GodotCharacterRigPool.StripAllGarmentNodes(_previewActor, includeHairAttachments: true);
            var attached = new List<MeshInstance3D>(8);
            var outfit = GodotCharacterCreatorBridge.BuildDraftOutfitMeshes(d);
            _garments.AttachOutfit(_previewSkeleton, d.IsFemale, outfit, attached);
            GodotCharacterHairBuilder.EnsureUndershirtAttached(_previewSkeleton, _garments, d.IsFemale, attached);
            // Matte espresso hair lifted +1.5 cm off the brow kills the glossy plastic cap; warm tee replaces the black sawtooth collar.
            var hairNode = GodotCharacterHairBuilder.AttachHairToSkeleton(_previewSkeleton, d.IsFemale, ResolveDraftHairTint(d), out _);
            if (hairNode != null)
            {
                hairNode.MaterialOverride = _hairMatte = new StandardMaterial3D { AlbedoColor = ResolveDraftHairTint(d).Lerp(new Color(0.24f, 0.17f, 0.12f), 0.30f), CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true, Roughness = 0.88f, Metallic = 0f, MetallicSpecular = 0.10f };
                hairNode.Scale = new Vector3(1.0f, 0.94f, 1.0f);
            }
            ApplySkinTone();
            for (var i = 0; i < attached.Count; i++)
                if (GodotCharacterHairBuilder.IsUndershirtMesh(attached[i]))
                    attached[i].MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.34f, 0.30f, 0.28f), Roughness = 0.9f };
                else if (attached[i].Name.ToString().StartsWith("G_Chest", StringComparison.OrdinalIgnoreCase))
                    CollectPreviewMaterials(attached[i]);
        }

        private static Color ResolveDraftHairTint(GodotSurvivorDraft d)
        {
            var fallback = HairColors[Math.Abs(d.HairTintIdx) % HairColors.Length];
            return !string.IsNullOrEmpty(d.HairColorHex)
                ? GodotCharacterCreatorBridge.ParseHexOrDefault(d.HairColorHex, fallback) : fallback;
        }

        private void ApplySkinTone()
        {
            if (_previewActor == null) return;
            var d = CurrentDraft;
            GodotCharacterRigPool.ApplyUmaBodySkinAndHide(_previewActor, SkinColors[Math.Abs(d.SkinTintIdx) % SkinColors.Length], d.IsFemale);
            GodotLiveCharacterStudio.SyncHeadSpaceOnSkinMaterials(_previewActor, _previewSkeleton, d.IsFemale);
        }

        private void CollectPreviewMaterials(Node node)
        {
            if (node is MeshInstance3D mi && mi.MaterialOverride == null && mi.Mesh != null)
                for (var s = 0; s < mi.GetSurfaceOverrideMaterialCount(); s++)
                    if (mi.GetActiveMaterial(s) is StandardMaterial3D sm) { var c = (StandardMaterial3D)sm.Duplicate(); mi.SetSurfaceOverrideMaterial(s, c); _previewMats.Add(c); }
            for (var i = 0; i < node.GetChildCount(); i++) CollectPreviewMaterials(node.GetChild(i));
        }

        private void ApplyAppearanceToPreview()
        {
            var d = CurrentDraft;
            _jacketCycleBtn.Text = $"JACKET: {JacketNames[Math.Abs(d.JacketIdx) % JacketNames.Length]}";
            _pantsCycleBtn.Text = $"PANTS: {PantsNames[Math.Abs(d.PantsIdx) % PantsNames.Length]}";
            if (_previewActor == null) return;
            var hScale = 0.90f + d.BodyDna[0] * 0.22f;
            var wScale = 0.86f + (d.BodyDna[1] * 0.6f + d.BodyDna[2] * 0.4f) * 0.28f;
            _previewActor.Scale = new Vector3(wScale, hScale, wScale);
            _previewActor.Rotation = new Vector3((d.BodyDna[8] - 0.5f) * 0.14f, 0f, 0f);
            if (IsFaceFocus) ApplyStudioCameraTransform();
            var jacketBase = JacketColors[Math.Abs(d.JacketIdx) % JacketColors.Length];
            var jacketTint = !string.IsNullOrEmpty(d.JacketColorHex)
                ? GodotCharacterCreatorBridge.ParseHexOrDefault(d.JacketColorHex, jacketBase)
                : Colors.White.Lerp(jacketBase, 0.42f);
            for (var i = 0; i < _previewMats.Count; i++) _previewMats[i].AlbedoColor = jacketTint;
            if (_hairMatte != null) _hairMatte.AlbedoColor = ResolveDraftHairTint(d);
        }

        private void RandomizeCurrentSurvivor()
        {
            var d = CurrentDraft;
            d.JacketIdx = _rng.Next(JacketColors.Length); d.PantsIdx = _rng.Next(PantsNames.Length); d.HairTintIdx = _rng.Next(HairColors.Length);
            for (var i = 0; i < d.BodyDna.Length; i++) d.BodyDna[i] = 0.25f + (float)_rng.NextDouble() * 0.55f;
            RerollAttributesAndSkills();
        }

        private static VBoxContainer CreateGlassScrollColumn(float width, out PanelContainer panel)
        {
            panel = MakePanel(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 2, 12, 10, 3, new Vector2(width, 0)); panel.SizeFlagsVertical = SizeFlags.ExpandFill;
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill }; panel.AddChild(scroll);
            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; col.AddThemeConstantOverride("separation", 6); scroll.AddChild(col);
            return col;
        }

        private static PanelContainer MakePanel(Color bg, Color border, int radius, int padH, int padV, int slash, Vector2? minSize = null)
        {
            var p = new PanelContainer();
            if (minSize.HasValue) p.CustomMinimumSize = minSize.Value;
            p.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(bg, border, 1, radius, padH, padV, slash));
            return p;
        }

        private static HBoxContainer MakeRow(int sep) { var r = new HBoxContainer(); r.AddThemeConstantOverride("separation", sep); return r; }
        private static void ClearChildren(Node n) { for (var i = n.GetChildCount() - 1; i >= 0; i--) { var c = n.GetChild(i); n.RemoveChild(c); c.QueueFree(); } }

        private static void PlayIdleIfAvailable(Node root)
        {
            if (root is AnimationPlayer ap)
            {
                var list = ap.GetAnimationList(); if (list.Length == 0) return;
                string chosen = null;
                for (var i = 0; i < list.Length; i++)
                {
                    var n = list[i];
                    if (!n.Contains("idle", StringComparison.OrdinalIgnoreCase)) continue;
                    // Skip weapon/aim idles that bend the wrists inward; prefer a relaxed unarmed idle.
                    if (n.Contains("crouch", StringComparison.OrdinalIgnoreCase) || n.Contains("prone", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("sit", StringComparison.OrdinalIgnoreCase) || n.Contains("kneel", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("aim", StringComparison.OrdinalIgnoreCase) || n.Contains("weapon", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("pistol", StringComparison.OrdinalIgnoreCase) || n.Contains("rifle", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("gun", StringComparison.OrdinalIgnoreCase) || n.Contains("combat", StringComparison.OrdinalIgnoreCase)) continue;
                    chosen = n; break;
                }
                if (!string.IsNullOrEmpty(chosen)) { ap.Play(chosen); ap.Advance(0.0); }
                return;
            }
            for (var i = 0; i < root.GetChildCount(); i++) PlayIdleIfAvailable(root.GetChild(i));
        }
    }
}
