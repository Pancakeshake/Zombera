// GodotCrimsonUiController.cs — Crimson Containment styled Godot Control HUD & F1-F8
// modal drawers: #0E1014 slate panels, #C02933 crimson borders, #E6EAF0 crisp text,
// #8E99A8 muted telemetry, sharp 2-4 px corners, flush bottom hotbar & live Playtest data.

using System;
using System.Text;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class GodotCrimsonUiController
    {
        private static readonly Color SlateBg = new(0.055f, 0.063f, 0.078f, 0.92f);       // #0E1014
        private static readonly Color DeepBg = new(0.035f, 0.031f, 0.039f, 0.95f);        // #09080A
        private static readonly Color CrimsonBorder = new(0.753f, 0.161f, 0.200f, 0.96f); // #C02933
        private static readonly Color CrimsonFill = new(0.753f, 0.161f, 0.200f, 0.88f);
        private static readonly Color Hairline = new(0.28f, 0.31f, 0.36f, 0.72f);
        private static readonly Color CrispText = new(0.902f, 0.918f, 0.941f, 1.0f);      // #E6EAF0
        private static readonly Color MutedText = new(0.557f, 0.600f, 0.659f, 1.0f);      // #8E99A8
        private static readonly Color HpGoodCol = new(0.224f, 0.659f, 0.412f, 1.0f);
        private static readonly Color StaminaCol = new(0.306f, 0.659f, 0.871f, 1.0f);
        private static readonly Color HungerCol = new(0.851f, 0.608f, 0.169f, 1.0f);
        private static readonly Color ThirstCol = new(0.220f, 0.741f, 0.973f, 1.0f);

        private static readonly string[] DrawerShortLabels =
            { "F1 INV", "F2 CRAFT", "F3 SQUAD", "F4 BUILD", "F5 MAP", "F6 FACT", "F7 OUTBRK", "F8 PERF" };

        private static readonly string[] DrawerTitles =
        {
            "F1 // FIELD INVENTORY & LOADOUT", "F2 // CRAFTING PRODUCTION LEDGER",
            "F3 // SQUAD ROSTER & TACTICS", "F4 // BASE BUILDING & POWER GRID",
            "F5 // WORLD SECTOR ATLAS & INTEL", "F6 // FACTIONS, ECONOMY & WANTED",
            "F7 // OUTBREAK STAGE & HORDE MONITOR", "F8 // ENGINE, JOLT & NAV TELEMETRY"
        };

        private static readonly string[] DefaultHotbar =
            { "[1] Knife", "[2] Sidearm", "[3] Rifle", "[4] Bandage", "[5] Ration" };

        private readonly StringBuilder _sb = new(1024);
        private readonly Button[] _hotbarBtns = new Button[5];
        private readonly Button[] _drawerBtns = new Button[8];

        private CanvasLayer _layer;
        private Control _root;
        private PanelContainer _drawerPanel;
        private Label _drawerTitle;
        private Label _drawerBody;
        private Label _toastLabel;
        private Label _outbreakPill;
        private Button _buildBtn;
        private Button _camBtn;
        private ProgressBar _hpBar, _staBar, _foodBar, _waterBar;
        private StyleBoxFlat _btnNormal, _btnActive, _hpGoodFill, _hpLowFill;

        private int _activePanel = -1;
        private int _selectedSlot;

        public event Action BuildModeToggled;
        public event Action CameraModeToggled;
        public event Action<int> HotbarSlotSelected;
        public event Action<string> ActionRequested;

        public int ActivePanelIndex => _activePanel;

        public void Initialize(Node parent)
        {
            _btnNormal = MakeBox(DeepBg, Hairline, 1, 2, 8, 4);
            _btnActive = MakeBox(CrimsonFill, CrimsonBorder, 2, 2, 8, 4);
            _hpGoodFill = MakeFill(HpGoodCol);
            _hpLowFill = MakeFill(CrimsonBorder);

            _layer = new CanvasLayer { Name = "CrimsonContainmentUi", Layer = 2 };
            parent.AddChild(_layer);

            _root = new Control { Name = "CrimsonRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(_root);

            BuildFlushBottomBar(_root);
            BuildModalDrawer(_root);
            SelectHotbarSlot(0);
        }

        public void SetVisible(bool visible) { if (_layer != null) _layer.Visible = visible; }

        public void TogglePanel(int index)
        {
            if (index < 0 || index >= _drawerBtns.Length) return;
            _activePanel = _activePanel == index ? -1 : index;
            SyncDrawerVisibility();
        }

        public void ClosePanel()
        {
            if (_activePanel < 0) return;
            _activePanel = -1;
            SyncDrawerVisibility();
        }

        public void SelectHotbarSlot(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= _hotbarBtns.Length) return;
            _selectedSlot = slotIdx;
            for (var i = 0; i < _hotbarBtns.Length; i++)
                ApplyBtnState(_hotbarBtns[i], i == _selectedSlot);
        }

        public void Refresh(
            GameSimFrame frame, PlaytestStateSnapshot playtest, GodotPhysicsAndNavSystem physNav,
            bool buildMode, bool followCamera, string toast)
        {
            if (_root == null) return;
            RefreshVitalsAndPills(frame, playtest, buildMode, followCamera, toast);
            RefreshHotbarLabels(playtest);

            if (_activePanel >= 0 && _drawerBody != null)
            {
                _sb.Clear();
                PopulateDrawerText(_activePanel, frame, playtest, physNav);
                _drawerBody.Text = _sb.ToString();
            }
        }

        private void BuildFlushBottomBar(Control root)
        {
            var bar = new PanelContainer
            {
                Name = "FlushBottomBar",
                AnchorLeft = 0f, AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetTop = -84f, OffsetBottom = 0f
            };
            bar.AddThemeStyleboxOverride("panel", MakeBox(SlateBg, CrimsonBorder, 2, 0, 12, 6));
            root.AddChild(bar);

            var outer = new VBoxContainer();
            outer.AddThemeConstantOverride("separation", 4);
            bar.AddChild(outer);

            var top = new HBoxContainer();
            top.AddThemeConstantOverride("separation", 10);
            outer.AddChild(top);

            _outbreakPill = MakeLabel("DAY 1 · INCIPIENT", 12, CrispText);
            var pill = new PanelContainer();
            pill.AddThemeStyleboxOverride("panel", MakeBox(DeepBg, CrimsonBorder, 1, 2, 8, 2));
            pill.AddChild(_outbreakPill);
            top.AddChild(pill);

            _toastLabel = MakeLabel("Ready", 12, MutedText);
            _toastLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            top.AddChild(_toastLabel);

            _camBtn = MakeBtn("[V] RTS CAM", 11, () => CameraModeToggled?.Invoke());
            _buildBtn = MakeBtn("[B] BUILD", 11, () => BuildModeToggled?.Invoke());
            top.AddChild(_camBtn);
            top.AddChild(_buildBtn);

            var mainRow = new HBoxContainer();
            mainRow.AddThemeConstantOverride("separation", 12);
            outer.AddChild(mainRow);

            BuildVitalsStrip(mainRow);
            BuildButtonStrip(mainRow, _hotbarBtns, DefaultHotbar, 12, true, idx => HotbarSlotSelected?.Invoke(idx));
            BuildButtonStrip(mainRow, _drawerBtns, DrawerShortLabels, 11, false, TogglePanel);
        }

        private void BuildVitalsStrip(HBoxContainer parent)
        {
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 8);
            grid.AddThemeConstantOverride("v_separation", 3);
            parent.AddChild(grid);

            _hpBar = AddVitalBar(grid, "HP", HpGoodCol, 100f);
            _staBar = AddVitalBar(grid, "STA", StaminaCol, 100f);
            _foodBar = AddVitalBar(grid, "FOOD", HungerCol, 80f);
            _waterBar = AddVitalBar(grid, "H2O", ThirstCol, 92f);
        }

        private ProgressBar AddVitalBar(GridContainer grid, string tag, Color fill, float initial)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            var lbl = MakeLabel(tag, 11, MutedText);
            lbl.CustomMinimumSize = new Vector2(34f, 0f);
            var bar = new ProgressBar
            {
                MinValue = 0, MaxValue = 100, Value = initial, ShowPercentage = false,
                CustomMinimumSize = new Vector2(82f, 12f)
            };
            bar.AddThemeStyleboxOverride("background", MakeBox(DeepBg, Hairline, 1, 2, 0, 0));
            bar.AddThemeStyleboxOverride("fill", MakeFill(fill));
            row.AddChild(lbl);
            row.AddChild(bar);
            grid.AddChild(row);
            return bar;
        }

        private void BuildButtonStrip(
            HBoxContainer parent, Button[] target, string[] labels, int fontSize, bool expand, Action<int> onClick)
        {
            var strip = new HBoxContainer();
            if (expand) strip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            strip.AddThemeConstantOverride("separation", 4);
            parent.AddChild(strip);

            for (var i = 0; i < target.Length; i++)
            {
                var idx = i;
                var btn = MakeBtn(labels[i], fontSize, () => onClick(idx));
                if (expand) btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                strip.AddChild(btn);
                target[i] = btn;
            }
        }

        private void BuildModalDrawer(Control root)
        {
            _drawerPanel = new PanelContainer
            {
                Name = "CrimsonDrawerModal", Visible = false,
                AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -580f, OffsetRight = -16f, OffsetTop = -470f, OffsetBottom = -94f
            };
            _drawerPanel.AddThemeStyleboxOverride("panel", MakeBox(SlateBg, CrimsonBorder, 2, 3, 14, 10));
            root.AddChild(_drawerPanel);

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 8);
            _drawerPanel.AddChild(vbox);

            var header = new HBoxContainer();
            vbox.AddChild(header);
            _drawerTitle = MakeLabel(DrawerTitles[0], 14, CrimsonBorder);
            _drawerTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            header.AddChild(_drawerTitle);
            header.AddChild(MakeBtn("CLOSE [ESC]", 11, ClosePanel));

            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            vbox.AddChild(scroll);

            _drawerBody = MakeLabel("", 12, CrispText);
            _drawerBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _drawerBody.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            scroll.AddChild(_drawerBody);

            var actions = new HBoxContainer();
            actions.AddThemeConstantOverride("separation", 6);
            vbox.AddChild(actions);
            actions.AddChild(MakeBtn("MELEE [SPACE]", 11, () => ActionRequested?.Invoke("combat.melee")));
            actions.AddChild(MakeBtn("LOOT [F]", 11, () => ActionRequested?.Invoke("inventory.loot")));
            actions.AddChild(MakeBtn("BANDAGE", 11, () => ActionRequested?.Invoke("health.heal")));
            actions.AddChild(MakeBtn("BUILD [B]", 11, () => BuildModeToggled?.Invoke()));
        }

        private void SyncDrawerVisibility()
        {
            var open = _activePanel >= 0;
            if (_drawerPanel != null) _drawerPanel.Visible = open;
            if (open && _drawerTitle != null) _drawerTitle.Text = DrawerTitles[_activePanel];
            for (var i = 0; i < _drawerBtns.Length; i++)
                ApplyBtnState(_drawerBtns[i], i == _activePanel);
        }

        private void RefreshVitalsAndPills(
            GameSimFrame frame, PlaytestStateSnapshot pt, bool buildMode, bool followCamera, string toast)
        {
            var hp = pt?.Health != null ? Math.Clamp(pt.Health.Hp, 0f, 100f) : 100f;
            if (_hpBar != null) { _hpBar.Value = hp; _hpBar.AddThemeStyleboxOverride("fill", hp < 35f ? _hpLowFill : _hpGoodFill); }
            if (_staBar != null) _staBar.Value = pt?.Combat != null ? Math.Clamp(pt.Combat.Stamina, 0f, 100f) : 100f;
            if (_foodBar != null) _foodBar.Value = pt?.Needs != null ? Math.Clamp(pt.Needs.FedKcal / 20f, 0f, 100f) : 80f;
            if (_waterBar != null) _waterBar.Value = pt?.Needs != null ? Math.Clamp(pt.Needs.Hydration * 100f, 0f, 100f) : 92f;

            if (_outbreakPill != null) _outbreakPill.Text = $"DAY {frame?.DayNumber ?? 1} · {(frame?.OutbreakPhase ?? "incipient").ToUpperInvariant()}";
            if (_toastLabel != null && !string.IsNullOrEmpty(toast)) _toastLabel.Text = toast;
            ApplyBtnState(_buildBtn, buildMode);
            if (_camBtn != null) { _camBtn.Text = followCamera ? "[V] FOLLOW" : "[V] RTS CAM"; ApplyBtnState(_camBtn, followCamera); }
        }

        private void RefreshHotbarLabels(PlaytestStateSnapshot pt)
        {
            var items = pt?.Inventory?.Items;
            for (var i = 0; i < _hotbarBtns.Length; i++)
            {
                var text = items != null && i < items.Count ? $"[{i + 1}] {items[i].DisplayName}" : DefaultHotbar[i];
                if (_hotbarBtns[i].Text != text) _hotbarBtns[i].Text = text;
            }
        }

        private void PopulateDrawerText(int idx, GameSimFrame frame, PlaytestStateSnapshot pt, GodotPhysicsAndNavSystem physNav)
        {
            switch (idx)
            {
                case 0: WriteInventoryDrawer(pt); break;
                case 1: WriteCraftingDrawer(pt); break;
                case 2: WriteSquadDrawer(frame, pt); break;
                case 3: WriteBaseDrawer(pt, physNav); break;
                case 4: WriteWorldMapDrawer(frame); break;
                case 5: WriteFactionsDrawer(pt); break;
                case 6: WriteOutbreakDrawer(frame); break;
                default: WritePerfDrawer(frame, physNav); break;
            }
        }

        private void WriteInventoryDrawer(PlaytestStateSnapshot pt)
        {
            if (pt?.Inventory == null) { _sb.Append("Inventory loading..."); return; }
            var inv = pt.Inventory;
            _sb.AppendLine($"Carry: {inv.UsedWeightKg:F1}/{inv.LimitWeightKg:F0} kg ({inv.CarryBand})  |  Cash: ${inv.Cash}");
            _sb.AppendLine($"Weapon: {pt.Combat?.EquippedWeaponName ?? "Unarmed"} ({pt.Combat?.MagRounds ?? 0}/{pt.Combat?.MagCapacity ?? 0})\n");
            for (var i = 0; i < inv.Items.Count && i < 12; i++)
            {
                var it = inv.Items[i];
                var eq = string.IsNullOrEmpty(it.EquippedSlot) ? "" : $" [{it.EquippedSlot}]";
                _sb.AppendLine($"- {it.DisplayName} x{it.Quantity} ({it.TotalWeightKg:F1} kg){eq}");
            }
            _sb.AppendLine($"\nNearby ({inv.NearbyContainerLabel}): {inv.NearbyLoot.Count} item(s) — press [F] to loot.");
        }

        private void WriteCraftingDrawer(PlaytestStateSnapshot pt)
        {
            if (pt?.Crafting == null) { _sb.Append("Crafting ledger loading..."); return; }
            var c = pt.Crafting;
            _sb.AppendLine($"Station: {c.ActiveStation}  |  Recipes: {c.TotalRecipes}  |  Crafted: {c.CraftedCount}\n");
            for (var i = 0; i < c.FeaturedRecipes.Count && i < 10; i++)
            {
                var r = c.FeaturedRecipes[i];
                _sb.AppendLine($"- {r.DisplayName} ({r.Station}) {(r.CanCraft ? "[READY]" : $"[{r.MissingReason}]")}");
            }
        }

        private void WriteSquadDrawer(GameSimFrame frame, PlaytestStateSnapshot pt)
        {
            _sb.AppendLine($"Formation: {frame?.SquadFormation ?? "Wedge"}  |  Operators: {frame?.Squad?.Count ?? 0}");
            _sb.AppendLine($"Leader HP: {pt?.Health?.Hp ?? 100f:F0}/{pt?.Health?.MaxHp ?? 100f:F0} ({pt?.Health?.HealthState ?? "Healthy"})\n");
            var squad = frame?.Squad;
            if (squad == null || squad.Count == 0) { _sb.AppendLine("No additional squad operators deployed."); return; }
            for (var i = 0; i < squad.Count && i < 10; i++)
                _sb.AppendLine($"- {squad[i].Name} | HP {squad[i].Health:F0} | {squad[i].Order ?? "Follow"} ({squad[i].Intent ?? "Hold"})");
        }

        private void WriteBaseDrawer(PlaytestStateSnapshot pt, GodotPhysicsAndNavSystem physNav)
        {
            var b = pt?.Base;
            _sb.AppendLine($"Catalog: {b?.CatalogPieceCount ?? 0} pcs  |  Placed: {b?.PlacedPieces.Count ?? 0}");
            _sb.AppendLine($"Power: {b?.PowerProducedWatts ?? 0f:F0} W / {b?.PowerDemandWatts ?? 0f:F0} W  |  Farms: {b?.FarmPlots.Count ?? 0}  |  Fires: {b?.Fires.Count ?? 0}");
            _sb.AppendLine($"Nav Carved Obstacles: {physNav?.DynamicObstacleCount ?? 0}  |  Multi-Storey Links: {physNav?.StairLinkCount ?? 0}");
            _sb.AppendLine("\n[B] Ghost Preview | [R] Rotate 45 deg | [Tab] Cycle Piece | LMB Place");
        }

        private void WriteWorldMapDrawer(GameSimFrame frame)
        {
            var st = frame?.Stats;
            _sb.AppendLine($"Sector: {frame?.SettlementName ?? "Pacific Sector"}  |  Seed: {frame?.SeedId ?? "seed"}");
            _sb.AppendLine($"Clock: Day {frame?.DayNumber ?? 1} {frame?.ClockText ?? "08:30"} ({frame?.DayPhase ?? "Day"})");
            _sb.AppendLine($"Buildings: {st?.TotalBuildings ?? 0}  |  Households: {st?.TotalHouseholds ?? 0}  |  Residents: {st?.TotalResidents ?? 0}");
            _sb.AppendLine($"Traffic: {st?.CarsActive ?? 0} cars  |  Peds: {st?.PedsActive ?? 0}  |  Doors Intact: {frame?.DoorsIntact ?? 0}");
        }

        private void WriteFactionsDrawer(PlaytestStateSnapshot pt)
        {
            var m = pt?.WorldMeta;
            if (m == null) { _sb.Append("Faction dossier loading..."); return; }
            _sb.AppendLine($"Wanted: {m.WantedStars}* (Heat {m.WantedHeat})  |  Dispatch: {m.WantedDispatchSummary}");
            _sb.AppendLine($"Prison: {m.PrisonStatus}  |  Trader Cash: ${m.TraderCash}  |  Vehicle: {m.VehicleSummary}\n");
            foreach (var kv in m.FactionStandings) _sb.AppendLine($"- {kv.Key}: Standing {kv.Value}");
        }

        private void WriteOutbreakDrawer(GameSimFrame frame)
        {
            _sb.AppendLine($"Outbreak Stage: {(frame?.OutbreakPhase ?? "incipient").ToUpperInvariant()} ({(frame?.Outbreak ?? 0f) * 100f:F0}%)");
            _sb.AppendLine($"Zombies: {frame?.ZombiesActive ?? 0} (Real {frame?.ZombiesReal ?? 0} / Proxy {frame?.ZombiesProxy ?? 0})");
            _sb.AppendLine($"Pending Turns: {frame?.PendingTurns ?? 0}  |  Turned: {frame?.TotalTurned ?? 0}  |  Doors Breached: {frame?.DoorsBreached ?? 0}");
        }

        private void WritePerfDrawer(GameSimFrame frame, GodotPhysicsAndNavSystem physNav)
        {
            var draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            var vramMb = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / (1024.0 * 1024.0);
            _sb.AppendLine($"FPS: {Engine.GetFramesPerSecond():F0}  |  Sim Step: {frame?.StepMs ?? 0.0:F2} ms  |  Tick: {frame?.FixedTick ?? 0}");
            _sb.AppendLine($"Draw Calls: {draws}  |  VRAM: {vramMb:F1} MB");
            _sb.AppendLine($"Jolt Colliders: {physNav?.JoltColliderCount ?? 0}  |  Nav Bake: {physNav?.LastNavBakeMs ?? 0.0:F2} ms");
            _sb.AppendLine($"Dynamic Obstacles: {physNav?.DynamicObstacleCount ?? 0}  |  Stair Links: {physNav?.StairLinkCount ?? 0}");
        }

        private Button MakeBtn(string text, int fontSize, Action onPress)
        {
            var btn = new Button { Text = text };
            btn.AddThemeFontSizeOverride("font_size", fontSize);
            btn.AddThemeColorOverride("font_color", CrispText);
            btn.AddThemeStyleboxOverride("normal", _btnNormal);
            btn.AddThemeStyleboxOverride("hover", _btnActive);
            btn.AddThemeStyleboxOverride("pressed", _btnActive);
            btn.Pressed += onPress;
            return btn;
        }

        private void ApplyBtnState(Button btn, bool active)
        {
            if (btn != null) btn.AddThemeStyleboxOverride("normal", active ? _btnActive : _btnNormal);
        }

        private static Label MakeLabel(string text, int fontSize, Color color)
        {
            var lbl = new Label { Text = text };
            lbl.AddThemeFontSizeOverride("font_size", fontSize);
            lbl.AddThemeColorOverride("font_color", color);
            return lbl;
        }

        private static StyleBoxFlat MakeBox(Color bg, Color border, int bw, int radius, int px, int py) => new()
        {
            BgColor = bg, BorderColor = border,
            BorderWidthLeft = bw, BorderWidthTop = bw, BorderWidthRight = bw, BorderWidthBottom = bw,
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
            ContentMarginLeft = px, ContentMarginRight = px, ContentMarginTop = py, ContentMarginBottom = py
        };

        private static StyleBoxFlat MakeFill(Color color) => new()
        {
            BgColor = color, CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2,
            CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2
        };
    }
}
