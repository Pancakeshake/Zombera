// GodotFullBleedPanels.InventoryCraft.cs — P5 full-bleed [F2] Interactive 3D Paperdoll &
// icon-backed 6x5 Field Inventory + [F3] Crafting Item Preview Showcase & stock-colored ingredients.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly string[][] PaperdollSlotAliases =
        {
            new[] { "Helmet", "Head" }, new[] { "Chest", "Torso" }, new[] { "Hands", "Gloves" }, new[] { "Legs" },
            new[] { "Feet", "Boots" }, new[] { "Primary" }, new[] { "Holster", "Secondary", "Sidearm", "Melee" }, new[] { "Cape", "Back", "Backpack" }
        };
        private static readonly string[] CraftCatFilters = { "", "weapon", "medical", "fortif", "surviv" };

        private readonly Button[] _paperSlotBtns = new Button[8];
        private readonly string[] _paperBoundSlotKeys = new string[8], _paperBoundItemNames = new string[8];
        private readonly List<PlaytestRecipeStateDto> _filteredRecipes = new(16);
        private readonly Label[] _craftIngRows = new Label[5];
        private readonly GodotGarmentLibrary _paperdollGarments = new();

        private Control _paperdollPreviewHost;
        private SubViewport _paperdollViewport;
        private Node3D _paperdollPivot, _paperdollActor, _paperdollWeaponProp;
        private bool _paperdollGarmentsReady, _paperdollDragging, _paperdollExternalMounted, _paperdollLoadedFemale;
        private float _paperdollYaw = 0.28f;
        private string _lastPaperdollSig = "";

        private Label _invCarryLbl, _craftPreviewTitle, _craftPreviewMeta;
        private ProgressBar _invCarryBar, _invCondBar;
        private TextureRect _invInspPreview, _craftPreviewTex;
        private Button _invEquipToggleBtn;

        public Control PaperdollPreviewHost => _paperdollPreviewHost;

        public void MountExternalPaperdollWidget(Control widget)
        {
            if (_paperdollPreviewHost == null || widget == null) return;
            for (var i = _paperdollPreviewHost.GetChildCount() - 1; i >= 0; i--) { var ch = _paperdollPreviewHost.GetChild(i); _paperdollPreviewHost.RemoveChild(ch); ch.QueueFree(); }
            widget.SetAnchorsPreset(LayoutPreset.FullRect);
            widget.SizeFlagsHorizontal = SizeFlags.ExpandFill; widget.SizeFlagsVertical = SizeFlags.ExpandFill;
            _paperdollPreviewHost.AddChild(widget);
            _paperdollExternalMounted = true; _paperdollViewport = null; _paperdollPivot = null; _paperdollActor = null;
        }

        private Control BuildInventoryView(Control p)
        {
            _barTrackStyle ??= CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 0, 0);
            var row = MakeFullRow(p, 10);

            var paper = MakeCol(row, 320, "EQUIPMENT PAPERDOLL (CLICK TO UNEQUIP)");
            BuildPaperdollPreviewFrame(paper);
            BuildPaperdollSlotGrid(paper);
            var carryRow = new HBoxContainer();
            carryRow.AddChild(CT.MakeLabel("CARRY & ARMOR", 10, CT.Muted));
            _invCarryLbl = CT.MakeLabel("0.0/25 kg · ARM 0", 10, CT.Bone, HorizontalAlignment.Right);
            _invCarryLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill; carryRow.AddChild(_invCarryLbl);
            paper.AddChild(carryRow); _invCarryBar = MakeMiniBar(100f, CT.AmberWarn, 7); paper.AddChild(_invCarryBar);

            var packCol = MakeCol(row, 0, "6x5 FIELD INVENTORY", true);
            MakeGrid(packCol, 6, _invBtns, 54, idx => { _selItem = idx; SetActive(_invBtns, idx); RefreshInventory(_lastPlaytest); });
            for (var i = 0; i < _invBtns.Length; i++) if (_invBtns[i] != null) { _invBtns[i].IconAlignment = HorizontalAlignment.Left; _invBtns[i].ExpandIcon = false; }

            var insp = MakeCol(row, 292, "ITEM INSPECTOR");
            var inspFrame = new PanelContainer { CustomMinimumSize = new Vector2(0, 120) };
            inspFrame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Hairline, 1, 2, 8, 6, 3));
            _invInspPreview = new TextureRect { CustomMinimumSize = new Vector2(96, 96), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            inspFrame.AddChild(_invInspPreview); insp.AddChild(inspFrame);
            _invCondBar = MakeMiniBar(100f, CT.HpGood, 6); insp.AddChild(_invCondBar);
            _invInsp = MakeBody(insp, true);
            BuildInventoryInspectorActions(insp);
            return row;
        }

        private void BuildPaperdollPreviewFrame(VBoxContainer paper)
        {
            var frame = new PanelContainer { CustomMinimumSize = new Vector2(300, 234), SizeFlagsVertical = SizeFlags.ExpandFill };
            frame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Crimson, 1, 2, 2, 2));
            paper.AddChild(frame); _paperdollPreviewHost = frame;

            var vpContainer = new SubViewportContainer { Stretch = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Drag, TooltipText = "Drag to rotate operator" };
            vpContainer.GuiInput += OnPaperdollInput;
            _paperdollViewport = new SubViewport { OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa2X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible };
            BuildPaperdollStudioScene(_paperdollViewport);
            vpContainer.AddChild(_paperdollViewport); frame.AddChild(vpContainer);
        }

        private void BuildPaperdollStudioScene(SubViewport vp)
        {
            var root = new Node3D { Name = "PaperdollStudioRoot" }; vp.AddChild(root);
            root.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.042f, 0.040f, 0.052f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.36f, 0.38f, 0.44f), AmbientLightEnergy = 0.78f, TonemapMode = Godot.Environment.ToneMapper.Aces } });
            root.AddChild(new DirectionalLight3D { LightColor = new Color(1f, 0.96f, 0.90f), LightEnergy = 1.65f, ShadowEnabled = false, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.0f, 0f) - new Vector3(2.2f, 3.0f, 2.8f)).Normalized(), Vector3.Up), Vector3.Zero) });
            var rimPos = new Vector3(-2.0f, 2.1f, -2.0f);
            root.AddChild(new SpotLight3D { LightColor = new Color(0.95f, 0.30f, 0.35f), LightEnergy = 4.0f, SpotRange = 10f, SpotAngle = 44f, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.1f, 0f) - rimPos).Normalized(), Vector3.Up), rimPos) });
            root.AddChild(new MeshInstance3D { Name = "PaperdollPedestal", Position = new Vector3(0f, 0.02f, 0f), Mesh = new CylinderMesh { TopRadius = 0.70f, BottomRadius = 0.78f, Height = 0.10f, RadialSegments = 32 }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.11f, 0.12f, 0.15f), Roughness = 0.50f, Metallic = 0.34f } });
            var camEye = new Vector3(0f, 1.06f, 2.95f);
            root.AddChild(new Camera3D { Fov = 35f, Current = true, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 0.94f, 0f) - camEye).Normalized(), Vector3.Up), camEye) });
            _paperdollPivot = new Node3D { Name = "PaperdollPivot", Rotation = new Vector3(0f, _paperdollYaw, 0f) }; root.AddChild(_paperdollPivot);
        }

        private void OnPaperdollInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left) _paperdollDragging = mb.Pressed;
            else if (ev is InputEventMouseMotion mm && _paperdollDragging && _paperdollPivot != null) { _paperdollYaw += mm.Relative.X * 0.012f; _paperdollPivot.Rotation = new Vector3(0f, _paperdollYaw, 0f); }
        }

        private void BuildPaperdollSlotGrid(VBoxContainer paper)
        {
            var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 5); grid.AddThemeConstantOverride("v_separation", 4); paper.AddChild(grid);
            for (var i = 0; i < 8; i++)
            {
                var idx = i; var b = CT.MakeCompactButton($"{PaperdollSlots[i]}: Empty", false, 10, 30);
                b.Alignment = HorizontalAlignment.Left; b.ClipText = true; b.ExpandIcon = false; b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                b.Pressed += () => OnPaperdollSlotClicked(idx);
                grid.AddChild(b); _paperSlotBtns[i] = b;
            }
        }

        private void OnPaperdollSlotClicked(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= 8) return;
            var boundKey = _paperBoundSlotKeys[slotIdx];
            if (!string.IsNullOrEmpty(boundKey)) { ExecuteUnequipSlotKey(boundKey, _paperBoundItemNames[slotIdx]); return; }
            var sel = GetSelectedPackItem();
            if (sel != null && sel.CanEquip) { ExecuteEquipSelected(); return; }
            StatusToastRequested?.Invoke($"[{PaperdollSlots[slotIdx]}] is empty — select a gear item in pack and click EQUIP.");
        }

        private void ExecuteUnequipSlotKey(string slotKey, string itemName)
        {
            if (string.IsNullOrWhiteSpace(slotKey)) return;
            var sim = _liveHost?.SimHost;
            if (sim != null)
            {
                var args = new Dictionary<string, JsonElement> { ["slot"] = JsonSerializer.SerializeToElement(slotKey) };
                var res = sim.ExecutePlaytestAction(new PlaytestActionRequest { Action = "inventory.unequip", Args = args });
                if (res?.State != null) _lastPlaytest = res.State;
                StatusToastRequested?.Invoke(res != null && res.Ok ? $"Unequipped {itemName} ({slotKey})" : (res?.Summary ?? $"Unable to unequip {slotKey}"));
                RefreshInventory(_lastPlaytest);
                return;
            }
            EmitAction($"inventory.unequip|{slotKey}");
        }

        private void RefreshInventory(PlaytestStateSnapshot pt)
        {
            var inv = pt?.Inventory;
            RefreshPaperdollSlots(inv);
            SyncPaperdoll3DRig(GetDraft(_selSquad), inv);
            for (var i = 0; i < 30; i++)
            {
                var btn = _invBtns[i]; if (btn == null) continue;
                var it = inv != null && i < inv.Items.Count ? inv.Items[i] : null;
                var eq = it != null && !string.IsNullOrEmpty(it.EquippedSlot);
                var txt = it != null ? $"{ShortLabel(it.DisplayName, 11)}\nx{it.Quantity}{(eq ? " [E]" : "")}" : "---";
                if (btn.Text != txt) btn.Text = txt;
                btn.Icon = it != null ? ResolveItemIcon(it.ItemId, it.DisplayName, it.Category, 26) : null;
                btn.TooltipText = it != null ? $"{it.DisplayName} (x{it.Quantity}) · {it.TotalWeightKg:F1} kg · {it.Condition * 100f:F0}%{(eq ? $" · Equipped [{it.EquippedSlot}]" : "")}" : "Empty Pack Slot";
                btn.AddThemeColorOverride("font_color", eq ? CT.CrimsonBright : (it != null ? CT.Bone : CT.Muted));
            }
            if (_invCarryLbl != null)
            {
                var used = inv?.UsedWeightKg ?? 0f; var lim = MathF.Max(1f, inv?.LimitWeightKg ?? 25f);
                _invCarryLbl.Text = $"{used:F1}/{lim:F0} kg ({inv?.CarryBand ?? "Light"}) · ARM {inv?.ArmorRating ?? 0f:F0}";
                _invCarryBar.Value = Math.Clamp((used / lim) * 100f, 0f, 100f);
            }
            RefreshInventoryInspector(inv);
        }

        private void RefreshPaperdollSlots(PlaytestInventorySnapshot inv)
        {
            for (var i = 0; i < 8; i++)
            {
                _paperBoundSlotKeys[i] = ""; _paperBoundItemNames[i] = "";
                var matchedKey = ""; var matchedItemId = "";
                if (inv?.EquippedSlots != null)
                    foreach (var alias in PaperdollSlotAliases[i])
                        if (inv.EquippedSlots.TryGetValue(alias, out var val) && !string.IsNullOrWhiteSpace(val)) { matchedKey = alias; matchedItemId = val; break; }
                var display = ResolveItemDisplayName(inv, matchedItemId);
                _paperBoundSlotKeys[i] = matchedKey; _paperBoundItemNames[i] = display;
                var btn = _paperSlotBtns[i]; if (btn == null) continue;
                var occ = !string.IsNullOrEmpty(matchedKey);
                btn.Text = occ ? $"{PaperdollSlots[i]}: {ShortLabel(display, 12)}" : $"{PaperdollSlots[i]}: Empty";
                btn.Icon = occ ? ResolveItemIcon(matchedItemId, display, PaperdollSlots[i], 18) : null;
                btn.TooltipText = occ ? $"Equipped: {display} ({matchedKey}) — Click to UNEQUIP" : $"Empty {PaperdollSlots[i]} slot";
                CT.ApplyButtonTheme(btn, occ, 10, 6, 3);
                btn.AddThemeColorOverride("font_color", occ ? CT.Bone : CT.Muted);
            }
        }

        private void RefreshInventoryInspector(PlaytestInventorySnapshot inv)
        {
            if (_invInsp == null) return;
            var sel = inv != null && _selItem >= 0 && _selItem < inv.Items.Count ? inv.Items[_selItem] : null;
            if (_invInspPreview != null) _invInspPreview.Texture = sel != null ? ResolveItemIcon(sel.ItemId, sel.DisplayName, sel.Category, 96) : null;
            if (_invCondBar != null) _invCondBar.Value = sel != null ? Math.Clamp(sel.Condition * 100f, 0f, 100f) : 0f;
            if (_invEquipToggleBtn != null) _invEquipToggleBtn.Text = sel != null && !string.IsNullOrEmpty(sel.EquippedSlot) ? "UNEQUIP SLOT" : "EQUIP SELECTED";
            _invInsp.Text = sel == null
                ? $"Carry: {inv?.UsedWeightKg ?? 0f:F1}/{inv?.LimitWeightKg ?? 25f:F0} kg ({inv?.CarryBand ?? "Light"})\nSelect a pack slot to inspect or click an equipped paperdoll slot to unequip."
                : $"{sel.DisplayName}\nCategory: {sel.Category} | Quality: {sel.Quality}\nQty: x{sel.Quantity} | Weight: {sel.TotalWeightKg:F1} kg\nCondition: {sel.Condition * 100f:F0}% | Slot: {(string.IsNullOrEmpty(sel.EquippedSlot) ? "Field Pack" : sel.EquippedSlot)}";
        }

        private void SyncPaperdoll3DRig(GodotSurvivorDraft d, PlaytestInventorySnapshot inv)
        {
            if (_paperdollExternalMounted || _paperdollPivot == null || _activeIndex != 1) return;
            if (DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase)) return;
            var paths = _liveHost?.AssetPaths; if (paths == null) return;
            var sig = $"{d.IsFemale}|{d.JacketIdx}|{d.PantsIdx}|{d.HairTintIdx}|{string.Join(",", _paperBoundSlotKeys)}|{string.Join(",", _paperBoundItemNames)}";
            if (sig == _lastPaperdollSig && _paperdollActor != null) return;
            _lastPaperdollSig = sig;

            if (!_paperdollGarmentsReady) { _paperdollGarments.Initialize(paths); _paperdollGarmentsReady = true; }
            if (_paperdollActor == null || _paperdollLoadedFemale != d.IsFemale)
            {
                if (_paperdollActor != null) { _paperdollPivot.RemoveChild(_paperdollActor); _paperdollActor.QueueFree(); _paperdollActor = null; }
                _paperdollLoadedFemale = d.IsFemale;
                var glb = d.IsFemale && !string.IsNullOrEmpty(paths.FemaleGlbPath) ? paths.FemaleGlbPath : paths.PlayerGlbPath;
                _paperdollActor = GodotGlbMeshExtractor.LoadScene(glb);
                if (_paperdollActor == null) return;
                _paperdollActor.Position = new Vector3(0f, 0.08f, 0f); _paperdollPivot.AddChild(_paperdollActor);
                PlayPaperdollIdle(_paperdollActor);
            }
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(_paperdollActor);
            if (skel == null) return;
            StripPaperdollGarments(skel);
            var outfit = BuildPaperdollGarmentList(d, inv);
            var attached = new List<MeshInstance3D>(8);
            if (outfit.Count > 0) _paperdollGarments.AttachOutfit(skel, d.IsFemale, outfit.ToArray(), attached);
            GodotCharacterHairBuilder.EnsureUndershirtAttached(skel, _paperdollGarments, d.IsFemale, attached);
            GodotCharacterHairBuilder.AttachHairToSkeleton(skel, d.IsFemale, ResolveDraftHairColor(d), out _);
            SyncPaperdollWeaponProp();
        }

        private List<string> BuildPaperdollGarmentList(GodotSurvivorDraft d, PlaytestInventorySnapshot inv)
        {
            var list = new List<string>(6); var anySlotData = inv?.EquippedSlots != null;
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[0])) list.Add("G_Helmet_Swat_Helmet");
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[1])) list.Add(_paperBoundItemNames[1].Contains("Armor", StringComparison.OrdinalIgnoreCase) ? "G_Chest_Swat_Armour" : (_paperdollGarments.PickSlotMesh(d.IsFemale, "Chest", d.JacketIdx) ?? "G_Chest_Brown_Leather_Jacket"));
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[2])) list.Add("G_Hands_Black_Tactical_Gloves");
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[3]) || !anySlotData) list.Add(_paperdollGarments.PickSlotMesh(d.IsFemale, "Legs", d.PantsIdx) ?? "G_Legs_Police_Pants");
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[4]) || !anySlotData) list.Add("G_Feet_Black_Canvas_Shoes");
            if (!string.IsNullOrEmpty(_paperBoundSlotKeys[7])) list.Add("G_Cape_Backpack");
            return list;
        }

        private void SyncPaperdollWeaponProp()
        {
            var hasWep = !string.IsNullOrEmpty(_paperBoundSlotKeys[5]) || !string.IsNullOrEmpty(_paperBoundSlotKeys[6]);
            if (_paperdollWeaponProp == null && _paperdollPivot != null)
            {
                _paperdollWeaponProp = new MeshInstance3D { Name = "PaperdollWeaponProp", Position = new Vector3(0.32f, 0.96f, 0.14f), Rotation = new Vector3(0.25f, 0f, -0.18f), Mesh = new BoxMesh { Size = new Vector3(0.06f, 0.82f, 0.08f) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.38f, 0.40f, 0.44f), Roughness = 0.42f, Metallic = 0.72f } };
                _paperdollPivot.AddChild(_paperdollWeaponProp);
            }
            if (_paperdollWeaponProp != null) _paperdollWeaponProp.Visible = hasWep;
        }

        private Control BuildCraftingView(Control p)
        {
            var col = MakeFullCol(p, 8);
            var cats = new HBoxContainer(); cats.AddThemeConstantOverride("separation", 6); col.AddChild(cats);
            MakeCompactRow(cats, new[] { "ALL", "WEAPONS", "MEDICAL", "FORTIFY", "SURVIVAL" }, _craftCatBtns, idx => { _selCraftCat = idx; _selRecipe = 0; RefreshStaticSelections(); }, 0);
            BuildCraftingStationBar(col);

            var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill }; split.AddThemeConstantOverride("separation", 12); col.AddChild(split);
            var ledger = MakeCol(split, 0, "PRODUCTION LEDGER", true);
            for (var i = 0; i < 8; i++)
            {
                var idx = i; var b = CT.MakeNavButton($"Blueprint Slot {i + 1}", i == 0, null, 12);
                b.ClipText = true; b.ExpandIcon = false;
                b.Pressed += () => { _selRecipe = idx; SetActive(_craftRows, idx); RefreshCrafting(_lastPlaytest); };
                ledger.AddChild(b); _craftRows[i] = b;
            }

            var det = MakeCol(split, 336, "CRAFT QUEUE & BLUEPRINT DETAIL");
            var showFrame = new PanelContainer { CustomMinimumSize = new Vector2(296, 156) };
            showFrame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Crimson, 1, 2, 10, 8, 3));
            var showCol = new VBoxContainer(); showCol.AddThemeConstantOverride("separation", 4); showFrame.AddChild(showCol);
            _craftPreviewTex = new TextureRect { CustomMinimumSize = new Vector2(108, 104), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            showCol.AddChild(_craftPreviewTex);
            var metaRow = new HBoxContainer();
            _craftPreviewTitle = CT.MakeLabel("SELECT BLUEPRINT", 12, CT.Bone); _craftPreviewTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill; metaRow.AddChild(_craftPreviewTitle);
            _craftPreviewMeta = CT.MakeLabel("WORKBENCH", 10, CT.CrimsonBright, HorizontalAlignment.Right); metaRow.AddChild(_craftPreviewMeta);
            showCol.AddChild(metaRow); det.AddChild(showFrame);

            det.AddChild(CT.MakeLabel("REQUIRED MATERIALS (LIVE PACK STOCK)", 10, CT.Muted));
            for (var i = 0; i < _craftIngRows.Length; i++) { _craftIngRows[i] = CT.MakeLabel("", 11, CT.Bone); _craftIngRows[i].Visible = false; det.AddChild(_craftIngRows[i]); }
            det.AddChild(CT.MakeHairline());
            _craftDet = MakeBody(det, true);
            AddCallbackBtn(det, "CRAFT SELECTED", ExecuteCraftSelected, true);
            return col;
        }

        private void RefreshCrafting(PlaytestStateSnapshot pt)
        {
            var c = pt?.Crafting;
            SyncActiveCraftStation(c);
            BuildFilteredRecipeList(c);
            for (var i = 0; i < 8; i++)
            {
                var btn = _craftRows[i]; if (btn == null) continue;
                var r = i < _filteredRecipes.Count ? _filteredRecipes[i] : null;
                var txt = r != null ? $"{r.DisplayName} ({r.Station}) {(r.CanCraft ? "[READY]" : "[LOCKED]")}" : "---";
                if (btn.Text != txt) btn.Text = txt;
                btn.Icon = r != null ? ResolveItemIcon(r.RecipeId, r.DisplayName, r.Category, 22) : null;
                btn.AddThemeColorOverride("font_color", r != null && r.CanCraft ? CT.Bone : CT.Muted);
            }
            if (_craftDet == null) return;
            var sel = _selRecipe >= 0 && _selRecipe < _filteredRecipes.Count ? _filteredRecipes[_selRecipe] : (_filteredRecipes.Count > 0 ? _filteredRecipes[0] : null);
            RefreshCraftingPreviewAndIngredients(sel, c, pt?.Inventory);
        }

        private void BuildFilteredRecipeList(PlaytestCraftingSnapshot c)
        {
            _filteredRecipes.Clear(); var src = c?.FeaturedRecipes; if (src == null) return;
            var filter = CraftCatFilters[Math.Clamp(_selCraftCat, 0, CraftCatFilters.Length - 1)];
            for (var i = 0; i < src.Count; i++) if (string.IsNullOrEmpty(filter) || MatchesCraftCategory(src[i], filter)) _filteredRecipes.Add(src[i]);
            if (_filteredRecipes.Count == 0 && src.Count > 0) _filteredRecipes.AddRange(src);
        }

        private void RefreshCraftingPreviewAndIngredients(PlaytestRecipeStateDto sel, PlaytestCraftingSnapshot c, PlaytestInventorySnapshot inv)
        {
            if (_craftPreviewTex != null) _craftPreviewTex.Texture = sel != null ? ResolveItemIcon(sel.RecipeId, sel.DisplayName, sel.Category, 112) : null;
            if (_craftPreviewTitle != null) _craftPreviewTitle.Text = (sel?.DisplayName ?? "NO BLUEPRINT").ToUpperInvariant();
            if (_craftPreviewMeta != null) _craftPreviewMeta.Text = $"{(sel?.Station ?? c?.ActiveStation ?? "workbench").ToUpperInvariant()} · {(sel?.CanCraft == true ? "READY" : "LOCKED")}";

            for (var i = 0; i < _craftIngRows.Length; i++) if (_craftIngRows[i] != null) _craftIngRows[i].Visible = false;
            if (sel != null && !string.IsNullOrWhiteSpace(sel.IngredientsText))
            {
                var parts = sel.IngredientsText.Split(',', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < parts.Length && i < _craftIngRows.Length; i++)
                {
                    ParseIngredientToken(parts[i].Trim(), out var ingName, out var needQty);
                    var haveQty = CountMatchingPackQuantity(inv, ingName);
                    _craftIngRows[i].Text = $"• {ingName}  —  Have {haveQty} / Need {needQty}";
                    _craftIngRows[i].AddThemeColorOverride("font_color", haveQty >= needQty ? CT.HpGood : CT.CrimsonBright);
                    _craftIngRows[i].Visible = true;
                }
            }
            var last = !string.IsNullOrWhiteSpace(c?.LastCraftSummary) ? $"\nLast: {c.LastCraftSummary}" : "";
            _craftDet.Text = sel == null
                ? $"Station: {c?.ActiveStation ?? "workbench"}\nRecipes: {c?.TotalRecipes ?? 0} | Crafted: {c?.CraftedCount ?? 0}{last}"
                : $"Yields: {sel.OutputsText}\nStatus: {(sel.CanCraft ? "READY TO CRAFT" : sel.MissingReason)}{last}";
        }

        private static bool MatchesCraftCategory(PlaytestRecipeStateDto r, string filter) =>
            $"{r.Category} {r.DisplayName} {r.RecipeId} {r.Station}".Contains(filter, StringComparison.OrdinalIgnoreCase);

        private static void ParseIngredientToken(string raw, out string name, out int qty)
        {
            qty = 1; name = raw;
            var xIdx = raw.LastIndexOf('x');
            if (xIdx > 0 && xIdx < raw.Length - 1 && int.TryParse(raw.Substring(xIdx + 1).Trim(), out var q1)) { qty = Math.Max(1, q1); name = raw.Substring(0, xIdx).Trim(); return; }
            var sp = raw.IndexOf(' ');
            if (sp > 0 && int.TryParse(raw.Substring(0, sp).TrimEnd('x', 'X'), out var q2)) { qty = Math.Max(1, q2); name = raw.Substring(sp + 1).Trim(); }
        }

        private static int CountMatchingPackQuantity(PlaytestInventorySnapshot inv, string ingName)
        {
            if (inv?.Items == null || string.IsNullOrWhiteSpace(ingName)) return 0;
            var norm = ingName.Replace("_", " ").Trim(); var total = 0;
            for (var i = 0; i < inv.Items.Count; i++)
            {
                var it = inv.Items[i];
                if (it.DisplayName.Contains(norm, StringComparison.OrdinalIgnoreCase) || it.ItemId.Replace("_", " ").Contains(norm, StringComparison.OrdinalIgnoreCase))
                    total += Math.Max(1, it.Quantity);
            }
            return total;
        }

        private static string ResolveItemDisplayName(PlaytestInventorySnapshot inv, string defId)
        {
            if (string.IsNullOrWhiteSpace(defId)) return "";
            if (inv?.Items != null) for (var i = 0; i < inv.Items.Count; i++) if (inv.Items[i].ItemId.Equals(defId, StringComparison.OrdinalIgnoreCase)) return inv.Items[i].DisplayName;
            return defId.Replace("_", " ");
        }

        private static void StripPaperdollGarments(Skeleton3D skel)
        {
            for (var i = skel.GetChildCount() - 1; i >= 0; i--) { var ch = skel.GetChild(i); if (ch.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase)) { skel.RemoveChild(ch); ch.QueueFree(); } }
        }

        private static void PlayPaperdollIdle(Node node)
        {
            if (node is AnimationPlayer ap)
            {
                var list = ap.GetAnimationList();
                for (var i = 0; i < list.Length; i++) if (list[i].Contains("idle", StringComparison.OrdinalIgnoreCase) && !list[i].Contains("crouch", StringComparison.OrdinalIgnoreCase)) { ap.Play(list[i]); return; }
                return;
            }
            for (var i = 0; i < node.GetChildCount(); i++) PlayPaperdollIdle(node.GetChild(i));
        }

        private static Color ResolveDraftHairColor(GodotSurvivorDraft d)
        {
            Color[] palette = { new(0.12f, 0.10f, 0.09f), new(0.32f, 0.20f, 0.12f), new(0.68f, 0.56f, 0.34f), new(0.52f, 0.22f, 0.14f) };
            return palette[Math.Abs(d.HairTintIdx) % palette.Length];
        }
    }
}
