// GodotScenarioPickerView.cs — Step 01 / START SCENARIO view (Crimson Containment Style 05).
// Strictly matches docs/agents/ui-toolkit-crimson.md §1.4: 6 family scenarios with full-bleed
// artwork swap, Starting Wealth & Ownership, Living Location, and household draft generation.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotScenarioPickerView : Control
    {
        private readonly record struct ScenarioSpec(
            string Id, string Title, string Subtitle, string ArtFile, string Description, int MemberCount, bool HasDog);

        private static readonly ScenarioSpec[] Scenarios =
        {
            new("solo", "Lone Survivor", "1 Resident", "scen_solo.jpg",
                "Fiercely independent, they answer to no one and know every shortcut in the region by heart.", 1, false),
            new("man_dog", "Man & Dog", "1 Resident + K9", "scen_man_dog.jpg",
                "Inseparable companions — the dog's sharp ears catch what the man's eyes miss on their long daily walks.", 1, true),
            new("couple", "Husband & Wife", "2 Residents", "scen_couple.jpg",
                "Two partners who split every chore and finish each other's sentences after years side by side.", 2, false),
            new("family", "Young Family", "3 Residents", "scen_family.jpg",
                "Busy days of school runs, work shifts, and bedtime stories hold this household together.", 3, false),
            new("siblings", "Siblings", "2 Residents", "scen_siblings.jpg",
                "Quick, resourceful, and endlessly competitive, they've had each other's backs since childhood.", 2, false),
            new("household", "Extended Household", "4 Residents", "scen_household.jpg",
                "A full house of roommates and relatives — always someone around, always another pair of hands.", 4, false)
        };

        private static readonly string[] ScenarioSubjects =
        {
            "One person living alone", "A man and his shepherd", "A married couple",
            "A young family of three", "A brother and sister", "An extended household of four"
        };

        // Noun phrases keyed to WealthTiers; index 0 (Destitute) owns nothing.
        private static readonly string[] WealthClauses =
        {
            "no home and no vehicle to their name",
            "a modest starter home and a dependable sedan",
            "a comfortable two-storey house and an SUV in the garage",
            "a gated estate and two vehicles on hand"
        };

        private static readonly string[] HousedLocations =
        {
            "settled on a quiet suburban cul-de-sac", "tucked into a downtown apartment block",
            "out on a remote rural farmstead", "on the industrial fringe of town"
        };

        private static readonly string[] DestituteLocations =
        {
            "drifting between the quiet suburban streets", "bedding down in the downtown core",
            "squatting on the edge of abandoned farmland", "scavenging the industrial fringe's empty lots"
        };

        private static readonly string[] WealthTiers =
        {
            "Destitute (No Home / No Car)",
            "Working Class (Starter Home + Sedan)",
            "Middle Class (Two-Storey + SUV)",
            "Affluent Estate (Gated Home + 2 Vehicles)"
        };

        private static readonly string[] LivingLocations =
            { "Suburban Cul-de-Sac", "Downtown Apartment", "Rural Farmstead", "Industrial Fringe" };

        private static readonly (string Name, string Role, bool Female, string Portrait)[] MemberTemplates =
        {
            ("Alex Mercer", "Leader", false, "portrait_01.jpg"),
            ("Elena Mercer", "Partner", true, "portrait_02.jpg"),
            ("Maya Mercer", "Scout", true, "portrait_03.jpg"),
            ("Marcus Cole", "Mechanic", false, "portrait_04.jpg")
        };

        public event Action BackRequested;
        public event Action<GodotNewWorldConfig> NextSeedRequested;

        private readonly Button[] _scenarioBtns = new Button[Scenarios.Length];
        private readonly Button[] _wealthBtns = new Button[WealthTiers.Length];
        private readonly Button[] _locationBtns = new Button[LivingLocations.Length];

        private string _repoRoot = "";
        private GodotNewWorldConfig _config;
        private TextureRect _backdrop;
        private Label _heroTitle, _heroDesc, _heroMeta;
        private int _selectedScenario, _selectedWealth = 1, _selectedLocation;
        private bool _artLoaded;

        public void Initialize(string repoRoot, GodotNewWorldConfig config)
        {
            _repoRoot = repoRoot ?? "";
            _config = config ?? new GodotNewWorldConfig();
            Name = "GodotScenarioPickerView";
            SetAnchorsPreset(LayoutPreset.FullRect);

            var bg = new ColorRect { Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            bg.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(bg);

            _backdrop = GodotCrimsonTheme.CreateFullBleedBackdrop(this, null, "ScenarioBackdrop");
            GodotCrimsonTheme.CreateLeftScrim(this, 0.90f, 0.46f);

            var rootVBox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            rootVBox.SetAnchorsPreset(LayoutPreset.FullRect);
            rootVBox.AddThemeConstantOverride("separation", 0);
            AddChild(rootVBox);

            rootVBox.AddChild(BuildStepperBar());
            rootVBox.AddChild(BuildMainBody());
            rootVBox.AddChild(BuildFooterBar());
            SyncInitialSelection();
        }

        private static Control BuildStepperBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 48) };
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 18);
            row.AddChild(GodotCrimsonTheme.MakeLabel("NEW WORLD //", 12, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("01  START SCENARIO", true));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("02  WORLD SEED", false));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("03  SURVIVORS", false));
            bar.AddChild(row);
            return bar;
        }

        private static Control MakeStepBadge(string text, bool active)
        {
            var pill = new PanelContainer();
            pill.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(
                active ? GodotCrimsonTheme.CrimsonFill : GodotCrimsonTheme.PanelCard,
                active ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.HairlineSoft, 1, 2, 12, 4, active ? 3 : 1));
            pill.AddChild(GodotCrimsonTheme.MakeLabel(text, 12, active ? Colors.White : GodotCrimsonTheme.Muted));
            return pill;
        }

        private Control BuildMainBody()
        {
            var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            body.AddThemeConstantOverride("separation", 28);

            var leftMargin = new MarginContainer { CustomMinimumSize = new Vector2(464, 0) };
            leftMargin.AddThemeConstantOverride("margin_left", 24);
            leftMargin.AddThemeConstantOverride("margin_top", 16);
            leftMargin.AddThemeConstantOverride("margin_bottom", 16);
            leftMargin.AddChild(BuildLeftGlassColumn());
            body.AddChild(leftMargin);
            body.AddChild(BuildRightHeroOverlay());
            return body;
        }

        private Control BuildLeftGlassColumn()
        {
            var panel = new PanelContainer { CustomMinimumSize = new Vector2(440, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 16, 14, 3));
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddChild(scroll);

            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 7);
            scroll.AddChild(col);

            col.AddChild(GodotCrimsonTheme.MakeLabel("01 // FAMILY SCENARIO", 12, GodotCrimsonTheme.CrimsonBright));
            for (var i = 0; i < Scenarios.Length; i++)
            {
                var idx = i;
                var s = Scenarios[i];
                var btn = GodotCrimsonTheme.MakeNavButton($"{s.Title}   ·   {s.Subtitle}", false, null, 13);
                btn.CustomMinimumSize = new Vector2(0, 34);
                btn.Pressed += () => SelectScenario(idx);
                _scenarioBtns[i] = btn;
                col.AddChild(btn);
            }

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("STARTING WEALTH & OWNERSHIP", 11, GodotCrimsonTheme.Muted));
            for (var i = 0; i < WealthTiers.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(WealthTiers[i], false, 12, 29);
                btn.Alignment = HorizontalAlignment.Left;
                btn.Pressed += () => SelectWealth(idx);
                _wealthBtns[i] = btn;
                col.AddChild(btn);
            }

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("LIVING LOCATION", 11, GodotCrimsonTheme.Muted));
            var locGrid = new GridContainer { Columns = 2 };
            locGrid.AddThemeConstantOverride("h_separation", 6);
            locGrid.AddThemeConstantOverride("v_separation", 6);
            for (var i = 0; i < LivingLocations.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(LivingLocations[i], false, 11, 29);
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => SelectLocation(idx);
                _locationBtns[i] = btn;
                locGrid.AddChild(btn);
            }
            col.AddChild(locGrid);
            return panel;
        }

        private Control BuildRightHeroOverlay()
        {
            var holder = new MarginContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore
            };
            holder.AddThemeConstantOverride("margin_right", 36);
            holder.AddThemeConstantOverride("margin_bottom", 28);

            var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.End, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            var card = new PanelContainer { CustomMinimumSize = new Vector2(460, 0), SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
            card.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 18, 14, 3));

            var inner = new VBoxContainer();
            inner.AddThemeConstantOverride("separation", 6);
            _heroTitle = GodotCrimsonTheme.MakeLabel("LONE SURVIVOR", 22, GodotCrimsonTheme.Bone);
            _heroMeta = GodotCrimsonTheme.MakeLabel("1 SURVIVOR · SUBURBAN CUL-DE-SAC", 11, GodotCrimsonTheme.CrimsonBright);
            _heroDesc = GodotCrimsonTheme.MakeLabel("", 13, GodotCrimsonTheme.Muted);
            _heroDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _heroDesc.CustomMinimumSize = new Vector2(420, 0);

            inner.AddChild(_heroTitle); inner.AddChild(_heroMeta); inner.AddChild(_heroDesc);
            card.AddChild(inner); vbox.AddChild(card); holder.AddChild(vbox);
            return holder;
        }

        private Control BuildFooterBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 62) };
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();

            var backBtn = GodotCrimsonTheme.MakeNavButton("←  MAIN MENU", false, null, 13);
            backBtn.CustomMinimumSize = new Vector2(180, 40);
            backBtn.Alignment = HorizontalAlignment.Center;
            backBtn.Pressed += () => BackRequested?.Invoke();

            var nextBtn = GodotCrimsonTheme.MakeNavButton("NEXT: WORLD SEED  →", true, null, 14);
            nextBtn.CustomMinimumSize = new Vector2(240, 42);
            nextBtn.Alignment = HorizontalAlignment.Center;
            nextBtn.Pressed += () => NextSeedRequested?.Invoke(_config);

            row.AddChild(backBtn);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            row.AddChild(nextBtn);
            bar.AddChild(row);
            return bar;
        }

        private void SyncInitialSelection()
        {
            var scenIdx = Array.FindIndex(Scenarios, s => s.Id.Equals(_config.ScenarioId, StringComparison.OrdinalIgnoreCase));
            var wealthIdx = Array.IndexOf(WealthTiers, _config.WealthTier);
            var locIdx = Array.IndexOf(LivingLocations, _config.LivingLocation);
            SelectWealth(wealthIdx >= 0 ? wealthIdx : 1);
            SelectLocation(locIdx >= 0 ? locIdx : 0);
            SelectScenario(scenIdx >= 0 ? scenIdx : 0);
        }

        public void EnsureArtLoaded()
        {
            if (_artLoaded) return;
            _artLoaded = true;
            _backdrop.Texture = GodotCrimsonTheme.LoadArt(_repoRoot, $"Scenarios/{Scenarios[_selectedScenario].ArtFile}");
        }

        private void SelectScenario(int idx)
        {
            _selectedScenario = Math.Clamp(idx, 0, Scenarios.Length - 1);
            var s = Scenarios[_selectedScenario];
            _config.ScenarioId = s.Id;
            _config.ScenarioTitle = s.Title;
            for (var i = 0; i < _scenarioBtns.Length; i++)
                GodotCrimsonTheme.ApplyButtonTheme(_scenarioBtns[i], i == _selectedScenario, 13, 12, 6);

            if (_artLoaded) _backdrop.Texture = GodotCrimsonTheme.LoadArt(_repoRoot, $"Scenarios/{s.ArtFile}");
            RebuildHouseholdForScenario(s);
            RefreshHeroCopy();
        }

        private void SelectWealth(int idx)
        {
            _selectedWealth = Math.Clamp(idx, 0, WealthTiers.Length - 1);
            _config.WealthTier = WealthTiers[_selectedWealth];
            for (var i = 0; i < _wealthBtns.Length; i++)
                GodotCrimsonTheme.ApplyButtonTheme(_wealthBtns[i], i == _selectedWealth, 12, 10, 4);
            RefreshHeroCopy();
        }

        private void SelectLocation(int idx)
        {
            _selectedLocation = Math.Clamp(idx, 0, LivingLocations.Length - 1);
            _config.LivingLocation = LivingLocations[_selectedLocation];
            for (var i = 0; i < _locationBtns.Length; i++)
                GodotCrimsonTheme.ApplyButtonTheme(_locationBtns[i], i == _selectedLocation, 11, 8, 4);
            RefreshHeroCopy();
        }

        private void RebuildHouseholdForScenario(ScenarioSpec spec)
        {
            var list = _config.Household;
            list.Clear();
            for (var i = 0; i < spec.MemberCount; i++)
            {
                var tpl = MemberTemplates[i % MemberTemplates.Length];
                var role = i == 0 && spec.HasDog ? "Handler (+K9)" : (spec.Id == "siblings" && i == 1 ? "Sibling" : tpl.Role);
                list.Add(new GodotSurvivorDraft
                {
                    Name = tpl.Name, Role = role, IsFemale = tpl.Female, PortraitFile = tpl.Portrait,
                    JacketIdx = i % 4, PantsIdx = i % 3, HairTintIdx = i % 5
                });
            }
        }

        private void RefreshHeroCopy()
        {
            if (_heroTitle == null) return;
            var s = Scenarios[_selectedScenario];
            _heroTitle.Text = s.Title.ToUpperInvariant();
            _heroMeta.Text = $"{s.Subtitle.ToUpperInvariant()}  ·  {LivingLocations[_selectedLocation].ToUpperInvariant()}";
            var subject = ScenarioSubjects[_selectedScenario];
            var wealthClause = WealthClauses[_selectedWealth];
            var locClause = (_selectedWealth == 0 ? DestituteLocations : HousedLocations)[_selectedLocation];
            _heroDesc.Text = $"{subject}: {wealthClause}, {locClause}.\n\n{s.Description}";
        }
    }
}
