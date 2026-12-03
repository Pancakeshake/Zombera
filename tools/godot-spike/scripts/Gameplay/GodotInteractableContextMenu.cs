// GodotInteractableContextMenu.cs — Crimson Containment (Style 05) UI layer for
// mouse-over interactable hover badges, viewport-clamped [E] Context Action Menus
// (clickable LMB / [1]-[4] / double-tap [E] / [Esc] or RMB close), and the Room Area Loot timer bar.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotInteractableContextMenu
    {
        private const int MaxOptionButtons = 4;
        private const float MenuWidthPx = 286f;
        private const float MenuPaddingPx = 14f;
        private const float BadgeMinWidthPx = 210f;

        private static readonly Color ColAmberCrimson = new(0.98f, 0.44f, 0.22f, 0.86f);
        private static readonly Color ColWarningCrimson = new(0.96f, 0.22f, 0.26f, 0.92f);

        private readonly Button[] _optionButtons = new Button[MaxOptionButtons];

        private CanvasLayer _layer;
        private PanelContainer _hoverBadge;
        private Label _hoverLabel;

        private PanelContainer _menuPanel;
        private Label _menuTitle;
        private Label _menuSubtitle;

        private PanelContainer _areaBarPanel;
        private Label _areaLabel;
        private ColorRect _areaFill;

        private Node3D _highlightRoot;
        private Node3D _bracketPivot;
        private MeshInstance3D _ringMesh;
        private StandardMaterial3D _highlightMat;

        private Action<int> _onOptionSelected;
        private string _lastHoverText = "";
        private bool _lastHoverWarn;
        private bool _lastHighlightWarn;
        private float _pulseClock;
        private int _lastAreaTenths = -1;
        private int _lastAreaContainers = -1;
        private int _lastAreaLevel = -1;
        private bool _lastAreaIndoors = true;

        public bool IsMenuVisible => _menuPanel != null && GodotObject.IsInstanceValid(_menuPanel) && _menuPanel.Visible;

        public void Initialize(Node3D parent, Action<int> onOptionSelected)
        {
            if (parent == null || _layer != null) return;
            _onOptionSelected = onOptionSelected;
            _layer = new CanvasLayer { Name = "CrimsonInteractableContextLayer", Layer = 13 };
            _layer.TreeExiting += DisposeUi;
            parent.AddChild(_layer);

            BuildHoverBadge(_layer);
            BuildContextMenu(_layer);
            BuildAreaLootBar(_layer);
            BuildHighlight3D(parent);
        }

        public void SetHoverBadge(bool visible, string text, bool isWarning, Vector2 screenPos, bool anchorAtCursor)
        {
            if (_hoverBadge == null || !GodotObject.IsInstanceValid(_hoverBadge)) return;
            if (!visible || string.IsNullOrWhiteSpace(text) || IsMenuVisible)
            {
                _hoverBadge.Visible = false;
                return;
            }

            if (_lastHoverText != text)
            {
                _lastHoverText = text;
                _hoverLabel.Text = text;
            }
            if (_lastHoverWarn != isWarning)
            {
                _lastHoverWarn = isWarning;
                _hoverLabel.AddThemeColorOverride("font_color", isWarning ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.Bone);
            }

            _hoverBadge.Visible = true;
            var vp = GetViewportSize();
            var estW = MathF.Max(BadgeMinWidthPx, text.Length * 7.6f + 28f);
            const float estH = 32f;
            _hoverBadge.Size = new Vector2(estW, estH);

            float x, y;
            if (anchorAtCursor)
            {
                x = Math.Clamp(screenPos.X + 20f, 16f, MathF.Max(16f, vp.X - estW - 16f));
                y = Math.Clamp(screenPos.Y + 18f, 16f, MathF.Max(16f, vp.Y - estH - 86f));
            }
            else
            {
                x = (vp.X - estW) * 0.5f;
                y = MathF.Max(16f, vp.Y - 134f);
            }
            _hoverBadge.Position = new Vector2(x, y);
        }

        public void OpenMenu(string title, string subtitle, IReadOnlyList<InteractableActionOption> options, Vector2 anchorScreenPos)
        {
            if (_menuPanel == null || !GodotObject.IsInstanceValid(_menuPanel) || options == null || options.Count == 0) return;

            _menuTitle.Text = string.IsNullOrWhiteSpace(title) ? "INTERACT" : title.ToUpperInvariant();
            _menuSubtitle.Text = subtitle ?? "";
            _menuSubtitle.Visible = !string.IsNullOrWhiteSpace(subtitle);

            var shownCount = Math.Min(options.Count, MaxOptionButtons);
            for (var i = 0; i < MaxOptionButtons; i++)
            {
                var btn = _optionButtons[i];
                if (i < shownCount)
                {
                    var opt = options[i];
                    var suffix = i == 0 ? "  [E]" : "";
                    btn.Text = $"[{i + 1}] {opt.Label}{suffix}";
                    btn.Visible = true;
                    btn.Disabled = !opt.Enabled;
                    GodotCrimsonTheme.ApplyButtonTheme(btn, active: i == 0 && !opt.IsDanger, fontSize: 12, padH: 10, padV: 6);
                    if (opt.IsDanger) btn.AddThemeColorOverride("font_color", GodotCrimsonTheme.CrimsonBright);
                }
                else
                {
                    btn.Visible = false;
                }
            }

            if (_hoverBadge != null) _hoverBadge.Visible = false;
            _menuPanel.Visible = true;

            var estHeight = 76f + shownCount * 36f;
            var vp = GetViewportSize();
            _menuPanel.Size = new Vector2(MenuWidthPx, estHeight);
            var px = Math.Clamp(anchorScreenPos.X + 16f, MenuPaddingPx, MathF.Max(MenuPaddingPx, vp.X - MenuWidthPx - MenuPaddingPx));
            var py = Math.Clamp(anchorScreenPos.Y - 14f, MenuPaddingPx, MathF.Max(MenuPaddingPx, vp.Y - estHeight - MenuPaddingPx));
            _menuPanel.Position = new Vector2(px, py);
        }

        public void CloseMenu()
        {
            if (_menuPanel != null && GodotObject.IsInstanceValid(_menuPanel)) _menuPanel.Visible = false;
        }

        public bool ContainsMenuScreenPoint(Vector2 screenPos) =>
            IsMenuVisible && _menuPanel.GetGlobalRect().HasPoint(screenPos);

        public void UpdateAreaLootProgress(
            bool active, float progress01, float remainingSec, int containerCount, int scavengingLevel, bool isIndoors)
        {
            if (_areaBarPanel == null || !GodotObject.IsInstanceValid(_areaBarPanel)) return;
            if (!active)
            {
                _areaBarPanel.Visible = false;
                _lastAreaTenths = -1;
                return;
            }

            _areaBarPanel.Visible = true;
            var clamped = Math.Clamp(progress01, 0f, 1f);
            if (_areaFill != null) _areaFill.AnchorRight = clamped;

            var tenths = Math.Max(0, (int)MathF.Ceiling(remainingSec * 10f));
            if (tenths != _lastAreaTenths || containerCount != _lastAreaContainers
                || scavengingLevel != _lastAreaLevel || isIndoors != _lastAreaIndoors)
            {
                _lastAreaTenths = tenths;
                _lastAreaContainers = containerCount;
                _lastAreaLevel = scavengingLevel;
                _lastAreaIndoors = isIndoors;
                var scope = isIndoors ? "Room" : "Area";
                var unit = containerCount == 1 ? "container" : "containers";
                var remText = (tenths * 0.1f).ToString("F1", CultureInfo.InvariantCulture);
                _areaLabel.Text = $"Scavenging {scope} ({containerCount} {unit}) · {remText}s left · Scavenging Lv {scavengingLevel} · [Esc] Cancel";
            }
        }

        public void UpdateHighlight3D(
            bool visible, Vector3 baseWorldPos, float yawRad, InteractableKind kind, bool isWarning, float dt)
        {
            if (_highlightRoot == null || !GodotObject.IsInstanceValid(_highlightRoot)) return;
            if (!visible) { _highlightRoot.Visible = false; return; }

            _pulseClock += Math.Clamp(dt, 0f, 0.10f);
            var pulse = 0.5f + 0.5f * MathF.Sin(_pulseClock * 5.2f);
            var bob = MathF.Sin(_pulseClock * 3.8f) * 0.04f;
            if (_lastHighlightWarn != isWarning)
            {
                _lastHighlightWarn = isWarning;
                var col = isWarning ? ColWarningCrimson : ColAmberCrimson;
                _highlightMat.AlbedoColor = col;
                _highlightMat.Emission = col;
            }
            _highlightMat.EmissionEnergyMultiplier = 1.15f + 0.90f * pulse;

            ResolveHighlightDimensions(kind, out var ringScale, out var bracketScale, out var bracketBaseY);
            var pulseMult = 1.0f + 0.055f * pulse;
            _highlightRoot.Visible = true;
            _highlightRoot.GlobalPosition = baseWorldPos;
            _highlightRoot.Rotation = new Vector3(0f, yawRad, 0f);
            _ringMesh.Position = new Vector3(0f, kind == InteractableKind.Window ? 0.06f : 0.04f, 0f);
            _ringMesh.Scale = new Vector3(ringScale.X * pulseMult, 1f, ringScale.Z * pulseMult);
            _bracketPivot.Position = new Vector3(0f, bracketBaseY + bob, 0f);
            _bracketPivot.Scale = bracketScale;
        }

        public void HideAll()
        {
            if (_hoverBadge != null && GodotObject.IsInstanceValid(_hoverBadge)) _hoverBadge.Visible = false;
            if (_menuPanel != null && GodotObject.IsInstanceValid(_menuPanel)) _menuPanel.Visible = false;
            if (_areaBarPanel != null && GodotObject.IsInstanceValid(_areaBarPanel)) _areaBarPanel.Visible = false;
            if (_highlightRoot != null && GodotObject.IsInstanceValid(_highlightRoot)) _highlightRoot.Visible = false;
        }

        private void BuildHighlight3D(Node3D parent)
        {
            _highlightMat = new StandardMaterial3D
            {
                AlbedoColor = ColAmberCrimson,
                EmissionEnabled = true,
                Emission = ColAmberCrimson,
                EmissionEnergyMultiplier = 1.4f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };

            _highlightRoot = new Node3D { Name = "InteractableHighlight3D", Visible = false };
            _ringMesh = new MeshInstance3D
            {
                Name = "HighlightRing",
                Mesh = new TorusMesh { InnerRadius = 0.44f, OuterRadius = 0.56f, Rings = 20, RingSegments = 8 },
                MaterialOverride = _highlightMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _highlightRoot.AddChild(_ringMesh);

            _bracketPivot = new Node3D { Name = "HighlightBracketFrame" };
            var pillarMesh = new BoxMesh { Size = new Vector3(0.045f, 1.0f, 0.045f) };
            var capXMesh = new BoxMesh { Size = new Vector3(0.24f, 0.04f, 0.04f) };
            for (var sx = -1; sx <= 1; sx += 2)
            {
                for (var sz = -1; sz <= 1; sz += 2)
                {
                    _bracketPivot.AddChild(new MeshInstance3D
                    {
                        Mesh = pillarMesh,
                        MaterialOverride = _highlightMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Position = new Vector3(sx * 0.5f, 0.5f, sz * 0.5f)
                    });
                    _bracketPivot.AddChild(new MeshInstance3D
                    {
                        Mesh = capXMesh,
                        MaterialOverride = _highlightMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Position = new Vector3(sx * 0.40f, 1.0f, sz * 0.5f)
                    });
                }
            }
            _highlightRoot.AddChild(_bracketPivot);
            parent.AddChild(_highlightRoot);
        }

        private static void ResolveHighlightDimensions(
            InteractableKind kind, out Vector3 ringScale, out Vector3 bracketScale, out float bracketBaseY)
        {
            switch (kind)
            {
                case InteractableKind.Door:
                    ringScale = new Vector3(1.18f, 1f, 1.18f);
                    bracketScale = new Vector3(1.12f, 2.05f, 0.42f);
                    bracketBaseY = 0.04f;
                    return;
                case InteractableKind.Window:
                    ringScale = new Vector3(1.22f, 1f, 0.85f);
                    bracketScale = new Vector3(1.36f, 1.15f, 0.40f);
                    bracketBaseY = 0.90f;
                    return;
                case InteractableKind.Vehicle:
                    ringScale = new Vector3(2.30f, 1f, 4.35f);
                    bracketScale = new Vector3(2.15f, 1.48f, 4.30f);
                    bracketBaseY = 0.08f;
                    return;
                default:
                    ringScale = new Vector3(0.95f, 1f, 0.95f);
                    bracketScale = new Vector3(0.92f, 1.05f, 0.92f);
                    bracketBaseY = 0.04f;
                    return;
            }
        }

        private void BuildHoverBadge(CanvasLayer root)
        {
            _hoverBadge = new PanelContainer
            {
                Name = "InteractHoverBadge",
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _hoverBadge.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, borderW: 1, radius: 3, padH: 12, padV: 6, leftSlashW: 3));
            _hoverLabel = GodotCrimsonTheme.MakeLabel("", 12, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _hoverLabel.VerticalAlignment = VerticalAlignment.Center;
            _hoverLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
            _hoverBadge.AddChild(_hoverLabel);
            root.AddChild(_hoverBadge);
        }

        private void BuildContextMenu(CanvasLayer root)
        {
            _menuPanel = new PanelContainer
            {
                Name = "InteractContextMenu",
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Stop,
                CustomMinimumSize = new Vector2(MenuWidthPx, 100f)
            };
            _menuPanel.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, borderW: 1, radius: 4, padH: 12, padV: 10, leftSlashW: 3));

            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop };
            vbox.AddThemeConstantOverride("separation", 5);

            _menuTitle = GodotCrimsonTheme.MakeLabel("INTERACT", 13, GodotCrimsonTheme.Bone);
            _menuSubtitle = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn);
            vbox.AddChild(_menuTitle);
            vbox.AddChild(_menuSubtitle);
            vbox.AddChild(GodotCrimsonTheme.MakeHairline());

            for (var i = 0; i < MaxOptionButtons; i++)
            {
                var btn = new Button
                {
                    Visible = false,
                    Alignment = HorizontalAlignment.Left,
                    CustomMinimumSize = new Vector2(0f, 30f),
                    FocusMode = Control.FocusModeEnum.None,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand
                };
                var idx = i;
                btn.Pressed += () => _onOptionSelected?.Invoke(idx);
                _optionButtons[i] = btn;
                vbox.AddChild(btn);
            }

            vbox.AddChild(GodotCrimsonTheme.MakeHairline());
            var hint = GodotCrimsonTheme.MakeLabel("[1-4] Select · [E] Quick Primary · [Esc/RMB] Close", 10, GodotCrimsonTheme.Muted);
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            vbox.AddChild(hint);

            _menuPanel.AddChild(vbox);
            root.AddChild(_menuPanel);
        }

        private void BuildAreaLootBar(CanvasLayer root)
        {
            _areaBarPanel = new PanelContainer
            {
                Name = "AreaLootProgressBar",
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -245f, OffsetRight = 245f, OffsetTop = -172f, OffsetBottom = -114f
            };
            _areaBarPanel.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, borderW: 1, radius: 4, padH: 14, padV: 8, leftSlashW: 3));

            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 6);
            _areaLabel = GodotCrimsonTheme.MakeLabel("Scavenging Room...", 12, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _areaLabel.MouseFilter = Control.MouseFilterEnum.Ignore;

            var track = new ColorRect
            {
                Color = new Color(0.14f, 0.13f, 0.16f, 0.95f),
                CustomMinimumSize = new Vector2(0f, 9f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _areaFill = new ColorRect
            {
                Color = GodotCrimsonTheme.CrimsonBright,
                AnchorLeft = 0f, AnchorTop = 0f, AnchorRight = 0f, AnchorBottom = 1f,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            track.AddChild(_areaFill);

            vbox.AddChild(_areaLabel);
            vbox.AddChild(track);
            _areaBarPanel.AddChild(vbox);
            root.AddChild(_areaBarPanel);
        }

        private Vector2 GetViewportSize()
        {
            var vp = _layer?.GetViewport();
            return vp != null ? vp.GetVisibleRect().Size : new Vector2(1600f, 900f);
        }

        private void DisposeUi()
        {
            _layer = null;
            _hoverBadge = null;
            _hoverLabel = null;
            _menuPanel = null;
            _menuTitle = null;
            _menuSubtitle = null;
            _areaBarPanel = null;
            _areaLabel = null;
            _areaFill = null;
            if (_highlightRoot != null && GodotObject.IsInstanceValid(_highlightRoot)) _highlightRoot.QueueFree();
            _highlightRoot = null;
            _bracketPivot = null;
            _ringMesh = null;
            _highlightMat = null;
        }
    }
}
