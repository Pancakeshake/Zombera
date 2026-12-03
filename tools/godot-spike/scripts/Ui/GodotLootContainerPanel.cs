// GodotLootContainerPanel.cs — Milestone G27 Crimson Containment floating Loot Panel
// (opened via [E] near searchable containers/corpses or HTTP /loot/open) plus subtle
// bottom-center proximity prompt, rarity-colored item rows, theft warning badge, TAKE / TAKE ALL.

using System;
using System.Globalization;
using Godot;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public sealed class GodotLootContainerPanel
    {
        private static readonly Color BgPanel = new(0.06f, 0.07f, 0.10f, 0.94f);
        private static readonly Color BorderCrimson = new(0.86f, 0.16f, 0.18f, 0.90f);
        private static readonly Color LegalEmerald = new(0.18f, 0.78f, 0.48f, 1f);
        private static readonly Color TheftRed = new(0.95f, 0.24f, 0.24f, 1f);
        private static readonly Color TextPrimary = new(0.94f, 0.95f, 0.97f, 1f);
        private static readonly Color TextMuted = new(0.66f, 0.70f, 0.76f, 1f);
        private static readonly Color TagAmber = new(0.94f, 0.72f, 0.32f, 1f);

        private GodotWorldLootSystem _loot;
        private GodotAudioBridge _audio;
        private Action<string> _onToast;
        private Action _onInventoryChanged;

        private CanvasLayer _layer;
        private PanelContainer _promptBar, _panel;
        private Label _promptLabel, _titleLabel, _metaLabel, _theftBadge;
        private VBoxContainer _itemsBox;
        private WorldLootContainer _openEntry;
        private AreaLootSession _openAreaSession;

        public bool SuppressProximityPrompt { get; set; } = true;
        public bool IsOpen => _panel != null && GodotObject.IsInstanceValid(_panel) && _panel.Visible && (_openEntry != null || _openAreaSession != null);
        public bool IsAreaLootOpen => IsOpen && _openAreaSession != null;
        public string OpenContainerId => _openEntry?.Id ?? (_openAreaSession != null ? "area_loot_room" : "");

        public void Initialize(
            Node3D parent, GodotWorldLootSystem loot, GodotAudioBridge audio,
            Action<string> onToast, Action onInventoryChanged)
        {
            if (parent == null || _layer != null) return;
            _loot = loot; _audio = audio; _onToast = onToast; _onInventoryChanged = onInventoryChanged;
            _layer = new CanvasLayer { Name = "CrimsonLootContainerLayer", Layer = 12 };
            _layer.TreeExiting += DisposeUi;
            parent.AddChild(_layer);
            BuildPromptBar(_layer);
            BuildLootPanel(_layer);
        }

        public bool HandleOpenKey(Key code)
        {
            if (!IsOpen) return false;
            if (code == Key.Escape) { Close(); return true; }
            if (code == Key.E || code == Key.Space) { TakeAllFromOpen(); return true; }
            return false;
        }

        public bool TryOpenNearest(Vector3 playerPos)
        {
            var entry = _loot?.OpenNearestContainer(playerPos, GodotWorldLootSystem.DefaultInteractRadiusM);
            if (entry == null) return false;
            OpenContainer(entry);
            return true;
        }

        public void OpenContainer(WorldLootContainer entry)
        {
            if (entry == null || _panel == null || !GodotObject.IsInstanceValid(_panel)) return;
            _openAreaSession = null;
            _openEntry = entry;
            _panel.Visible = true;
            if (_promptBar != null) _promptBar.Visible = false;
            RefreshPanelRows();
        }

        public void OpenAreaLoot(AreaLootSession session)
        {
            if (session == null || _panel == null || !GodotObject.IsInstanceValid(_panel)) return;
            _openEntry = null;
            _openAreaSession = session;
            _panel.Visible = true;
            if (_promptBar != null) _promptBar.Visible = false;
            RefreshPanelRows();
        }

        public void Close()
        {
            _openEntry = null;
            _openAreaSession = null;
            _loot?.CloseOpenContainer();
            if (_panel != null && GodotObject.IsInstanceValid(_panel)) _panel.Visible = false;
        }

        public int TakeAllFromOpen()
        {
            if (_loot == null) return 0;
            if (_openAreaSession != null)
            {
                var takenArea = _loot.TakeAllFromAreaLoot(out var areaToast);
                _onToast?.Invoke(areaToast);
                _onInventoryChanged?.Invoke();
                RefreshPanelRows();
                if (_loot.ActiveAreaLootSession == null || _openAreaSession.Items.Count == 0) Close();
                return takenArea;
            }
            if (_openEntry == null) return 0;
            var taken = _loot.TakeAll(_openEntry.Id, out var toast);
            _onToast?.Invoke(toast);
            _onInventoryChanged?.Invoke();
            RefreshPanelRows();
            if (_openEntry != null && _openEntry.Container.Contents.Count == 0) Close();
            return taken;
        }

        public void UpdateProximity(Vector3 playerPos, bool canShowPrompt)
        {
            if (_openEntry != null && _loot?.OpenContainer == null) { Close(); return; }
            if (_openAreaSession != null && _loot?.ActiveAreaLootSession == null) { Close(); return; }
            if (_promptBar == null || !GodotObject.IsInstanceValid(_promptBar)) return;
            if (SuppressProximityPrompt || !canShowPrompt || IsOpen || _loot == null) { _promptBar.Visible = false; return; }
            var near = _loot.FindNearestPromptableContainer(playerPos, GodotWorldLootSystem.DefaultInteractRadiusM);
            if (near == null) { _promptBar.Visible = false; return; }

            var suffix = !near.LootGenerated ? "Unsearched"
                : near.Container.Contents.Count == 0 ? "Empty" : $"{near.Container.Contents.Count} items";
            var warn = near.TheftDecision.IsTheft ? " [THEFT]" : "";
            _promptLabel.Text = $"[E] Search {near.DisplayName} ({suffix}){warn}";
            _promptLabel.AddThemeColorOverride("font_color", near.TheftDecision.IsTheft ? TheftRed : TextPrimary);
            _promptBar.Visible = true;
        }

        private void RefreshPanelRows()
        {
            if (_itemsBox == null || !GodotObject.IsInstanceValid(_itemsBox)) return;
            ClearItemRows();
            if (_openAreaSession != null) { RefreshAreaLootRows(); return; }
            if (_openEntry == null) return;

            _titleLabel.Text = _openEntry.DisplayName.ToUpperInvariant();
            var zone = string.IsNullOrWhiteSpace(_openEntry.RoomType) ? _openEntry.Kind.ToString() : _openEntry.RoomType;
            _metaLabel.Text = $"{zone.ToUpperInvariant()}  ·  {_openEntry.Container.Contents.Count} STACKS";
            ApplyTheftBadge(_openEntry.TheftDecision.IsTheft);

            var contents = _openEntry.Container.Contents;
            if (contents.Count == 0)
            {
                _itemsBox.AddChild(MakeLabel("Container is empty.", 13, TextMuted));
                return;
            }
            for (var i = 0; i < contents.Count; i++) _itemsBox.AddChild(BuildItemRow(contents[i], i, null, isAreaLoot: false));
        }

        private void RefreshAreaLootRows()
        {
            _titleLabel.Text = _openAreaSession.Title.ToUpperInvariant();
            _metaLabel.Text = $"SCAVENGING LV {_openAreaSession.ScavengingLevel}  ·  {_openAreaSession.Containers.Count} CONTAINERS  ·  {_openAreaSession.Items.Count} STACKS";
            ApplyTheftBadge(_openAreaSession.AnyTheft);

            var items = _openAreaSession.Items;
            if (items.Count == 0)
            {
                _itemsBox.AddChild(MakeLabel("All containers in this room are empty.", 13, TextMuted));
                return;
            }
            for (var i = 0; i < items.Count; i++)
            {
                var entry = items[i];
                _itemsBox.AddChild(BuildItemRow(entry.Instance, i, entry.SourceContainer?.DisplayName, isAreaLoot: true));
            }
        }

        private void ApplyTheftBadge(bool isTheft)
        {
            _theftBadge.Text = isTheft ? "THEFT WARNING" : "OWNED / LEGAL";
            _theftBadge.AddThemeColorOverride("font_color", isTheft ? TheftRed : LegalEmerald);
        }

        private void ClearItemRows()
        {
            for (var i = _itemsBox.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = _itemsBox.GetChild(i);
                _itemsBox.RemoveChild(ch);
                ch.QueueFree();
            }
        }

        private Control BuildItemRow(ItemInstance inst, int index, string sourceTag, bool isAreaLoot)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            ItemDef def = null;
            _loot?.Catalog?.TryGet(inst.DefId, out def);
            var wtKg = (def?.WeightKg ?? 0.25f) * inst.Quantity;

            var nameBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            nameBox.AddThemeConstantOverride("separation", 1);
            var nameLbl = MakeLabel($"{def?.DisplayName ?? inst.DefId}  x{inst.Quantity}", 13, QualityColor(inst.Quality));
            nameLbl.ClipText = true;
            nameBox.AddChild(nameLbl);
            if (!string.IsNullOrWhiteSpace(sourceTag))
            {
                var tagLbl = MakeLabel($"[{sourceTag}]", 10, TagAmber);
                tagLbl.ClipText = true;
                nameBox.AddChild(tagLbl);
            }

            var wtLbl = MakeLabel(wtKg.ToString("F1", CultureInfo.InvariantCulture) + " kg", 11, TextMuted);
            wtLbl.HorizontalAlignment = HorizontalAlignment.Right;
            wtLbl.CustomMinimumSize = new Vector2(54f, 0f);

            var takeBtn = new Button { Text = "TAKE", CustomMinimumSize = new Vector2(58f, 24f) };
            takeBtn.AddThemeFontSizeOverride("font_size", 11);
            var captured = index;
            takeBtn.Pressed += () => { if (isAreaLoot) OnTakeAreaRowPressed(captured); else OnTakeRowPressed(captured); };

            row.AddChild(nameBox); row.AddChild(wtLbl); row.AddChild(takeBtn);
            return row;
        }

        private void OnTakeRowPressed(int idx)
        {
            if (_openEntry == null || _loot == null) return;
            _loot.TakeItem(_openEntry.Id, idx, out var toast);
            _onToast?.Invoke(toast);
            _onInventoryChanged?.Invoke();
            RefreshPanelRows();
        }

        private void OnTakeAreaRowPressed(int idx)
        {
            if (_openAreaSession == null || _loot == null) return;
            _loot.TakeAreaLootItem(idx, out var toast);
            _onToast?.Invoke(toast);
            _onInventoryChanged?.Invoke();
            RefreshPanelRows();
            if (_loot.ActiveAreaLootSession == null || _openAreaSession.Items.Count == 0) Close();
        }

        private void BuildPromptBar(CanvasLayer root)
        {
            _promptBar = new PanelContainer
            {
                Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -190f, OffsetRight = 190f, OffsetTop = -132f, OffsetBottom = -98f
            };
            _promptBar.AddThemeStyleboxOverride("panel", MakeBoxStyle(BgPanel, BorderCrimson, 1, 6));
            _promptLabel = MakeLabel("", 13, TextPrimary);
            _promptLabel.HorizontalAlignment = HorizontalAlignment.Center;
            _promptLabel.VerticalAlignment = VerticalAlignment.Center;
            _promptBar.AddChild(_promptLabel);
            root.AddChild(_promptBar);
        }

        private void BuildLootPanel(CanvasLayer root)
        {
            _panel = new PanelContainer
            {
                Visible = false,
                AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -402f, OffsetRight = -24f, OffsetTop = -205f, OffsetBottom = 195f
            };
            _panel.AddThemeStyleboxOverride("panel", MakeBoxStyle(BgPanel, BorderCrimson, 2, 8));

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 8);
            var header = new HBoxContainer();
            _titleLabel = MakeLabel("CONTAINER", 15, TextPrimary);
            _titleLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            _theftBadge = MakeLabel("OWNED / LEGAL", 11, LegalEmerald);
            header.AddChild(_titleLabel); header.AddChild(_theftBadge);

            _metaLabel = MakeLabel("ROOM · 0 STACKS", 11, TextMuted);
            var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            _itemsBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _itemsBox.AddThemeConstantOverride("separation", 5);
            scroll.AddChild(_itemsBox);

            var footer = new HBoxContainer();
            footer.AddThemeConstantOverride("separation", 8);
            var takeAllBtn = new Button { Text = "TAKE ALL [SPACE / E]", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            takeAllBtn.Pressed += () => TakeAllFromOpen();
            var closeBtn = new Button { Text = "CLOSE [ESC]", CustomMinimumSize = new Vector2(96f, 28f) };
            closeBtn.Pressed += () => { _audio?.PlayCue("ui_click"); Close(); };
            footer.AddChild(takeAllBtn); footer.AddChild(closeBtn);

            vbox.AddChild(header); vbox.AddChild(_metaLabel); vbox.AddChild(new HSeparator());
            vbox.AddChild(scroll); vbox.AddChild(new HSeparator()); vbox.AddChild(footer);
            _panel.AddChild(vbox);
            root.AddChild(_panel);
        }

        private void DisposeUi() { _openEntry = null; _openAreaSession = null; _layer = null; _promptBar = null; _panel = null; _itemsBox = null; }

        private static Label MakeLabel(string text, int size, Color color)
        {
            var lbl = new Label { Text = text };
            lbl.AddThemeFontSizeOverride("font_size", size);
            lbl.AddThemeColorOverride("font_color", color);
            return lbl;
        }

        private static Color QualityColor(ItemQuality q) => q switch
        {
            ItemQuality.Poor => new Color(0.62f, 0.64f, 0.68f, 1f),
            ItemQuality.Good => new Color(0.32f, 0.90f, 0.56f, 1f),
            ItemQuality.Excellent => new Color(0.38f, 0.78f, 1.00f, 1f),
            ItemQuality.Masterwork => new Color(1.00f, 0.78f, 0.28f, 1f),
            _ => TextPrimary
        };

        private static StyleBoxFlat MakeBoxStyle(Color bg, Color border, int borderW, int radius) => new()
        {
            BgColor = bg, BorderColor = border,
            BorderWidthLeft = borderW, BorderWidthRight = borderW, BorderWidthTop = borderW, BorderWidthBottom = borderW,
            CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10
        };
    }
}
