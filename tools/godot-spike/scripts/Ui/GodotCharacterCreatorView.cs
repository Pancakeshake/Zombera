// GodotCharacterCreatorView.cs — Step 03 / SURVIVORS (Var B Dual-Dossier Live, Style 05).
// 3-column layout: Left Appearance/Outfit/9 DNA sliders, Center 3D SubViewport UMA turntable +
// Household portrait dock, Right Editable Name/Attributes/Skills with RimWorld passion badges.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterCreatorView : Control
    {
        private static readonly string[] DnaNames = { "Height", "Build", "Shoulders", "Torso", "Arms", "Legs", "Jaw", "Head", "Posture" };
        private static readonly string[] AttrNames = { "STR", "AGI", "END", "INT", "PER", "WIL" };
        private static readonly string[] SkillNames = { "Melee", "Firearms", "Medical", "Carpentry", "Mechanics", "Scavenging", "Stealth", "Cooking" };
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
        private readonly Label[] _skillLevels = new Label[8];
        private readonly Label[] _skillPassions = new Label[8];
        private readonly List<StandardMaterial3D> _previewMats = new(8);
        private readonly List<StandardMaterial3D> _hairMats = new(2);
        private readonly Random _rng = new();

        private string _repoRoot = "";
        private ZomberaAssetPaths _paths;
        private GodotNewWorldConfig _config;
        private int _selectedMember;
        private bool _suppressSignals, _loadedIsFemale, _draggingOrbit, _previewLoaded;
        private float _orbitYaw = 0.28f, _breathPhase;
        private Button _maleBtn, _femaleBtn, _jacketCycleBtn, _pantsCycleBtn, _addMemberBtn;
        private LineEdit _nameEdit;
        private Label _roleBadge;
        private HBoxContainer _rosterRow;
        private Node3D _turntablePivot, _previewActor;

        private readonly GodotGarmentLibrary _garments = new();
        private static readonly string[] PreviewOutfit =
        {
            "G_Chest_Brown_Leather_Jacket", "G_Legs_Camo_Pants",
            "G_Feet_Black_Canvas_Shoes", "G_Hands_Black_Tactical_Gloves", "G_Cape_Backpack"
        };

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

        public void TickTurntable(float dt)
        {
            if (_turntablePivot == null || dt <= 0f) return;
            _breathPhase = (_breathPhase + dt * 1.9f) % Mathf.Tau;
            if (!_draggingOrbit) _orbitYaw = (_orbitYaw + dt * 0.22f) % Mathf.Tau;
            _turntablePivot.Rotation = new Vector3(0f, _orbitYaw, 0f);
            if (_previewActor == null) return;
            var pos = _previewActor.Position; pos.Y = 0.08f + MathF.Sin(_breathPhase) * 0.008f; _previewActor.Position = pos;
        }

        private GodotSurvivorDraft CurrentDraft => _config.Household[Math.Clamp(_selectedMember, 0, _config.Household.Count - 1)];

        private static Control BuildStepperBar()
        {
            var bar = MakePanel(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 0, 24, 10, 1, new Vector2(0, 48));
            var row = MakeRow(18);
            row.AddChild(GodotCrimsonTheme.MakeLabel("NEW WORLD //", 12, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("01  START SCENARIO", false));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("02  WORLD SEED", false));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("03  SURVIVORS", true));
            bar.AddChild(row); return bar;
        }

        private static Control MakeStepBadge(string text, bool active)
        {
            var pill = MakePanel(active ? GodotCrimsonTheme.CrimsonFill : GodotCrimsonTheme.PanelCard,
                active ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.HairlineSoft, 2, 12, 4, active ? 3 : 1);
            pill.AddChild(GodotCrimsonTheme.MakeLabel(text, 12, active ? Colors.White : GodotCrimsonTheme.Muted));
            return pill;
        }

        private Control BuildThreeColumns()
        {
            var margin = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            margin.AddThemeConstantOverride("margin_left", 14); margin.AddThemeConstantOverride("margin_right", 14);
            margin.AddThemeConstantOverride("margin_top", 10); margin.AddThemeConstantOverride("margin_bottom", 10);
            var row = MakeRow(12); row.SizeFlagsVertical = SizeFlags.ExpandFill;
            row.AddChild(BuildLeftAppearanceColumn());
            row.AddChild(BuildCenterTurntableColumn());
            row.AddChild(BuildRightDossierColumn());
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
            _jacketCycleBtn.Pressed += () => { CurrentDraft.JacketIdx = (CurrentDraft.JacketIdx + 1) % JacketNames.Length; ApplyAppearanceToPreview(); };
            _pantsCycleBtn = GodotCrimsonTheme.MakeCompactButton("PANTS: Cargo BDU", false, 11, 27);
            _pantsCycleBtn.Pressed += () => { CurrentDraft.PantsIdx = (CurrentDraft.PantsIdx + 1) % PantsNames.Length; ApplyAppearanceToPreview(); };
            col.AddChild(_jacketCycleBtn); col.AddChild(_pantsCycleBtn);

            col.AddChild(GodotCrimsonTheme.MakeLabel("JACKET / HAIR TINT", 10, GodotCrimsonTheme.Muted));
            col.AddChild(BuildSwatchRow(JacketColors, i => { CurrentDraft.JacketIdx = i; ApplyAppearanceToPreview(); }));
            col.AddChild(BuildSwatchRow(HairColors, i => { CurrentDraft.HairTintIdx = i; ApplyAppearanceToPreview(); }));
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
                var idx = i;
                var btn = new Button { CustomMinimumSize = new Vector2(26, 22), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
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

            var vpContainer = new SubViewportContainer
            {
                Stretch = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Drag
            };
            vpContainer.GuiInput += OnTurntableInput;

            var vp = new SubViewport { OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible };
            BuildStudioScene(vp);
            vpContainer.AddChild(vp); stageFrame.AddChild(vpContainer);
            vbox.AddChild(stageFrame); vbox.AddChild(BuildHouseholdDock());
            return vbox;
        }

        private void BuildStudioScene(SubViewport vp)
        {
            var root = new Node3D { Name = "CreatorStudioRoot" }; vp.AddChild(root);
            root.AddChild(new WorldEnvironment { Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.045f, 0.045f, 0.058f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.32f, 0.34f, 0.40f),
                AmbientLightEnergy = 0.72f, TonemapMode = Godot.Environment.ToneMapper.Aces
            }});
            root.AddChild(new DirectionalLight3D { LightColor = new Color(1f, 0.95f, 0.88f), LightEnergy = 1.6f, ShadowEnabled = false,
                Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1f, 0f) - new Vector3(2.4f, 3.2f, 2.8f)).Normalized(), Vector3.Up), Vector3.Zero) });
            var rimPos = new Vector3(-2.1f, 2.2f, -2.2f);
            root.AddChild(new SpotLight3D { LightColor = new Color(0.95f, 0.34f, 0.38f), LightEnergy = 4.2f, SpotRange = 10f, SpotAngle = 42f,
                Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.15f, 0f) - rimPos).Normalized(), Vector3.Up), rimPos) });
            root.AddChild(new MeshInstance3D { Name = "StudioPedestal", Position = new Vector3(0f, 0.01f, 0f),
                Mesh = new CylinderMesh { TopRadius = 0.78f, BottomRadius = 0.86f, Height = 0.14f, RadialSegments = 40 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.11f, 0.12f, 0.15f), Roughness = 0.52f, Metallic = 0.32f } });
            var camEye = new Vector3(0f, 1.12f, 2.85f);
            root.AddChild(new Camera3D { Fov = 34f, Current = true, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 0.96f, 0f) - camEye).Normalized(), Vector3.Up), camEye) });
            _turntablePivot = new Node3D { Name = "SurvivorTurntable" }; root.AddChild(_turntablePivot);
        }

        private Control BuildHouseholdDock()
        {
            var dock = MakePanel(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 2, 10, 8, 3, new Vector2(0, 86));
            var row = MakeRow(8);
            _rosterRow = MakeRow(8); _rosterRow.SizeFlagsHorizontal = SizeFlags.ExpandFill; row.AddChild(_rosterRow);

            var actCol = new VBoxContainer(); actCol.AddThemeConstantOverride("separation", 6);
            _addMemberBtn = GodotCrimsonTheme.MakeCompactButton("+ GENERATE SURVIVOR", false, 11, 29);
            _addMemberBtn.Pressed += AddHouseholdMember;
            var randBtn = GodotCrimsonTheme.MakeCompactButton("RANDOMIZE", false, 11, 29);
            randBtn.Pressed += RandomizeCurrentSurvivor;
            actCol.AddChild(_addMemberBtn); actCol.AddChild(randBtn);
            row.AddChild(actCol); dock.AddChild(row); return dock;
        }

        private Control BuildRightDossierColumn()
        {
            var col = CreateGlassScrollColumn(340, out var panel);
            col.AddChild(GodotCrimsonTheme.MakeLabel("SURVIVOR DOSSIER", 12, GodotCrimsonTheme.CrimsonBright));
            _nameEdit = new LineEdit { MaxLength = 28, PlaceholderText = "Survivor Name", CustomMinimumSize = new Vector2(0, 32) };
            _nameEdit.AddThemeStyleboxOverride("normal", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 4));
            _nameEdit.AddThemeColorOverride("font_color", GodotCrimsonTheme.Bone);
            _nameEdit.TextChanged += txt => { if (_suppressSignals) return; CurrentDraft.Name = txt; RebuildRosterDock(); };
            col.AddChild(_nameEdit);
            _roleBadge = GodotCrimsonTheme.MakeLabel("ROLE // LEADER", 11, GodotCrimsonTheme.Muted); col.AddChild(_roleBadge);
            col.AddChild(GodotCrimsonTheme.MakeHairline());

            var attrHeader = MakeRow(6);
            attrHeader.AddChild(GodotCrimsonTheme.MakeLabel("ATTRIBUTES", 11, GodotCrimsonTheme.Muted));
            attrHeader.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            var rerollBtn = GodotCrimsonTheme.MakeCompactButton("REROLL", false, 10, 24);
            rerollBtn.Pressed += RerollAttributesAndSkills;
            attrHeader.AddChild(rerollBtn); col.AddChild(attrHeader);

            var barBg = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.HairlineSoft, 1, 1, 0, 0);
            var barFill = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.CrimsonFill, GodotCrimsonTheme.CrimsonBright, 0, 1, 0, 0);
            for (var i = 0; i < AttrNames.Length; i++)
            {
                var line = MakeRow(6);
                var lbl = GodotCrimsonTheme.MakeLabel(AttrNames[i], 11, GodotCrimsonTheme.Bone); lbl.CustomMinimumSize = new Vector2(36, 0);
                var bar = new ProgressBar { MinValue = 1, MaxValue = 10, Value = 6, ShowPercentage = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 14) };
                bar.AddThemeStyleboxOverride("background", barBg); bar.AddThemeStyleboxOverride("fill", barFill);
                var val = GodotCrimsonTheme.MakeLabel("6", 11, GodotCrimsonTheme.Bone, HorizontalAlignment.Right); val.CustomMinimumSize = new Vector2(22, 0);
                _attrBars[i] = bar; _attrVals[i] = val; line.AddChild(lbl); line.AddChild(bar); line.AddChild(val); col.AddChild(line);
            }

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("SKILLS & INSPIRATIONS (● 1.5x · ●● 2.25x)", 10, GodotCrimsonTheme.Muted));
            for (var i = 0; i < SkillNames.Length; i++)
            {
                var line = MakeRow(6);
                var n = GodotCrimsonTheme.MakeLabel(SkillNames[i], 11, GodotCrimsonTheme.Bone); n.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                var p = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn, HorizontalAlignment.Right); p.CustomMinimumSize = new Vector2(56, 0);
                var l = GodotCrimsonTheme.MakeLabel("Lv 2", 11, GodotCrimsonTheme.Muted, HorizontalAlignment.Right); l.CustomMinimumSize = new Vector2(36, 0);
                _skillPassions[i] = p; _skillLevels[i] = l; line.AddChild(n); line.AddChild(p); line.AddChild(l); col.AddChild(line);
            }
            return panel;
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
            for (var i = 0; i < _config.Household.Count; i++)
            {
                var idx = i; var d = _config.Household[i];
                var port = _previewLoaded ? GodotCrimsonTheme.LoadArt(_repoRoot, $"Portraits/{d.PortraitFile}") : null;
                var btn = GodotCrimsonTheme.MakeNavButton(d.Name, i == _selectedMember, port, 11);
                btn.CustomMinimumSize = new Vector2(126, 62);
                btn.Pressed += () => { _selectedMember = idx; RebuildRosterDock(); LoadSelectedMemberIntoUi(false); };
                _rosterRow.AddChild(btn);
            }
            if (_addMemberBtn != null) _addMemberBtn.Disabled = _config.Household.Count >= 4;
        }

        private void LoadSelectedMemberIntoUi(bool forceReloadModel)
        {
            var d = CurrentDraft; _suppressSignals = true;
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
            ApplyAppearanceToPreview();
        }

        private void ReloadPreviewModel(bool isFemale)
        {
            _loadedIsFemale = isFemale; _previewMats.Clear(); _hairMats.Clear(); ClearChildren(_turntablePivot);
            var glbPath = isFemale ? _paths?.FemaleGlbPath : _paths?.PlayerGlbPath;
            _previewActor = GodotGlbMeshExtractor.LoadScene(glbPath);
            if (_previewActor != null)
            {
                PlayIdleIfAvailable(_previewActor);
                var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(_previewActor);
                var attached = new List<MeshInstance3D>(8);
                if (skel != null)
                {
                    _garments.AttachOutfit(skel, isFemale, PreviewOutfit, attached);
                    GodotCharacterHairBuilder.EnsureUndershirtAttached(skel, _garments, isFemale, attached);
                    var hairTint = HairColors[CurrentDraft.HairTintIdx % HairColors.Length];
                    GodotCharacterHairBuilder.AttachHairToSkeleton(skel, isFemale, hairTint, out var hairMat);
                    if (hairMat != null) _hairMats.Add(hairMat);
                }
                ApplySkinToneToBodyMeshes(_previewActor, new Color(0.84f, 0.67f, 0.56f));
                for (var i = 0; i < attached.Count; i++)
                    if (!GodotCharacterHairBuilder.IsUndershirtMesh(attached[i]))
                        CollectPreviewMaterials(attached[i]);
            }
            else
            {
                Mesh mesh = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(glbPath, 0, out _, out _, out _);
                var fallback = new MeshInstance3D { Mesh = mesh ?? new CapsuleMesh { Radius = 0.24f, Height = 1.66f } };
                var mat = new StandardMaterial3D { AlbedoColor = JacketColors[0], Roughness = 0.68f };
                fallback.MaterialOverride = mat; _previewMats.Add(mat); _previewActor = fallback;
            }
            _previewActor.Position = new Vector3(0f, 0.08f, 0f); _turntablePivot.AddChild(_previewActor);
        }

        private static void ApplySkinToneToBodyMeshes(Node node, Color skin)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null && !mi.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
            {
                var mat = new StandardMaterial3D { AlbedoColor = skin, Roughness = 0.72f };
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++) mi.SetSurfaceOverrideMaterial(s, mat);
            }
            for (var i = 0; i < node.GetChildCount(); i++) ApplySkinToneToBodyMeshes(node.GetChild(i), skin);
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
            _jacketCycleBtn.Text = $"JACKET: {JacketNames[d.JacketIdx % JacketNames.Length]}";
            _pantsCycleBtn.Text = $"PANTS: {PantsNames[d.PantsIdx % PantsNames.Length]}";
            if (_previewActor == null) return;
            var hScale = 0.90f + d.BodyDna[0] * 0.22f;
            var wScale = 0.86f + (d.BodyDna[1] * 0.6f + d.BodyDna[2] * 0.4f) * 0.28f;
            _previewActor.Scale = new Vector3(wScale, hScale, wScale);
            _previewActor.Rotation = new Vector3((d.BodyDna[8] - 0.5f) * 0.14f, 0f, 0f);
            var jacketTint = Colors.White.Lerp(JacketColors[d.JacketIdx % JacketColors.Length], 0.42f);
            for (var i = 0; i < _previewMats.Count; i++) _previewMats[i].AlbedoColor = jacketTint;
            var hairTint = HairColors[d.HairTintIdx % HairColors.Length];
            for (var i = 0; i < _hairMats.Count; i++) _hairMats[i].AlbedoColor = hairTint;
        }

        private void AddHouseholdMember()
        {
            if (_config.Household.Count >= 4) return;
            var idx = _config.Household.Count;
            _config.Household.Add(new GodotSurvivorDraft
            {
                Name = ExtraNames[idx % ExtraNames.Length], Role = "Survivor", IsFemale = idx % 2 == 1,
                PortraitFile = $"portrait_0{(idx % 4) + 1}.jpg", JacketIdx = idx % JacketColors.Length, HairTintIdx = idx % HairColors.Length
            });
            _selectedMember = _config.Household.Count - 1;
            RebuildRosterDock(); RerollAttributesAndSkills(); LoadSelectedMemberIntoUi(true);
        }

        private void RandomizeCurrentSurvivor()
        {
            var d = CurrentDraft;
            d.JacketIdx = _rng.Next(JacketColors.Length); d.PantsIdx = _rng.Next(PantsNames.Length); d.HairTintIdx = _rng.Next(HairColors.Length);
            for (var i = 0; i < d.BodyDna.Length; i++) d.BodyDna[i] = 0.25f + (float)_rng.NextDouble() * 0.55f;
            RerollAttributesAndSkills();
        }

        private void RerollAttributesAndSkills()
        {
            var d = CurrentDraft;
            for (var i = 0; i < d.Attributes.Length; i++) d.Attributes[i] = _rng.Next(3, 10);
            for (var i = 0; i < d.SkillLevels.Length; i++) { d.SkillLevels[i] = _rng.Next(1, 7); var r = _rng.Next(100); d.SkillInspirations[i] = r < 18 ? 2 : (r < 48 ? 1 : 0); }
            LoadSelectedMemberIntoUi(false);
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
                    if (n.Contains("crouch", StringComparison.OrdinalIgnoreCase) || n.Contains("prone", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("sit", StringComparison.OrdinalIgnoreCase) || n.Contains("kneel", StringComparison.OrdinalIgnoreCase)) continue;
                    chosen = n; break;
                }
                if (!string.IsNullOrEmpty(chosen)) ap.Play(chosen);
                return;
            }
            for (var i = 0; i < root.GetChildCount(); i++) PlayIdleIfAvailable(root.GetChild(i));
        }
    }
}
