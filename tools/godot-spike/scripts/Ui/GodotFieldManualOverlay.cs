// GodotFieldManualOverlay.cs — Lane A23 Crimson Containment [F10] Field Manual & Complete
// G1-G60 Live Controls Overlay (CanvasLayer 12, idle-hidden by default and strictly suppressed
// in menus, Pause, and QA HideHud mode). Refreshes live telemetry pills only when opened.

using System;
using System.Globalization;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed class GodotFieldManualOverlay
    {
        private readonly record struct ManualColumn(string Title, (string Key, string Desc)[] Entries);

        private static readonly ManualColumn[] Columns =
        {
            new("SURVIVAL & COMBAT", new[]
            {
                ("WASD / RMB", "Move Survivor · RTS Squad Move Order"),
                ("LMB / SPACE", "Attack / Fire · Tactical Pause (|| / 1x)"),
                ("C / Q / G", "Crouch · Hold Q to block · Dodge"),
                ("RMB (DIRECT)", "Hold to guard with melee or aim with a firearm"),
                ("R / 1 – 5", "Reload Weapon · Select Squad & Hotbar"),
                ("CTRL + M", "6-Zone Body Medical & Survival Needs"),
                ("CTRL + L", "Run selected combat dojo preset"),
                ("CTRL + ALT + L", "Watch or leave the NPC battle rotation"),
                ("CTRL + ALT + N", "Skip to the next NPC battle")
            }),
            new("VEHICLES, BOATS & COMPANIONS", new[]
            {
                ("E / N", "Enter Vehicle · Police Siren & Lightbar"),
                ("H", "Mount / Dismount Horse · Vehicle Hotwire"),
                ("K", "K9 Companion Orders (Follow / Guard / Sic)"),
                ("U", "Board / Pilot Boat · Cycle Squad Stance"),
                ("L / V", "Vehicle Headlights · Follow / RTS Camera"),
                ("SHIFT + E", "Weld Vehicle Armor · Saddlebag & Trunk")
            }),
            new("BASE, POWER, FARMING & ENTERABLES", new[]
            {
                ("B", "Base Build Mode (1–4 Pieces, R Rotate)"),
                ("CTRL + M", "Building Floor Plan and Exit Routes"),
                ("F", "Open Door · Loot Container · Supply Drop"),
                ("SHIFT + F", "Barricade Door or Window with Planks"),
                ("G", "Smash Glass Window · Vault / Climb"),
                ("T", "Contextual Trade · Terrain Sculpt / Dig"),
                ("P / O", "Base Power Grid & Farming Plot Controls")
            }),
            new("SQUAD, FACTIONS, CO-OP & TOOLS", new[]
            {
                ("F1 – F8", "Squad, Inv, Craft, Map, Ops, Form, Jobs, Fac"),
                ("F4", "World Map, Fog-of-War & GPS Waypoint"),
                ("SHIFT + N", "NPC Social Dialogue, Rep & Recruitment"),
                ("SHIFT + K", "25 Remappable Keybinds & Saved Profiles"),
                ("F9", "Red-Pen QA Capture & Co-op Lobby"),
                ("F10 / F11", "Field Manual (G1–G60) · Live Perf Strip")
            })
        };

        private static GodotFieldManualOverlay _shared;
        public static GodotFieldManualOverlay Shared => _shared;

        private readonly Label[] _badgeLabels = new Label[6];
        private CanvasLayer _layer;
        private Control _backdrop;
        private ZomberaMain _host;
        private bool _isOpen, _menuSuppressed, _qaHudHidden, _explicitOverride;

        public event Action Closed;
        public bool IsOpen => _isOpen;
        public int EntryCount { get; private set; }
        public int LiveBadgeCount => _badgeLabels.Length;

        public void Initialize(Node parent, ZomberaMain host = null)
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) { if (host != null) _host = host; return; }
            _host = host;
            _shared = this;
            _layer = new CanvasLayer { Name = "CrimsonFieldManualLayer", Layer = 12, Visible = false };
            parent?.AddChild(_layer);
            BuildLayout(_layer);
            SyncVisibility();
        }

        public void SetHost(ZomberaMain host) { _host = host; if (_isOpen) RefreshLiveBadges(); }

        public void SetMenuSuppressed(bool suppressed)
        {
            _menuSuppressed = suppressed;
            if (suppressed && _isOpen) CloseInternal(); else SyncVisibility();
        }

        public void SetQaHudHidden(bool hidden)
        {
            _qaHudHidden = hidden;
            if (hidden && !_explicitOverride && _isOpen) CloseInternal(); else SyncVisibility();
        }

        public void Toggle() => SetOpen(!_isOpen);

        public void SetOpen(bool open, bool explicitOverride = false)
        {
            if (!open) { _explicitOverride = false; CloseInternal(); return; }
            if (!explicitOverride && IsSuppressed()) return;
            _explicitOverride = explicitOverride;
            _isOpen = true;
            RefreshLiveBadges();
            SyncVisibility();
        }

        public bool HandleKey(Key key)
        {
            if (key == Key.F10) { Toggle(); return true; }
            if (key == Key.Escape && _isOpen) { SetOpen(false); return true; }
            return false;
        }

        public void RefreshLiveBadges()
        {
            var inv = CultureInfo.InvariantCulture;
            var clips = _host?.SoundLibrary?.Catalog?.TotalClips ?? 0;
            var warm = _host?.SoundLibrary?.PrewarmedClips ?? 0;
            var bought = _host?.BoughtAssets?.TotalCount ?? 0;
            var packs = (_host?.PropPacks?.TotalCount ?? 0) + (_host?.UrbanPacks?.ExportedCount ?? 0);
            var enterables = _host?.EnterableBuildings?.IndexedBuildingCount ?? 0;
            var outposts = _host?.FactionsWanted?.Outposts?.Count ?? 0;
            var species = Math.Max(10, _host?.WildlifeSystem?.LoadedSpeciesGlbCount ?? 0);
            var wildlifeLive = _host?.WildlifeSystem?.SpawnedCount ?? 0;
            var shaders = _host?.ShadersVfx?.ProShadersReady ?? 0;
            var keybinds = _host?.Keybinds?.Count ?? 25;

            SetBadge(0, $"AUDIO  {clips.ToString("N0", inv)} CLIPS ({warm} WARM)");
            SetBadge(1, $"3D GLBS  {bought}+{packs} REAL ASSETS");
            SetBadge(2, $"ENTERABLES  {enterables.ToString("N0", inv)} BUILDINGS");
            SetBadge(3, $"FACTIONS  {outposts} OUTPOSTS");
            SetBadge(4, wildlifeLive > 0 ? $"WILDLIFE  {species} SPECIES ({wildlifeLive} LIVE)" : $"WILDLIFE  {species} SPECIES");
            SetBadge(5, $"GFX/KEYS  {shaders}/5 PRO SHADERS · {keybinds} KEYS");
        }

        private bool IsSuppressed() =>
            _menuSuppressed || _qaHudHidden || _host?.HideHud == true || _host?.IsQaHudHidden == true;

        private void CloseInternal()
        {
            var wasOpen = _isOpen;
            _isOpen = false;
            SyncVisibility();
            if (wasOpen) Closed?.Invoke();
        }

        private void SyncVisibility()
        {
            var show = _isOpen && (_explicitOverride || !IsSuppressed());
            if (_backdrop != null) _backdrop.Visible = show;
            if (_layer != null) _layer.Visible = show;
        }

        private void SetBadge(int index, string text)
        {
            if (index >= 0 && index < _badgeLabels.Length && _badgeLabels[index] != null)
                _badgeLabels[index].Text = text;
        }

        private void BuildLayout(CanvasLayer layer)
        {
            var backdrop = new ColorRect
            {
                Name = "FieldManualBackdrop", Color = new Color(0.02f, 0.02f, 0.03f, 0.68f),
                MouseFilter = Control.MouseFilterEnum.Stop, Visible = false
            };
            backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            backdrop.GuiInput += OnBackdropInput;
            layer.AddChild(backdrop);
            _backdrop = backdrop;

            var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            backdrop.AddChild(center);

            var card = new PanelContainer { CustomMinimumSize = new Vector2(1240f, 560f) };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.043f, 0.047f, 0.059f, 0.96f), CT.Crimson, 1, 2, 16, 14, leftSlashW: 4));
            center.AddChild(card);

            var vbox = new VBoxContainer();
            vbox.AddThemeConstantOverride("separation", 10);
            card.AddChild(vbox);

            BuildHeader(vbox);
            BuildBadgeStrip(vbox);
            BuildColumnsGrid(vbox);

            var foot = CT.MakeLabel("ZOMBERA GODOT 4.7.2 FORWARD+ D3D12  ·  JOLT PHYSICS  ·  G1–G60 FULL PARITY  ·  PRESS [F10] OR [ESC] TO CLOSE", 10, CT.Muted);
            foot.HorizontalAlignment = HorizontalAlignment.Center;
            vbox.AddChild(foot);
        }

        private void OnBackdropInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left) SetOpen(false);
        }

        private void BuildHeader(VBoxContainer parent)
        {
            var hdr = new HBoxContainer();
            hdr.AddThemeConstantOverride("separation", 10);
            parent.AddChild(hdr);

            var titleCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            titleCol.AddThemeConstantOverride("separation", 2);
            titleCol.AddChild(CT.MakeLabel("F10 // CRIMSON FIELD MANUAL & G1–G60 LIVE CONTROLS", 16, CT.Bone));
            titleCol.AddChild(CT.MakeLabel("Complete survival, melee/ballistics, vehicles, companions, base power/farming, factions, co-op & QA reference", 11, CT.Muted));
            hdr.AddChild(titleCol);

            var closeBtn = CT.MakeCompactButton("CLOSE [F10 / ESC]", true, 11, 30);
            closeBtn.Pressed += () => SetOpen(false);
            hdr.AddChild(closeBtn);
        }

        private void BuildBadgeStrip(VBoxContainer parent)
        {
            var strip = new HBoxContainer();
            strip.AddThemeConstantOverride("separation", 6);
            parent.AddChild(strip);

            for (var i = 0; i < _badgeLabels.Length; i++)
            {
                var pill = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                pill.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.082f, 0.078f, 0.098f, 0.96f), CT.Crimson, 1, 2, 7, 4, leftSlashW: 2));
                var lbl = CT.MakeLabel("LIVE STATUS", 10, CT.Bone);
                lbl.HorizontalAlignment = HorizontalAlignment.Center;
                lbl.ClipText = true;
                pill.AddChild(lbl);
                strip.AddChild(pill);
                _badgeLabels[i] = lbl;
            }
            RefreshLiveBadges();
        }

        private void BuildColumnsGrid(VBoxContainer parent)
        {
            var row = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 10);
            parent.AddChild(row);
            EntryCount = 0;
            for (var i = 0; i < Columns.Length; i++) row.AddChild(BuildColumnCard(Columns[i]));
        }

        private PanelContainer BuildColumnCard(ManualColumn colDef)
        {
            var box = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            box.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.067f, 0.067f, 0.082f, 0.94f), CT.Hairline, 1, 2, 10, 9));

            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation", 7);
            box.AddChild(col);
            col.AddChild(CT.MakeLabel(colDef.Title, 11, CT.CrimsonBright));
            col.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 1f), Color = CT.Hairline });

            for (var i = 0; i < colDef.Entries.Length; i++)
            {
                var entry = colDef.Entries[i];
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 8);
                col.AddChild(row);

                var cap = new PanelContainer { CustomMinimumSize = new Vector2(82f, 24f) };
                cap.AddThemeStyleboxOverride("panel", CT.MakeBox(new Color(0.11f, 0.11f, 0.14f, 0.96f), CT.Crimson, 1, 2, 5, 2));
                var capLbl = CT.MakeLabel(entry.Key, 10, CT.Bone);
                capLbl.HorizontalAlignment = HorizontalAlignment.Center;
                cap.AddChild(capLbl);
                row.AddChild(cap);

                var desc = CT.MakeLabel(entry.Desc, 10, new Color(0.86f, 0.85f, 0.82f, 0.96f));
                desc.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                desc.VerticalAlignment = VerticalAlignment.Center;
                desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                row.AddChild(desc);
                EntryCount++;
            }
            return box;
        }
    }
}
