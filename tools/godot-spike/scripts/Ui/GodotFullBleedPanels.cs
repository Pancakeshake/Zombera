// GodotFullBleedPanels.cs — Production edge-to-edge F1-F8 & Trade/Loot Crimson Containment
// panels filling 100% width/height between Flush Top Command Bar and Bottom Squad Deck.
// Mirrors docs/agents/ui-toolkit-crimson.md §1.4 with live Tier-1 PlaytestHost & GodotSeedMapControl.

using System;
using System.Text;
using Godot;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels : Control
    {
        private static readonly string[] PanelTitles =
        {
            "F1 // SQUAD — OPERATOR DOSSIER & 22 STATS", "F2 // INVENTORY — PAPERDOLL & 6x5 PACK",
            "F3 // CRAFTING — PRODUCTION LEDGER", "F4 // WORLD MAP — DEEP-ZOOM SECTOR ATLAS",
            "F5 // MISSIONS — OPERATIONS & BASE SYSTEMS", "F6 // FORMATIONS — TACTICAL SANDTABLE",
            "F7 // JOBS — 11-COL MATRIX & 24H SHIFTS", "F8 // FACTIONS — DIPLOMACY & WANTED",
            "TRADE / LOOT — DUAL 4x3 EXCHANGE"
        };
        private static readonly string[] PaperdollSlots = { "Head", "Torso", "Hands", "Legs", "Feet", "Primary", "Sidearm", "Back" };
        private static readonly string[] FormNames = { "DEF", "SPR", "WDG", "CIR", "SPW" };
        private static readonly string[] FormIcons = { "form-def.svg", "form-spr.svg", "form-wdg.svg", "form-cir.svg", "form-spw.svg" };
        private static readonly string[] JobCols = { "Guard", "Medic", "Build", "Craft", "Loot", "Farm", "Cook", "Repair", "Haul", "Scout" };
        private static readonly string[] Factions = { "Government", "Ironhaven", "Raiders", "Scavengers", "Free Traders" };
        private static readonly string[] Skills = { "Firearms", "Melee", "Defense", "Medical", "Crafting", "Engineering", "Stealth", "Scavenging" };
        private static readonly string[] Missions =
            { "STAGE I — Secure Perimeter", "STAGE II — Power & Water Grid", "STAGE III — Clinic Supply Run", "CONTRACT — Clear Commercial Block", "CONTRACT — Free Trade Corridor" };
        private static readonly string[] MissionBriefs =
        {
            "Reinforce entry chokepoints around the household safehouse and hold off Stage I infected probes.",
            "Restore backup generator fuel and rain-catch water filtration before Stage II grid brownouts.",
            "Breach the neighborhood clinic interior, secure triage medkits, and extract before dusk.",
            "Sweep the corner-shop commercial strip to reopen local barter lines and claim rooftop salvage.",
            "Escort Free Trader couriers along the arterial bypass to unlock Tier-2 ammunition stock."
        };

        private readonly Control[] _views = new Control[9];
        private readonly StringBuilder _sb = new(512);
        private readonly Button[] _squadBtns = new Button[4], _invBtns = new Button[30], _offerBtns = new Button[12], _stockBtns = new Button[12];
        private readonly Button[] _craftCatBtns = new Button[5], _craftRows = new Button[8], _mapStyleBtns = new Button[3], _siteBtns = new Button[6];
        private readonly Button[] _formBtns = new Button[5], _factionBtns = new Button[5], _missionBtns = new Button[5];
        private readonly Button[] _spacingBtns = new Button[3], _facingBtns = new Button[3], _doctrineBtns = new Button[3];
        private readonly Button[,] _jobBtns = new Button[4, 10];
        private readonly Button[] _shiftBtns = new Button[24];
        private readonly Label[] _paperVals = new Label[8];
        private readonly int[,] _jobPri = new int[4, 10];
        private readonly int[] _shifts = new int[24];

        private string _repoRoot = @"A:\Zombera", _seedId = "seed-1", _pinInfo = "Westbridge Suburbs";
        private GodotNewWorldConfig _config = new();
        private PlaytestStateSnapshot _lastPlaytest;
        private bool _stateInitialized;
        private int _activeIndex = -1, _selSquad, _selItem, _selRecipe, _selCraftCat, _selMission, _selFaction;
        private int _selForm = 2, _spacing = 1, _facing = 1, _doctrine = 1;
        private Label _hdrTitle, _squadStats, _squadSkills, _invInsp, _craftDet, _mapIntel, _missionLbl, _factionLbl, _tradeCash;
        private Label _formStatusLbl, _jobsStatusLbl;
        private TextureRect _squadPort;
        private GodotSeedMapControl _seedMap;
        private GodotOutbreakMapOverlay _outbreakOverlay;
        private GodotOutbreakHeatmapBridge _outbreakBridge;
        private Button _heatmapToggleBtn;
        private FormationSandtable _sandtable;
        private ProgressBar _factionBar;
        private StyleBoxFlat _standBg, _standAllyFill, _standNeutralFill, _standHostileFill;

        public event Action CloseRequested;
        public event Action<string> ActionRequested;
        public event Action<string> StatusToastRequested;
        public int ActiveIndex => _activeIndex;

        public void Initialize(string repoRoot, string seedId, GodotNewWorldConfig config)
        {
            _repoRoot = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            _seedId = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId;
            _config = config ?? new GodotNewWorldConfig();
            if (!_stateInitialized)
            {
                _stateInitialized = true;
                for (var r = 0; r < 4; r++) for (var c = 0; c < 10; c++) _jobPri[r, c] = ((r + c) % 4) + 1;
                for (var h = 0; h < 24; h++) _shifts[h] = h < 6 ? 3 : h < 18 ? 1 : h < 21 ? 2 : 0;
            }
            if (_hdrTitle == null) return;
            _seedMap?.LoadSeed(_repoRoot, _seedId);
            SyncSiteIndex();
            RefreshStaticSelections();
        }

        public void SetDeckClearance(float bottomPx) => OffsetBottom = -(bottomPx + 2f);
        public void BindOutbreakHeatmap(GodotOutbreakHeatmapBridge bridge) { _outbreakBridge = bridge; _outbreakOverlay?.Bind(_seedMap, bridge); }

        public void ShowPanel(int panelIndex)
        {
            if (_hdrTitle == null && panelIndex >= 0 && panelIndex < _views.Length)
            {
                BuildShell();
                if (_outbreakBridge != null) _outbreakOverlay?.Bind(_seedMap, _outbreakBridge);
                SyncSiteIndex();
                SyncTacticalControlsFromState();
            }
            _activeIndex = panelIndex >= 0 && panelIndex < _views.Length ? panelIndex : -1;
            Visible = _activeIndex >= 0;
            if (!Visible || _hdrTitle == null) return;
            _hdrTitle.Text = PanelTitles[_activeIndex];
            for (var i = 0; i < _views.Length; i++) if (_views[i] != null) _views[i].Visible = i == _activeIndex;
            RefreshStaticSelections();
        }

        public void RefreshLiveTelemetry(GameSimFrame frame, PlaytestStateSnapshot playtest, int joltColliders, double navBakeMs)
        {
            _lastPlaytest = playtest;
            if (_activeIndex < 0 || !Visible) return;
            switch (_activeIndex)
            {
                case 0: RefreshSquad(frame, playtest); break;
                case 1: RefreshInventory(playtest); break;
                case 2: RefreshCrafting(playtest); break;
                case 3: RefreshWorldMap(frame, joltColliders, navBakeMs); break;
                case 4: RefreshMissions(frame, playtest); break;
                case 7: RefreshFactions(playtest); break;
                case 8: RefreshTrade(playtest); break;
            }
        }

        private void BuildShell()
        {
            Name = "FullBleedPanelsHost"; AnchorLeft = 0f; AnchorRight = 1f; AnchorTop = 0f; AnchorBottom = 1f;
            OffsetTop = 44f; OffsetBottom = -114f; Visible = false;
            var frame = new PanelContainer(); frame.SetAnchorsPreset(LayoutPreset.FullRect);
            frame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Crimson, 1, 0, 14, 10)); AddChild(frame);
            var root = new VBoxContainer(); root.AddThemeConstantOverride("separation", 8); frame.AddChild(root);

            var hdr = new HBoxContainer(); root.AddChild(hdr);
            _hdrTitle = CT.MakeLabel(PanelTitles[0], 15, CT.CrimsonBright); _hdrTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill; hdr.AddChild(_hdrTitle);
            var close = CT.MakeCompactButton("CLOSE [ESC]", false, 11, 26); close.Pressed += () => CloseRequested?.Invoke(); hdr.AddChild(close);
            root.AddChild(CT.MakeHairline());

            var body = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill }; root.AddChild(body);
            _views[0] = BuildSquadView(body); _views[1] = BuildInventoryView(body); _views[2] = BuildCraftingView(body);
            _views[3] = BuildWorldMapView(body); _views[4] = BuildMissionsView(body); _views[5] = BuildFormationsView(body);
            _views[6] = BuildJobsView(body); _views[7] = BuildFactionsView(body); _views[8] = BuildTradeView(body);
            for (var i = 0; i < _views.Length; i++) _views[i].Visible = false;
        }

        private Control BuildSquadView(Control p)
        {
            var row = MakeFullRow(p, 12);
            var rail = MakeCol(row, 224, "SQUAD ROSTER");
            for (var i = 0; i < 4; i++)
            {
                var idx = i; var d = GetDraft(i);
                var b = CT.MakeNavButton($"{d.Name} ({d.Role})", i == 0, LoadPort(d.PortraitFile), 12); b.ClipText = true;
                b.Pressed += () => { _selSquad = idx; RefreshStaticSelections(); }; rail.AddChild(b); _squadBtns[i] = b;
            }
            var mid = MakeCol(row, 0, "OPERATOR PROFILE & 22 STATS", true);
            var top = new HBoxContainer(); top.AddThemeConstantOverride("separation", 12); mid.AddChild(top);
            _squadPort = new TextureRect { CustomMinimumSize = new Vector2(88, 88), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered };
            top.AddChild(_squadPort); _squadStats = MakeBody(top, true);

            var right = MakeCol(row, 316, "LIVE SKILLS & FIELD MED / GEAR");
            _squadSkills = MakeBody(right, true);
            BuildSquadFieldActions(right);
            return row;
        }

        private Control BuildInventoryView(Control p)
        {
            var row = MakeFullRow(p, 12);
            var paper = MakeCol(row, 224, "EQUIPMENT PAPERDOLL");
            for (var i = 0; i < 8; i++)
            {
                var r = new HBoxContainer(); r.AddChild(CT.MakeLabel(PaperdollSlots[i] + ":", 12, CT.Muted));
                _paperVals[i] = CT.MakeLabel("Empty", 12, CT.Bone, HorizontalAlignment.Right); _paperVals[i].SizeFlagsHorizontal = SizeFlags.ExpandFill;
                r.AddChild(_paperVals[i]); paper.AddChild(r);
            }
            MakeGrid(MakeCol(row, 0, "6x5 FIELD INVENTORY", true), 6, _invBtns, 46, idx => { _selItem = idx; SetActive(_invBtns, idx); RefreshInventory(_lastPlaytest); });
            var insp = MakeCol(row, 286, "ITEM INSPECTOR");
            _invInsp = MakeBody(insp, true);
            BuildInventoryInspectorActions(insp);
            return row;
        }

        private Control BuildCraftingView(Control p)
        {
            var col = MakeFullCol(p, 8);
            var cats = new HBoxContainer(); cats.AddThemeConstantOverride("separation", 6); col.AddChild(cats);
            MakeCompactRow(cats, new[] { "ALL", "WEAPONS", "MEDICAL", "FORTIFY", "SURVIVAL" }, _craftCatBtns, idx => { _selCraftCat = idx; RefreshStaticSelections(); }, 0);
            BuildCraftingStationBar(col);

            var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; split.AddThemeConstantOverride("separation", 12); col.AddChild(split);
            var ledger = MakeCol(split, 0, "PRODUCTION LEDGER", true);
            for (var i = 0; i < 8; i++)
            {
                var idx = i; var b = CT.MakeNavButton($"Blueprint Slot {i + 1}", i == 0, null, 12); b.ClipText = true;
                b.Pressed += () => { _selRecipe = idx; SetActive(_craftRows, idx); RefreshCrafting(_lastPlaytest); }; ledger.AddChild(b); _craftRows[i] = b;
            }
            var det = MakeCol(split, 320, "CRAFT QUEUE & BLUEPRINT DETAIL");
            _craftDet = MakeBody(det, true);
            AddCallbackBtn(det, "CRAFT SELECTED", ExecuteCraftSelected, true);
            return col;
        }

        private Control BuildWorldMapView(Control p)
        {
            var row = MakeFullRow(p, 10);
            var idxCol = MakeCol(row, 214, "SETTLEMENT INDEX");
            for (var i = 0; i < _siteBtns.Length; i++)
            {
                var idx = i; var b = CT.MakeCompactButton($"Sector {i + 1}", i == 0, 11, 28); b.ClipText = true;
                b.Pressed += () => { OnSiteIndexClicked(b.Text); SetActive(_siteBtns, idx); }; idxCol.AddChild(b); _siteBtns[i] = b;
            }
            var mid = MakeCol(row, 0, "DEEP-ZOOM VECTOR ATLAS", true);
            var st = new HBoxContainer(); st.AddThemeConstantOverride("separation", 6); mid.AddChild(st);
            MakeCompactRow(st, new[] { "ILLUSTRATED", "TACTICAL", "ATLAS" }, _mapStyleBtns, idx => { if (_seedMap != null) _seedMap.MapStyle = idx; SetActive(_mapStyleBtns, idx); }, 0);
            _heatmapToggleBtn = CT.MakeCompactButton("OUTBREAK HEATMAP", true, 11, 26);
            _heatmapToggleBtn.Pressed += () => { if (_outbreakOverlay == null) return; _outbreakOverlay.HeatmapEnabled = !_outbreakOverlay.HeatmapEnabled; CT.ApplyButtonTheme(_heatmapToggleBtn, _outbreakOverlay.HeatmapEnabled, 11, 8, 2); };
            st.AddChild(_heatmapToggleBtn);
            var surgeBtn = CT.MakeCompactButton("SIMULATE NOISE SURGE", false, 11, 26);
            surgeBtn.Pressed += () => { _outbreakBridge?.TriggerNoiseEvent(_outbreakBridge.CenterX + 85f, _outbreakBridge.CenterZ - 65f, 114f, "F4 Tactical Siren", true); _outbreakOverlay?.QueueRedraw(); };
            st.AddChild(surgeBtn);
            _seedMap = new GodotSeedMapControl { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _seedMap.SiteSelected += (name, norm, kind) => _pinInfo = $"{name} ({kind}) @ [{norm.X:F2}, {norm.Y:F2}]";
            WireSeedMapWaypointEvents();
            BuildMapLayerToggleRow(mid);
            _seedMap.LoadSeed(_repoRoot, _seedId, _liveHost?.WorldScene); mid.AddChild(_seedMap);
            ApplyLiveWorldBindingToMap();
            _outbreakOverlay = new GodotOutbreakMapOverlay();
            _seedMap.AddChild(_outbreakOverlay);
            if (_outbreakBridge != null) _outbreakOverlay.Bind(_seedMap, _outbreakBridge);
            var intelCol = MakeCol(row, 268, "SECTOR INTEL & WAYPOINT");
            _mapIntel = MakeBody(intelCol, true);
            BuildWaypointSidebarControls(intelCol);
            return row;
        }

        private Control BuildMissionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 320, "STAGE GOALS & SANDBOX CONTRACTS"), Missions, null, _missionBtns, idx => { _selMission = idx; RefreshStaticSelections(); }, 0);
            var rightCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            rightCol.AddThemeConstantOverride("separation", 10);
            row.AddChild(rightCol);
            _missionLbl = MakeBody(MakeCol(rightCol, 0, "OPERATION BRIEFING, OBJECTIVES & REWARDS", true), true);
            BuildBaseSystemsCard(rightCol);
            return row;
        }

        private Control BuildFormationsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 204, "PRESET RAIL"), FormNames, FormIcons, _formBtns, idx => { _selForm = idx; RefreshStaticSelections(); NotifyFormationChanged(); }, _selForm);
            _sandtable = new FormationSandtable { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            MakeCol(row, 0, "INTERACTIVE TACTICAL SANDTABLE", true).AddChild(_sandtable);
            var right = MakeCol(row, 268, "SPACING, FACING & DOCTRINE");
            AddCycle(right, "SPACING", new[] { "TIGHT", "STD", "WIDE" }, _spacingBtns, i => { _spacing = i; SyncSandtable(); NotifyFormationChanged(); }, _spacing);
            AddCycle(right, "FACING", new[] { "NORTH", "THREAT", "FREE" }, _facingBtns, i => { _facing = i; SyncSandtable(); NotifyFormationChanged(); }, _facing);
            AddCycle(right, "DOCTRINE", new[] { "HOLD", "DEFEND", "ENGAGE" }, _doctrineBtns, i => { _doctrine = i; SyncSandtable(); NotifyFormationChanged(); }, _doctrine);
            right.AddChild(CT.MakeHairline());
            _formStatusLbl = MakeBody(right, true); _formStatusLbl.Text = "ACTIVE: WDG · STD · THREAT · DEFEND";
            return row;
        }

        private Control BuildJobsView(Control p)
        {
            var col = MakeFullCol(p, 10);
            var grid = new GridContainer { Columns = 11, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 4); grid.AddThemeConstantOverride("v_separation", 5);
            MakeCol(col, 0, "11-COL JOB PRIORITY MATRIX (CLICK 1-4)", true).AddChild(grid);
            var hdrLbl = CT.MakeLabel("SURVIVOR", 11, CT.CrimsonBright); hdrLbl.CustomMinimumSize = new Vector2(142, 0); grid.AddChild(hdrLbl);
            for (var c = 0; c < 10; c++) grid.AddChild(CT.MakeLabel(JobCols[c], 11, CT.Muted, HorizontalAlignment.Center));
            for (var r = 0; r < 4; r++) PopulateJobRow(grid, r);

            var shiftBox = MakeCol(col, 0, "24H SHIFT SCHEDULE (A=ANY · W=WORK · F=FREE · S=SLEEP)");
            var sRow = new HBoxContainer(); sRow.AddThemeConstantOverride("separation", 2); shiftBox.AddChild(sRow);
            string[] tags = { "A", "W", "F", "S" };
            for (var h = 0; h < 24; h++)
            {
                var hr = h; var b = CT.MakeCompactButton($"{h:D2}\n{tags[_shifts[h]]}", _shifts[h] == 1, 10, 36);
                b.SizeFlagsHorizontal = SizeFlags.ExpandFill; StyleShiftBtn(b, _shifts[h]);
                b.Pressed += () => { _shifts[hr] = (_shifts[hr] + 1) % 4; b.Text = $"{hr:D2}\n{tags[_shifts[hr]]}"; StyleShiftBtn(b, _shifts[hr]); NotifyJobsChanged($"Hour {hr:D2}:00 -> {tags[_shifts[hr]]}"); };
                sRow.AddChild(b); _shiftBtns[h] = b;
            }
            _jobsStatusLbl = CT.MakeLabel("Shifts & priorities synced for Save/Load persistence.", 11, CT.Muted);
            shiftBox.AddChild(_jobsStatusLbl);
            return col;
        }

        private void PopulateJobRow(GridContainer grid, int r)
        {
            var d = GetDraft(r);
            var tag = new HBoxContainer { CustomMinimumSize = new Vector2(142, 26) }; tag.AddThemeConstantOverride("separation", 6);
            tag.AddChild(new TextureRect { Texture = LoadPort(d.PortraitFile), CustomMinimumSize = new Vector2(22, 22), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize });
            var nm = CT.MakeLabel(d.Name, 11, CT.Bone); nm.ClipText = true; nm.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tag.AddChild(nm); grid.AddChild(tag);
            for (var c = 0; c < 10; c++)
            {
                var rowIdx = r; var ci = c; var btn = CT.MakeCompactButton(_jobPri[r, c].ToString(), _jobPri[r, c] == 1, 11, 26);
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => { var v = (_jobPri[rowIdx, ci] % 4) + 1; _jobPri[rowIdx, ci] = v; btn.Text = v.ToString(); CT.ApplyButtonTheme(btn, v == 1, 11, 6, 2); NotifyJobsChanged($"{d.Name} {JobCols[ci]} -> P{v}"); };
                grid.AddChild(btn); _jobBtns[r, c] = btn;
            }
        }

        private Control BuildFactionsView(Control p)
        {
            var row = MakeFullRow(p, 12);
            MakeRail(MakeCol(row, 270, "DIPLOMATIC ROSTER"), Factions, null, _factionBtns, idx => { _selFaction = idx; RefreshStaticSelections(); }, 0);
            var right = MakeCol(row, 0, "STANDING, WANTED & TRADE DOSSIER", true);
            _standBg = CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 2, 0, 0);
            _standAllyFill = CT.MakeBox(CT.HpGood, CT.HpGood, 0, 2, 0, 0);
            _standNeutralFill = CT.MakeBox(CT.AmberWarn, CT.AmberWarn, 0, 2, 0, 0);
            _standHostileFill = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 0, 2, 0, 0);
            _factionBar = new ProgressBar { MinValue = -100, MaxValue = 100, Value = 20, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 20) };
            _factionBar.AddThemeStyleboxOverride("background", _standBg); _factionBar.AddThemeStyleboxOverride("fill", _standAllyFill);
            right.AddChild(_factionBar); _factionLbl = MakeBody(right, true);
            BuildFactionActions(right);
            return row;
        }

        private Control BuildTradeView(Control p)
        {
            var col = MakeFullCol(p, 8);
            var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; split.AddThemeConstantOverride("separation", 12); col.AddChild(split);
            MakeGrid(MakeCol(split, 0, "PLAYER OFFER / PACK (4x3)", true), 4, _offerBtns, 54, idx => { _selOffer = idx; SetActive(_offerBtns, idx); RefreshTrade(_lastPlaytest); });
            MakeGrid(MakeCol(split, 0, "TRADER STOCK / LOOT (4x3)", true), 4, _stockBtns, 54, idx => { _selStock = idx; SetActive(_stockBtns, idx); RefreshTrade(_lastPlaytest); });
            var foot = new HBoxContainer(); foot.AddThemeConstantOverride("separation", 8); col.AddChild(foot);
            _tradeCash = CT.MakeLabel("Squad Cash: $0  |  Trader Reserve: $1500", 13, CT.Bone); _tradeCash.SizeFlagsHorizontal = SizeFlags.ExpandFill; foot.AddChild(_tradeCash);
            BuildTradeFooterActions(foot);
            return col;
        }

        private void SyncSiteIndex()
        {
            if (_seedMap == null) return;
            var sites = _seedMap.Sites;
            for (var i = 0; i < _siteBtns.Length; i++) { if (_siteBtns[i] == null) continue; var has = sites != null && i < sites.Count; _siteBtns[i].Visible = has || i == 0; if (has) _siteBtns[i].Text = sites[i].Name; }
            if (!string.IsNullOrEmpty(_seedMap.SelectedSiteName)) _pinInfo = _seedMap.SelectedSiteName;
        }

        private void SyncSandtable()
        {
            if (_sandtable == null) return;
            _sandtable.Preset = _selForm; _sandtable.Spacing = _spacing; _sandtable.Facing = _facing; _sandtable.Doctrine = _doctrine; _sandtable.QueueRedraw();
        }

        private void RefreshStaticSelections()
        {
            SetActive(_squadBtns, _selSquad); SetActive(_craftCatBtns, _selCraftCat); SetActive(_craftStationBtns, _selStation);
            SetActive(_missionBtns, _selMission); SetActive(_formBtns, _selForm); SetActive(_factionBtns, _selFaction);
            SetActive(_invBtns, _selItem); SetActive(_craftRows, _selRecipe); SetActive(_offerBtns, _selOffer); SetActive(_stockBtns, _selStock);
            SyncSandtable(); RefreshSquad(null, _lastPlaytest); RefreshInventory(_lastPlaytest);
            RefreshCrafting(_lastPlaytest); RefreshMissions(null, _lastPlaytest); RefreshFactions(_lastPlaytest); RefreshTrade(_lastPlaytest);
        }

        private void RefreshInventory(PlaytestStateSnapshot pt)
        {
            var inv = pt?.Inventory;
            for (var i = 0; i < 8; i++) if (_paperVals[i] != null) _paperVals[i].Text = inv != null && inv.EquippedSlots.TryGetValue(PaperdollSlots[i], out var v) && !string.IsNullOrEmpty(v) ? v : "Empty";
            for (var i = 0; i < 30; i++)
            {
                if (_invBtns[i] == null) continue;
                var it = inv != null && i < inv.Items.Count ? inv.Items[i] : null;
                var txt = it != null ? $"{ShortLabel(it.DisplayName, 13)}\nx{it.Quantity}" : "---";
                if (_invBtns[i].Text != txt) _invBtns[i].Text = txt;
                _invBtns[i].TooltipText = it != null ? $"{it.DisplayName} (x{it.Quantity}) · {it.TotalWeightKg:F1} kg · {it.Condition * 100f:F0}%" : "Empty Pack Slot";
                _invBtns[i].AddThemeColorOverride("font_color", it != null ? CT.Bone : CT.Muted);
            }
            if (_invInsp == null) return;
            var sel = inv != null && _selItem < inv.Items.Count ? inv.Items[_selItem] : null;
            _invInsp.Text = sel == null
                ? $"Carry: {inv?.UsedWeightKg ?? 0f:F1}/{inv?.LimitWeightKg ?? 25f:F0} kg ({inv?.CarryBand ?? "Light"})\nSelect a field pack slot to inspect."
                : $"{sel.DisplayName}\nQty: {sel.Quantity} | Wt: {sel.TotalWeightKg:F1} kg | {sel.Quality}\nCond: {sel.Condition * 100f:F0}% | Slot: {(string.IsNullOrEmpty(sel.EquippedSlot) ? "Pack" : sel.EquippedSlot)}";
        }

        private void RefreshCrafting(PlaytestStateSnapshot pt)
        {
            var c = pt?.Crafting;
            SyncActiveCraftStation(c);
            for (var i = 0; i < 8; i++)
            {
                if (_craftRows[i] == null) continue;
                var r = c != null && i < c.FeaturedRecipes.Count ? c.FeaturedRecipes[i] : null;
                var txt = r != null ? $"{r.DisplayName} ({r.Station}) {(r.CanCraft ? "[READY]" : "[LOCKED]")}" : $"Blueprint Slot {i + 1}";
                if (_craftRows[i].Text != txt) _craftRows[i].Text = txt;
            }
            if (_craftDet == null) return;
            var sel = c != null && _selRecipe < c.FeaturedRecipes.Count ? c.FeaturedRecipes[_selRecipe] : null;
            var last = !string.IsNullOrWhiteSpace(c?.LastCraftSummary) ? $"\nLast: {c.LastCraftSummary}" : "";
            _craftDet.Text = sel == null
                ? $"Station: {c?.ActiveStation ?? "workbench"}\nRecipes: {c?.TotalRecipes ?? 0} | Crafted: {c?.CraftedCount ?? 0}{last}"
                : $"{sel.DisplayName}\nStation: {sel.Station}\nNeeds: {sel.IngredientsText}\nYields: {sel.OutputsText}\nStatus: {(sel.CanCraft ? "READY TO CRAFT" : sel.MissingReason)}{last}";
        }

        private void RefreshWorldMap(GameSimFrame frame, int joltColliders, double navBakeMs)
        {
            SyncLiveWorldMapMarkers(frame);
            if (_mapIntel == null) return;
            _sb.Clear(); _sb.AppendLine($"WAYPOINT: {_pinInfo}");
            AppendWaypointIntel(_sb, frame);
            if (!string.IsNullOrEmpty(_seedMap?.CountsText)) _sb.AppendLine(_seedMap.CountsText);
            _sb.AppendLine($"Seed: {_seedId} | Sector: {frame?.SettlementName ?? "Pacific Sector"}");
            _sb.AppendLine($"Day {frame?.DayNumber ?? 1} · {frame?.ClockText ?? "08:30"} ({frame?.OutbreakPhase ?? "incipient"})");
            _sb.AppendLine($"Buildings: {frame?.Stats?.TotalBuildings ?? 0} | Residents: {frame?.Stats?.TotalResidents ?? 0}\nJolt: {joltColliders} colliders | Nav Bake: {navBakeMs:F1} ms");
            if (_outbreakBridge != null)
            {
                var ob = _outbreakBridge.GetHeatmapSnapshot();
                _sb.AppendLine($"\nOUTBREAK (50m GRID): {ob.ActiveCells} hot cells · Peak {(ob.PeakHeat * 100f):F0}% · ~{ob.TotalEstimatedInfected} infected");
                if (ob.SurgeCount > 0) _sb.AppendLine($"LAST SURGE: {ob.LastSurgeLabel} (#{ob.SurgeCount})");
            }
            _mapIntel.Text = _sb.ToString();
        }

        private void RefreshMissions(GameSimFrame frame, PlaytestStateSnapshot pt)
        {
            if (_missionLbl != null)
            {
                _sb.Clear(); _sb.AppendLine($"{Missions[_selMission]}\nStage: {(frame?.OutbreakPhase ?? "incipient").ToUpperInvariant()} · Day {frame?.DayNumber ?? 1}\n\n{MissionBriefs[_selMission]}");
                _sb.AppendLine($"\nProgress: Fortifications {pt?.Base?.PlacedPieces.Count ?? 0}/4 | Power {pt?.Base?.PowerProducedWatts ?? 0f:F0}W | Cash ${pt?.Inventory?.Cash ?? 0}\nReward: +250 Trade Credits · +15 Enclave Standing · Field Supply Cache");
                _missionLbl.Text = _sb.ToString();
            }
            RefreshBaseSystemsReadout(pt);
        }

        private GodotSurvivorDraft GetDraft(int i)
        {
            if (_config?.Household != null && i < _config.Household.Count) return _config.Household[i];
            string[] names = { "Alex Mercer", "Elena Vance", "Marcus Cole", "Maya Lin" }, roles = { "Leader", "Medic", "Engineer", "Scout" };
            var idx = Math.Clamp(i, 0, 3);
            return new GodotSurvivorDraft { Name = names[idx], Role = roles[idx], PortraitFile = $"portrait_0{idx + 1}.jpg" };
        }

        private Texture2D LoadPort(string f) => CT.LoadArt(_repoRoot, $"Portraits/{f}");
        private void MakeRail(VBoxContainer p, string[] lbls, string[] icons, Button[] dst, Action<int> onPick, int act) { for (var i = 0; i < lbls.Length; i++) { var idx = i; var ico = icons != null ? CT.LoadIcon(_repoRoot, icons[i], 1.0f) : null; var b = CT.MakeNavButton(lbls[i], i == act, ico, 12); b.ClipText = true; b.Pressed += () => onPick(idx); p.AddChild(b); dst[i] = b; } }
        private static void MakeCompactRow(HBoxContainer p, string[] lbls, Button[] dst, Action<int> onPick, int act) { for (var i = 0; i < lbls.Length; i++) { var idx = i; var b = CT.MakeCompactButton(lbls[i], i == act, 11, 26); b.Pressed += () => onPick(idx); p.AddChild(b); dst[i] = b; } }
        private static void MakeGrid(VBoxContainer p, int cols, Button[] dst, int minH, Action<int> onPick = null) { var g = new GridContainer { Columns = cols, SizeFlagsVertical = SizeFlags.ExpandFill }; g.AddThemeConstantOverride("h_separation", 4); g.AddThemeConstantOverride("v_separation", 4); p.AddChild(g); for (var i = 0; i < dst.Length; i++) { var idx = i; var b = CT.MakeCompactButton("---", false, 11, minH); b.ClipText = true; b.SizeFlagsHorizontal = SizeFlags.ExpandFill; if (onPick != null) b.Pressed += () => onPick(idx); g.AddChild(b); dst[i] = b; } }
        private static void AddCycle(VBoxContainer p, string lbl, string[] opts, Button[] dst, Action<int> onPick, int init) { p.AddChild(CT.MakeLabel(lbl, 11, CT.Muted)); var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 4); p.AddChild(row); for (var i = 0; i < opts.Length; i++) { var idx = i; var b = CT.MakeCompactButton(opts[i], i == init, 10, 26); b.SizeFlagsHorizontal = SizeFlags.ExpandFill; b.Pressed += () => { onPick(idx); SetActive(dst, idx); }; row.AddChild(b); dst[i] = b; } }
        private static void StyleShiftBtn(Button b, int mode) { CT.ApplyButtonTheme(b, mode == 1, 10, 1, 2); b.AddThemeColorOverride("font_color", mode == 1 ? Colors.White : (mode == 2 ? CT.HpGood : (mode == 3 ? CT.StaminaCol : CT.Muted))); }
        private static string ShortLabel(string s, int max) => string.IsNullOrEmpty(s) ? "---" : (s.Length <= max ? s : s.Substring(0, max - 1) + "…");
        private static HBoxContainer MakeFullRow(Control p, int sep) { var r = new HBoxContainer(); r.SetAnchorsPreset(LayoutPreset.FullRect); r.AddThemeConstantOverride("separation", sep); p.AddChild(r); return r; }
        private static VBoxContainer MakeFullCol(Control p, int sep) { var c = new VBoxContainer(); c.SetAnchorsPreset(LayoutPreset.FullRect); c.AddThemeConstantOverride("separation", sep); p.AddChild(c); return c; }
        private static Label MakeBody(Control p, bool expand) { var l = CT.MakeLabel("", 12, CT.Bone); l.AutowrapMode = TextServer.AutowrapMode.WordSmart; if (expand) { l.SizeFlagsHorizontal = SizeFlags.ExpandFill; l.SizeFlagsVertical = SizeFlags.ExpandFill; } p.AddChild(l); return l; }
        private static void SetActive(Button[] btns, int idx) { for (var i = 0; i < btns.Length; i++) if (btns[i] != null) CT.ApplyButtonTheme(btns[i], i == idx, 11, 8, 4); }

        private static VBoxContainer MakeCol(Control p, float w, string title, bool expand = false)
        {
            var panel = new PanelContainer(); if (w > 0f) panel.CustomMinimumSize = new Vector2(w, 0f);
            if (expand) { panel.SizeFlagsHorizontal = SizeFlags.ExpandFill; panel.SizeFlagsVertical = SizeFlags.ExpandFill; }
            panel.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelCard, CT.Hairline, 1, 2, 10, 8)); p.AddChild(panel);
            var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 6); panel.AddChild(v);
            v.AddChild(CT.MakeLabel(title, 12, CT.CrimsonBright)); v.AddChild(CT.MakeHairline());
            return v;
        }
    }

    internal sealed partial class FormationSandtable : Control
    {
        private static readonly Vector2[][] Presets =
        {
            new[] { new Vector2(-50, 0), new Vector2(50, 0), new Vector2(-24, -42), new Vector2(24, -42) },
            new[] { new Vector2(-90, 0), new Vector2(-30, 0), new Vector2(30, 0), new Vector2(90, 0) },
            new[] { new Vector2(0, -52), new Vector2(-48, 12), new Vector2(48, 12), new Vector2(0, 44) },
            new[] { new Vector2(0, -54), new Vector2(54, 0), new Vector2(0, 54), new Vector2(-54, 0) },
            new[] { new Vector2(0, -64), new Vector2(-28, -16), new Vector2(28, -16), new Vector2(0, 38) }
        };
        private static readonly float[] SpacingScales = { 0.72f, 1.0f, 1.32f };
        private static readonly string[] FacingLabels = { "▲ NORTH", "▲ THREAT", "◆ FREE" };
        private static readonly string[] UnitTags = { "1", "2", "3", "4" };
        public int Preset = 2, Spacing = 1, Facing = 1, Doctrine = 1;

        public override void _Draw()
        {
            var sz = Size; var c = sz * 0.5f; DrawRect(new Rect2(Vector2.Zero, sz), CT.Obsidian);
            var gridCol = new Color(1f, 1f, 1f, 0.13f);
            for (var i = 1; i < 8; i++) DrawLine(new Vector2(sz.X * i / 8f, 0), new Vector2(sz.X * i / 8f, sz.Y), gridCol, 1f);
            for (var i = 1; i < 6; i++) DrawLine(new Vector2(0, sz.Y * i / 6f), new Vector2(sz.X, sz.Y * i / 6f), gridCol, 1f);
            DrawArc(c, 52f, 0f, Mathf.Tau, 32, CT.HairlineSoft, 1f, true); DrawArc(c, 108f, 0f, Mathf.Tau, 40, CT.HairlineSoft, 1f, true);
            DrawRect(new Rect2(Vector2.Zero, sz), CT.Hairline, false, 1f);
            var pts = Presets[Math.Clamp(Preset, 0, Presets.Length - 1)]; var scale = SpacingScales[Math.Clamp(Spacing, 0, 2)];
            for (var i = 1; i < pts.Length; i++) DrawLine(c + pts[0] * scale, c + pts[i] * scale, CT.Hairline, 1.5f, true);
            var font = ThemeDB.FallbackFont;
            if (font != null) DrawString(font, new Vector2(12f, 20f), FacingLabels[Math.Clamp(Facing, 0, 2)], HorizontalAlignment.Left, -1f, 11, CT.CrimsonBright);
            for (var i = 0; i < pts.Length; i++)
            {
                var pt = c + pts[i] * scale; var r = i == 0 ? 13f : 10f;
                DrawCircle(pt, r + 2f, CT.Obsidian); DrawCircle(pt, r, i == 0 ? CT.CrimsonBright : CT.StaminaCol);
                if (i == 0) DrawArc(pt, r + 4f, 0f, Mathf.Tau, 24, CT.CrimsonBright, 1.5f, true);
                if (font != null) DrawString(font, pt + new Vector2(-3.5f, 4f), UnitTags[i], HorizontalAlignment.Left, -1f, 11, Colors.White);
            }
        }
    }
}
