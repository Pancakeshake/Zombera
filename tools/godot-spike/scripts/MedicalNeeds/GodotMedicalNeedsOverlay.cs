// GodotMedicalNeedsOverlay.cs — Milestone G44 (Lane A9): Sleek Crimson Containment 6-zone body
// silhouette medical HUD (1-click Bandage/Splint/Antibiotics/Disinfect/Painkillers/FirstAid),
// campfire cooking & water boiling controls with rising steam/aroma pips, and G38 power-linked
// fridge spoilage dashboard ([CTRL+M] or click bottom-left injury/campfire alert pill).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotMedicalNeedsOverlay
    {
        private const int MaxPantryRows = 6;
        private static readonly string[] ZoneLabels = { "HEAD", "TORSO", "L.ARM", "R.ARM", "L.LEG", "R.LEG" };

        private ZomberaMain _host;
        private GodotMedicalAndSurvivalSystem _system;
        private GodotCampfireCookingVfx _cookingVfx;

        private CanvasLayer _layer;
        private PanelContainer _drawer, _alertPill, _fridgeBanner;
        private Button _alertBtn, _cookBtn, _boilBtn, _eatBtn, _restBtn;
        private Button _bandageBtn, _splintBtn, _abxBtn, _disinfectBtn, _painBtn, _firstAidBtn;
        private readonly Button[] _zoneBtns = new Button[GodotMedicalAndSurvivalSystem.ZoneCount];
        private GodotMedicalSilhouetteControl _silhouette;

        private Label _zoneDetailLbl, _vitalsLbl, _heatStatusLbl, _fridgeStatusLbl, _feedbackLbl;
        private ProgressBar _hungerBar, _thirstBar, _fatigueBar, _moraleBar;
        private readonly HBoxContainer[] _pantryRows = new HBoxContainer[MaxPantryRows];
        private readonly Label[] _pantryNameLbls = new Label[MaxPantryRows];
        private readonly ProgressBar[] _pantryBars = new ProgressBar[MaxPantryRows];
        private readonly Label[] _pantryMetaLbls = new Label[MaxPantryRows];

        private MedicalZone _selectedZone = MedicalZone.Torso;
        private Vector3 _nearestHeatPos;
        private bool _nearHeatSource;
        private string _heatSourceLabel = "NO HEAT SOURCE";
        private string _lastFeedback = "";

        public bool IsOpen => _drawer != null && GodotObject.IsInstanceValid(_drawer) && _drawer.Visible;
        public MedicalZone SelectedZone => _selectedZone;
        public string FridgeStatusSummary { get; private set; } = "";
        public string LastFeedback => _lastFeedback;

        public void Initialize(ZomberaMain host, GodotMedicalAndSurvivalSystem system, GodotCampfireCookingVfx cookingVfx)
        {
            if (host == null || system == null || _layer != null) return;
            _host = host;
            _system = system;
            _cookingVfx = cookingVfx;

            _layer = new CanvasLayer { Name = "CrimsonMedicalNeedsLayer", Layer = 8 };
            _layer.TreeExiting += ClearUiRefs;
            host.AddChild(_layer);

            BuildDrawer(_layer);
            BuildCompactAlertPill(_layer);
        }

        public void Dispose()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            ClearUiRefs();
        }

        public void Open()
        {
            if (_drawer == null || !GodotObject.IsInstanceValid(_drawer)) return;
            _drawer.Visible = true;
            if (_alertPill != null && GodotObject.IsInstanceValid(_alertPill)) _alertPill.Visible = false;
            RefreshDrawer();
        }

        public void Close()
        {
            if (_drawer != null && GodotObject.IsInstanceValid(_drawer)) _drawer.Visible = false;
        }

        public void Toggle()
        {
            if (IsOpen) Close(); else Open();
        }

        public void SelectZone(MedicalZone zone)
        {
            _selectedZone = zone;
            if (_silhouette != null) _silhouette.SelectedZone = zone;
            RefreshDrawer();
        }

        public bool HandleInput(InputEvent @event, bool isPlaying)
        {
            if (@event is not InputEventKey { Pressed: true, Echo: false } key) return false;
            if (IsOpen && key.Keycode == Key.Escape) { Close(); return true; }
            if (isPlaying && key.CtrlPressed && key.Keycode == Key.M)
            {
                Toggle();
                return true;
            }
            return false;
        }

        public void Update(float dt, Vector3 playerPos, bool isPlaying, bool hideHud)
        {
            if (_system == null) return;
            _nearHeatSource = GodotCampfireCookingVfx.TryFindNearestHeatSource(_host, playerPos, out _nearestHeatPos, out _, out _heatSourceLabel);
            FridgeStatusSummary = _system.GridPowerAvailable
                ? "G38 FRIDGE GRID: POWERED (0.10x SPOIL · 10x SHELF LIFE)"
                : "G38 FRIDGE GRID: POWER OFF (1.00x AMBIENT SPOIL!)";

            if (_layer == null || !GodotObject.IsInstanceValid(_layer)) return;
            if (!isPlaying || hideHud)
            {
                if (_alertPill != null) _alertPill.Visible = false;
                if (IsOpen && hideHud) Close();
                return;
            }

            _silhouette?.StepPulse(dt);
            if (IsOpen) { RefreshDrawer(); return; }
            UpdateCompactAlertPill();
        }

        public bool TryApplyTreatmentFromUi(MedicalItemKind item)
        {
            if (_system == null) return false;
            var ok = _system.ApplyTreatment(_selectedZone, item);
            _lastFeedback = ok
                ? $"Applied {item} to {ZoneLabels[(int)_selectedZone]}."
                : $"{item} not needed on {ZoneLabels[(int)_selectedZone]}.";
            RefreshDrawer();
            return ok;
        }

        public bool TryCookFirstRawMeat(bool forceHeat = false)
        {
            if (_system == null) return false;
            var item = FindFirstPantryItem(FoodWaterKind.RawMeat);
            if (item == null) { _lastFeedback = "No raw meat in pantry."; RefreshDrawer(); return false; }
            var ok = _system.CookFood(item, _nearHeatSource || forceHeat);
            if (ok) _cookingVfx?.NotifyCookingBurst(_nearestHeatPos, isWaterBoil: false);
            _lastFeedback = ok ? $"Cooked {item.Id} (3x kcal, safe) — aroma rising!" : "Move near an outpost campfire or fire to cook.";
            RefreshDrawer();
            return ok;
        }

        public bool TryBoilFirstDirtyWater(bool forceHeat = false)
        {
            if (_system == null) return false;
            var item = FindFirstPantryItem(FoodWaterKind.DirtyWater);
            if (item == null) { _lastFeedback = "No dirty water to purify."; RefreshDrawer(); return false; }
            var ok = _system.BoilWater(item, _nearHeatSource || forceHeat);
            if (ok) _cookingVfx?.NotifyCookingBurst(_nearestHeatPos, isWaterBoil: true);
            _lastFeedback = ok ? $"Boiled {item.Id} (purified) — steam rising!" : "Move near an outpost campfire or fire to boil water.";
            RefreshDrawer();
            return ok;
        }

        public bool TryConsumeFirstSafeItem()
        {
            if (_system == null) return false;
            FoodWaterItem pick = FindFirstPantryItem(FoodWaterKind.CookedMeat)
                ?? FindFirstPantryItem(FoodWaterKind.BoiledWater)
                ?? FindFirstPantryItem(FoodWaterKind.CannedFood)
                ?? FindFirstPantryItem(FoodWaterKind.FreshProduce);
            if (pick == null) { _lastFeedback = "No ready food/water to consume."; RefreshDrawer(); return false; }
            var ok = _system.ConsumeItem(pick);
            _lastFeedback = ok ? $"Consumed {pick.Id} ({pick.Kind})." : "Unable to consume item.";
            RefreshDrawer();
            return ok;
        }

        private FoodWaterItem FindFirstPantryItem(FoodWaterKind kind)
        {
            for (var i = 0; i < _system.Pantry.Count; i++)
                if (_system.Pantry[i].Kind == kind && !_system.Pantry[i].IsSpoiled) return _system.Pantry[i];
            return null;
        }

        private void BuildDrawer(CanvasLayer parent)
        {
            _drawer = new PanelContainer
            {
                Name = "MedicalNeedsDrawer", Visible = false,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -418, OffsetRight = 418, OffsetTop = -256, OffsetBottom = 256
            };
            _drawer.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 16, 14, leftSlashW: 4));

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 10);
            _drawer.AddChild(vbox);

            var top = new HBoxContainer();
            var title = GodotCrimsonTheme.MakeLabel("MEDICAL TRIAGE (6-ZONE)  ·  CAMPFIRE & FRIDGE STATUS", 15, GodotCrimsonTheme.Bone);
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var closeBtn = GodotCrimsonTheme.MakeCompactButton("CLOSE [ESC]", false, 11, 26);
            closeBtn.Pressed += Close;
            top.AddChild(title);
            top.AddChild(closeBtn);
            vbox.AddChild(top);
            vbox.AddChild(GodotCrimsonTheme.MakeHairline());

            var split = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            split.AddThemeConstantOverride("separation", 14);
            split.AddChild(BuildMedicalLeftPane());
            split.AddChild(GodotCrimsonTheme.MakeHairline(vertical: true));
            split.AddChild(BuildCampfireFridgeRightPane());
            vbox.AddChild(split);

            _feedbackLbl = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn);
            _feedbackLbl.Visible = false;
            vbox.AddChild(_feedbackLbl);
            parent.AddChild(_drawer);
        }

        private VBoxContainer BuildMedicalLeftPane()
        {
            var left = new VBoxContainer { CustomMinimumSize = new Vector2(390, 0) };
            left.AddThemeConstantOverride("separation", 8);

            var topRow = new HBoxContainer();
            topRow.AddThemeConstantOverride("separation", 10);
            _silhouette = new GodotMedicalSilhouetteControl();
            _silhouette.Bind(_system);
            _silhouette.ZoneSelected += SelectZone;
            topRow.AddChild(_silhouette);

            var zoneCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            zoneCol.AddThemeConstantOverride("separation", 4);
            for (var i = 0; i < GodotMedicalAndSurvivalSystem.ZoneCount; i++)
            {
                var captured = (MedicalZone)i;
                var btn = GodotCrimsonTheme.MakeCompactButton(ZoneLabels[i], i == (int)_selectedZone, 11, 30);
                btn.Alignment = HorizontalAlignment.Left;
                btn.Pressed += () => SelectZone(captured);
                _zoneBtns[i] = btn;
                zoneCol.AddChild(btn);
            }
            topRow.AddChild(zoneCol);
            left.AddChild(topRow);

            _zoneDetailLbl = GodotCrimsonTheme.MakeLabel("TORSO: 100% · CLEAR", 12, GodotCrimsonTheme.Bone);
            _vitalsLbl = GodotCrimsonTheme.MakeLabel("HEALTHY · MOVE 1.00x · MELEE 1.00x · 37.0°C", 11, GodotCrimsonTheme.Muted);
            left.AddChild(_zoneDetailLbl);
            left.AddChild(_vitalsLbl);

            var txRow1 = new HBoxContainer();
            txRow1.AddThemeConstantOverride("separation", 6);
            _bandageBtn = MakeTxBtn("BANDAGE", MedicalItemKind.Bandage, true);
            _splintBtn = MakeTxBtn("SPLINT", MedicalItemKind.Splint, false);
            _abxBtn = MakeTxBtn("ANTIBIOTICS", MedicalItemKind.Antibiotics, false);
            txRow1.AddChild(_bandageBtn); txRow1.AddChild(_splintBtn); txRow1.AddChild(_abxBtn);
            left.AddChild(txRow1);

            var txRow2 = new HBoxContainer();
            txRow2.AddThemeConstantOverride("separation", 6);
            _disinfectBtn = MakeTxBtn("DISINFECT", MedicalItemKind.Disinfectant, false);
            _painBtn = MakeTxBtn("PAINKILLERS", MedicalItemKind.Painkillers, false);
            _firstAidBtn = MakeTxBtn("FIRST AID", MedicalItemKind.FirstAidKit, false);
            txRow2.AddChild(_disinfectBtn); txRow2.AddChild(_painBtn); txRow2.AddChild(_firstAidBtn);
            left.AddChild(txRow2);

            left.AddChild(BuildNeedsBarsGrid());
            return left;
        }

        private GridContainer BuildNeedsBarsGrid()
        {
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 4);
            _hungerBar = AddNeedMiniBar(grid, "HUNGER", GodotCrimsonTheme.HungerCol);
            _thirstBar = AddNeedMiniBar(grid, "THIRST", GodotCrimsonTheme.ThirstCol);
            _fatigueBar = AddNeedMiniBar(grid, "FATIGUE", GodotCrimsonTheme.AmberWarn);
            _moraleBar = AddNeedMiniBar(grid, "MORALE", GodotCrimsonTheme.HpGood);
            return grid;
        }

        private static ProgressBar AddNeedMiniBar(GridContainer grid, string title, Color col)
        {
            var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", 2);
            box.AddChild(GodotCrimsonTheme.MakeLabel(title, 10, col));
            var bar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 80, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8) };
            box.AddChild(bar);
            grid.AddChild(box);
            return bar;
        }

        private VBoxContainer BuildCampfireFridgeRightPane()
        {
            var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            right.AddThemeConstantOverride("separation", 8);

            right.AddChild(GodotCrimsonTheme.MakeLabel("CAMPFIRE COOKING & WATER PURIFICATION", 12, GodotCrimsonTheme.AmberWarn));
            _heatStatusLbl = GodotCrimsonTheme.MakeLabel("NO HEAT SOURCE NEARBY", 11, GodotCrimsonTheme.Muted);
            right.AddChild(_heatStatusLbl);

            var cookRow = new HBoxContainer();
            cookRow.AddThemeConstantOverride("separation", 6);
            _cookBtn = GodotCrimsonTheme.MakeCompactButton("COOK MEAT (3x KCAL)", true, 11, 30);
            _cookBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _cookBtn.Pressed += () => TryCookFirstRawMeat();
            _boilBtn = GodotCrimsonTheme.MakeCompactButton("BOIL WATER", false, 11, 30);
            _boilBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _boilBtn.Pressed += () => TryBoilFirstDirtyWater();
            cookRow.AddChild(_cookBtn); cookRow.AddChild(_boilBtn);
            right.AddChild(cookRow);

            var campRow = new HBoxContainer();
            campRow.AddThemeConstantOverride("separation", 6);
            _eatBtn = GodotCrimsonTheme.MakeCompactButton("EAT / DRINK READY", false, 11, 28);
            _eatBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _eatBtn.Pressed += () => TryConsumeFirstSafeItem();
            _restBtn = GodotCrimsonTheme.MakeCompactButton("SHELTERED REST (2H)", false, 11, 28);
            _restBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _restBtn.Pressed += () => { _system?.SleepRest(2f, sheltered: true); _lastFeedback = "Rested 2h — fatigue & warmth restored."; RefreshDrawer(); };
            campRow.AddChild(_eatBtn); campRow.AddChild(_restBtn);
            right.AddChild(campRow);

            right.AddChild(GodotCrimsonTheme.MakeHairline());

            _fridgeBanner = new PanelContainer();
            _fridgeStatusLbl = GodotCrimsonTheme.MakeLabel("G38 FRIDGE GRID: POWERED", 11, GodotCrimsonTheme.HpGood);
            _fridgeBanner.AddChild(_fridgeStatusLbl);
            right.AddChild(_fridgeBanner);

            for (var i = 0; i < MaxPantryRows; i++)
            {
                var row = new HBoxContainer { Visible = false };
                row.AddThemeConstantOverride("separation", 6);
                var nameLbl = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.Bone);
                nameLbl.CustomMinimumSize = new Vector2(148, 0);
                var bar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(88, 9) };
                bar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                bar.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                var meta = GodotCrimsonTheme.MakeLabel("", 10, GodotCrimsonTheme.Muted, HorizontalAlignment.Right);
                meta.CustomMinimumSize = new Vector2(96, 0);
                row.AddChild(nameLbl); row.AddChild(bar); row.AddChild(meta);
                _pantryRows[i] = row; _pantryNameLbls[i] = nameLbl; _pantryBars[i] = bar; _pantryMetaLbls[i] = meta;
                right.AddChild(row);
            }
            return right;
        }

        private Button MakeTxBtn(string label, MedicalItemKind kind, bool primary)
        {
            var btn = GodotCrimsonTheme.MakeCompactButton(label, primary, 11, 28);
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            btn.Pressed += () => TryApplyTreatmentFromUi(kind);
            return btn;
        }

        private void BuildCompactAlertPill(CanvasLayer parent)
        {
            _alertPill = new PanelContainer
            {
                Name = "MedicalAlertPill", Visible = false,
                AnchorLeft = 0.0f, AnchorRight = 0.0f, AnchorTop = 1.0f, AnchorBottom = 1.0f,
                OffsetLeft = 18, OffsetRight = 312, OffsetTop = -124, OffsetBottom = -90
            };
            _alertPill.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 8, 4, leftSlashW: 3));
            _alertBtn = GodotCrimsonTheme.MakeCompactButton("[CTRL+M] MEDICAL / CAMPFIRE", false, 11, 26);
            _alertBtn.Pressed += Open;
            _alertPill.AddChild(_alertBtn);
            parent.AddChild(_alertPill);
        }

        private void UpdateCompactAlertPill()
        {
            if (_alertPill == null || !GodotObject.IsInstanceValid(_alertPill) || _system == null) return;
            var issue = FindFirstActiveMedicalAlert();
            var show = !string.IsNullOrEmpty(issue) || _nearHeatSource;
            _alertPill.Visible = show;
            if (!show) return;
            _alertBtn.Text = !string.IsNullOrEmpty(issue)
                ? $"[CTRL+M] {issue}"
                : $"[CTRL+M] {_heatSourceLabel} · COOK/BOIL";
        }

        private string FindFirstActiveMedicalAlert()
        {
            for (var i = 0; i < GodotMedicalAndSurvivalSystem.ZoneCount; i++)
            {
                var z = _system.Zones[i];
                var tag = GodotMedicalSilhouetteControl.FormatCompactConditionTag(z);
                if (!string.IsNullOrEmpty(tag) && tag != "BND" && tag != "SPL" && tag != "ABX")
                    return $"{ZoneLabels[i]} {tag} ({z.Hp:F0}%)";
            }
            if (_system.IsHypothermic) return $"HYPOTHERMIA ({_system.Needs.BodyTempC:F1}°C)";
            if (_system.Needs.FoodPoisoningSec > 0f) return "FOOD POISONING";
            return "";
        }

        private void RefreshDrawer()
        {
            if (_drawer == null || !GodotObject.IsInstanceValid(_drawer) || _system == null) return;
            for (var i = 0; i < GodotMedicalAndSurvivalSystem.ZoneCount; i++)
            {
                var z = _system.Zones[i];
                var tag = GodotMedicalSilhouetteControl.FormatCompactConditionTag(z);
                var suffix = string.IsNullOrEmpty(tag) ? "OK" : tag;
                _zoneBtns[i].Text = $"{ZoneLabels[i]}  {z.Hp:F0}%  [{suffix}]";
                GodotCrimsonTheme.ApplyButtonTheme(_zoneBtns[i], i == (int)_selectedZone, 11, 8, 4);
            }

            var sel = _system.GetZone(_selectedZone);
            var condStr = sel.Conditions == MedicalCondition.None ? "CLEAR" : sel.Conditions.ToString().ToUpperInvariant();
            var infStr = sel.InfectionProgress > 0f ? $" · INF {sel.InfectionProgress:F0}%" : "";
            _zoneDetailLbl.Text = $"{ZoneLabels[(int)_selectedZone]}: {sel.Hp:F0}% HP · {condStr}{infStr}";
            _zoneDetailLbl.AddThemeColorOverride("font_color", GodotMedicalSilhouetteControl.ResolveZoneColor(sel));

            var n = _system.Needs;
            _vitalsLbl.Text = $"{_system.CurrentHealthState.ToString().ToUpperInvariant()} · BLOOD {_system.Vitals.Blood:F0}% · MOVE {_system.MoveSpeedMultiplier:F2}x · MELEE {_system.MeleeSpeedMultiplier:F2}x · {n.BodyTempC:F1}°C";
            _hungerBar.Value = n.Hunger; _thirstBar.Value = n.Thirst; _fatigueBar.Value = n.Fatigue; _moraleBar.Value = n.Morale;

            _heatStatusLbl.Text = _nearHeatSource ? $"HEAT ACTIVE: {_heatSourceLabel}" : "NO HEAT SOURCE — MOVE WITHIN 9.5m OF CAMPFIRE";
            _heatStatusLbl.AddThemeColorOverride("font_color", _nearHeatSource ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.Muted);

            var powerOn = _system.GridPowerAvailable;
            var pCol = powerOn ? GodotCrimsonTheme.HpGood : GodotCrimsonTheme.CrimsonBright;
            _fridgeStatusLbl.Text = FridgeStatusSummary;
            _fridgeStatusLbl.AddThemeColorOverride("font_color", pCol);
            _fridgeBanner.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, pCol, 1, 2, 8, 5, leftSlashW: 3));

            for (var i = 0; i < MaxPantryRows; i++)
            {
                var has = i < _system.Pantry.Count;
                _pantryRows[i].Visible = has;
                if (!has) continue;
                var item = _system.Pantry[i];
                var locTag = item.IsRefrigerated ? "[FRIDGE]" : "[PANTRY]";
                _pantryNameLbls[i].Text = $"{item.Kind} {locTag}";
                _pantryBars[i].Value = item.Freshness * 100f;
                var rate = item.AmbientSpoilPerHour() * ((item.IsRefrigerated && powerOn) ? GodotMedicalAndSurvivalSystem.PoweredFridgeSpoilMultiplier : 1f);
                _pantryMetaLbls[i].Text = item.IsSpoiled ? "SPOILED" : (rate > 0.0001f ? $"{item.Freshness * 100f:F0}% ({item.Freshness / rate:F0}h)" : "STABLE");
                _pantryMetaLbls[i].AddThemeColorOverride("font_color", item.IsSpoiled ? GodotCrimsonTheme.CrimsonBright : item.Freshness < 0.35f ? GodotCrimsonTheme.AmberWarn : GodotCrimsonTheme.HpGood);
            }

            _feedbackLbl.Visible = !string.IsNullOrWhiteSpace(_lastFeedback);
            _feedbackLbl.Text = _lastFeedback;
            _silhouette?.QueueRedraw();
        }

        private void ClearUiRefs()
        {
            _layer = null; _drawer = null; _alertPill = null; _silhouette = null;
        }
    }
}
