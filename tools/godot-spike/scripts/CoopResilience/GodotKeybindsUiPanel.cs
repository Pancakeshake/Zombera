// GodotKeybindsUiPanel.cs — G57 Crimson Containment remappable keybinds modal for all 25 bindings.
// Lists every action from GodotKeybindRemappingService, supports click-to-capture with automatic
// conflict swapping, ResetToDefaults(), and atomic JSON save/load. Zero GPU, headless-safe.
using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKeybindsUiPanel : Control
    {
        private readonly Dictionary<string, Button> _keyButtons = new(StringComparer.Ordinal);
        private GodotKeybindRemappingService _keybinds;
        private PanelContainer _modal;
        private VBoxContainer _listBox;
        private Label _statusLbl;
        private Label _headerLbl;
        private string _listeningActionId;

        public bool IsOpen => _modal?.Visible == true;
        public bool IsListening => !string.IsNullOrEmpty(_listeningActionId);
        public int RowCount => _keyButtons.Count;
        public string StatusBannerText => _statusLbl?.Text ?? string.Empty;

        public void Initialize(ZomberaMain host, GodotKeybindRemappingService keybinds)
        {
            _keybinds = keybinds;
            Name = "CoopKeybindsUiHost";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);

            if (host != null)
            {
                var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
                if (hudLayer != null) hudLayer.AddChild(this);
                else { var fb = new CanvasLayer { Name = "CoopKeybindsLayer", Layer = 6 }; host.AddChild(fb); fb.AddChild(this); }
            }

            BuildModalLayout();
            RebuildRows();
            Close();
        }

        public void Open()
        {
            if (_modal == null) return;
            _listeningActionId = null;
            RefreshRows();
            _modal.Visible = true;
            MouseFilter = MouseFilterEnum.Stop;
        }

        public void Close()
        {
            _listeningActionId = null;
            if (_modal != null) _modal.Visible = false;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public void Toggle() { if (IsOpen) Close(); else Open(); }

        public void BeginCapture(string actionId)
        {
            if (string.IsNullOrWhiteSpace(actionId) || !_keyButtons.ContainsKey(actionId)) return;
            _listeningActionId = actionId;
            _statusLbl.Text = $"PRESS ANY KEY FOR {FormatActionName(actionId).ToUpperInvariant()} (ESC TO CANCEL)";
            RefreshRows();
        }

        public bool ApplyCapturedKey(Key key, KeyModifierMask modifiers = 0)
        {
            if (string.IsNullOrEmpty(_listeningActionId) || _keybinds == null) return false;
            if (key == Key.Escape)
            {
                _listeningActionId = null;
                _statusLbl.Text = "Key capture cancelled.";
                RefreshRows();
                return true;
            }
            if (key is Key.None or Key.Shift or Key.Ctrl or Key.Alt or Key.Meta) return false;

            var targetId = _listeningActionId;
            _listeningActionId = null;
            if (!_keybinds.RemapAction(targetId, key, out var swappedWith, modifiers)) return false;
            var saved = _keybinds.SaveToDisk();
            var chord = FormatChord(key, modifiers);
            _statusLbl.Text = string.IsNullOrEmpty(swappedWith)
                ? $"Bound {FormatActionName(targetId)} -> [{chord}]" + (saved ? " · Saved" : "")
                : $"Bound {FormatActionName(targetId)} -> [{chord}] (swapped with {FormatActionName(swappedWith)})" + (saved ? " · Saved" : "");
            RefreshRows();
            return true;
        }

        public bool HandleKeyEvent(InputEventKey keyEvent)
        {
            if (!IsOpen || keyEvent == null || !keyEvent.Pressed || keyEvent.Echo) return false;
            if (IsListening)
            {
                KeyModifierMask mods = 0;
                if (keyEvent.CtrlPressed) mods |= KeyModifierMask.MaskCtrl;
                if (keyEvent.ShiftPressed) mods |= KeyModifierMask.MaskShift;
                if (keyEvent.AltPressed) mods |= KeyModifierMask.MaskAlt;
                return ApplyCapturedKey(keyEvent.Keycode, mods);
            }
            if (keyEvent.Keycode == Key.Escape) { Close(); return true; }
            return false;
        }

        public void ResetAllToDefaults()
        {
            if (_keybinds == null) return;
            _listeningActionId = null;
            _keybinds.ResetToDefaults();
            var saved = _keybinds.SaveToDisk();
            _statusLbl.Text = $"Reset all {_keybinds.Count} keybinds to defaults" + (saved ? " · Saved" : "");
            RefreshRows();
        }

        public void RefreshRows()
        {
            if (_keybinds == null) return;
            if (_headerLbl != null) _headerLbl.Text = $"KEYBINDS · {_keybinds.Count} ACTIONS";
            var bindings = _keybinds.AllBindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var e = bindings[i];
                if (!_keyButtons.TryGetValue(e.ActionId, out var btn)) continue;
                var listening = e.ActionId == _listeningActionId;
                btn.Text = listening ? "PRESS KEY..." : $"[{FormatChord(e.BoundKey, e.Modifiers)}]";
                CT.ApplyButtonTheme(btn, listening, fontSize: 11, padH: 8, padV: 3);
            }
        }

        private void BuildModalLayout()
        {
            _modal = new PanelContainer
            {
                Name = "KeybindsModal",
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -280f, OffsetRight = 280f, OffsetTop = -255f, OffsetBottom = 255f,
                Visible = false
            };
            _modal.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Crimson, 1, 2, 14, 12, leftSlashW: 3));
            AddChild(_modal);

            var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            root.AddThemeConstantOverride("separation", 8);
            _modal.AddChild(root);

            var header = new HBoxContainer();
            _headerLbl = CT.MakeLabel($"KEYBINDS · {_keybinds?.Count ?? 25} ACTIONS", 14, CT.Bone);
            _headerLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            header.AddChild(_headerLbl);
            var closeBtn = CT.MakeCompactButton("X", active: false, fontSize: 12, minH: 26);
            closeBtn.CustomMinimumSize = new Vector2(30f, 26f);
            closeBtn.Pressed += Close;
            header.AddChild(closeBtn);
            root.AddChild(header);

            _statusLbl = CT.MakeLabel("Click any action to rebind · conflicts auto-swap cleanly", 11, CT.Muted);
            root.AddChild(_statusLbl);
            root.AddChild(CT.MakeHairline());

            var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0f, 355f) };
            _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _listBox.AddThemeConstantOverride("separation", 4);
            scroll.AddChild(_listBox);
            root.AddChild(scroll);

            root.AddChild(CT.MakeHairline());
            var footer = new HBoxContainer();
            footer.AddThemeConstantOverride("separation", 8);
            var resetBtn = CT.MakeCompactButton("RESET DEFAULTS", active: false, fontSize: 12, minH: 30);
            resetBtn.Pressed += ResetAllToDefaults;
            footer.AddChild(resetBtn);

            var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            footer.AddChild(spacer);

            var saveCloseBtn = CT.MakeCompactButton("SAVE & CLOSE", active: true, fontSize: 12, minH: 30);
            saveCloseBtn.Pressed += () => { _keybinds?.SaveToDisk(); Close(); };
            footer.AddChild(saveCloseBtn);
            root.AddChild(footer);
        }

        private void RebuildRows()
        {
            _keyButtons.Clear();
            if (_listBox == null || _keybinds == null) return;
            foreach (var child in _listBox.GetChildren()) child.QueueFree();

            var bindings = _keybinds.AllBindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var entry = bindings[i];
                var actionId = entry.ActionId;
                var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                row.AddThemeConstantOverride("separation", 8);

                var nameLbl = CT.MakeLabel(FormatActionName(actionId), 12, CT.Bone);
                nameLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(nameLbl);

                var defLbl = CT.MakeLabel($"DEF {entry.DefaultKey}", 10, CT.Muted);
                defLbl.CustomMinimumSize = new Vector2(76f, 0f);
                row.AddChild(defLbl);

                var btn = CT.MakeCompactButton($"[{FormatChord(entry.BoundKey, entry.Modifiers)}]", active: false, fontSize: 11, minH: 26);
                btn.CustomMinimumSize = new Vector2(118f, 26f);
                btn.Pressed += () => BeginCapture(actionId);
                row.AddChild(btn);

                _keyButtons[actionId] = btn;
                _listBox.AddChild(row);
            }
        }

        private static string FormatActionName(string actionId)
        {
            if (string.IsNullOrEmpty(actionId)) return string.Empty;
            var sb = new StringBuilder(actionId.Length + 4);
            for (var i = 0; i < actionId.Length; i++)
            {
                var ch = actionId[i];
                if (i > 0 && char.IsUpper(ch) && !char.IsUpper(actionId[i - 1])) sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string FormatChord(Key key, KeyModifierMask mods)
        {
            var sb = new StringBuilder(16);
            if ((mods & KeyModifierMask.MaskCtrl) != 0) sb.Append("CTRL+");
            if ((mods & KeyModifierMask.MaskShift) != 0) sb.Append("SHIFT+");
            if ((mods & KeyModifierMask.MaskAlt) != 0) sb.Append("ALT+");
            sb.Append(key.ToString().ToUpperInvariant());
            return sb.ToString();
        }
    }
}
