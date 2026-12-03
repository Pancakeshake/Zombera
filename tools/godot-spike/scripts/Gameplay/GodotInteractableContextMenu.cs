// GodotInteractableContextMenu.cs — Crimson Containment (Style 05) UI layer for
// mouse-over interactable hover badges, viewport-clamped [E] Context Action Menus
// (clickable LMB / [1]-[4] / double-tap [E] / [Esc] or RMB close), and the Room Area Loot timer bar.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct InteractableHighlightPose
    {
        public readonly Transform3D BodyTransform;
        public readonly bool ShowFrame;
        public readonly Transform3D FrameLeftTransform;
        public readonly Transform3D FrameRightTransform;
        public readonly Transform3D FrameTopTransform;

        public InteractableHighlightPose(Transform3D bodyTransform)
        {
            BodyTransform = bodyTransform; ShowFrame = false;
            FrameLeftTransform = FrameRightTransform = FrameTopTransform = Transform3D.Identity;
        }

        public InteractableHighlightPose(Transform3D body, Transform3D left, Transform3D right, Transform3D top)
        {
            BodyTransform = body; ShowFrame = true;
            FrameLeftTransform = left; FrameRightTransform = right; FrameTopTransform = top;
        }

        public static Transform3D MakeBox(Basis rot, Vector3 origin, Vector3 localOffset, Vector3 size) =>
            new(rot * Basis.FromScale(size), origin + rot * localOffset);

        public static Transform3D ComputeInteriorDoorLeafTransform(
            Vector3 basePos, float yawRad, float widthM, float heightM, float wallThickM, float swingSide, bool isOpen)
        {
            var doorW = Math.Clamp(widthM > 0.1f ? widthM : 1.10f, 0.78f, 1.80f);
            var leafH = MathF.Max(0.45f, (heightM > 0.45f ? heightM : 2.08f) - 0.02f);
            var wallT = MathF.Max(0.14f, wallThickM > 0.01f ? wallThickM : 0.16f);
            var doorBasis = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            if (!isOpen)
                return MakeBox(doorBasis, basePos, new Vector3(0f, leafH * 0.5f, 0f),
                    new Vector3(doorW - 0.02f, leafH + 0.02f, wallT + 0.075f));

            var side = swingSide < 0f ? -1f : 1f;
            var leafW = MathF.Min(0.94f, doorW - 0.06f);
            var hinge = basePos + doorBasis * new Vector3(-doorW * 0.48f, 0f, side * (wallT * 0.5f + 0.02f));
            var swingBasis = doorBasis * Basis.FromEuler(new Vector3(0f, -side * 1.536f, 0f));
            return MakeBox(swingBasis, hinge, new Vector3(leafW * 0.5f, leafH * 0.5f, 0f),
                new Vector3(leafW + 0.04f, leafH + 0.03f, 0.105f));
        }

        public static Transform3D ComputeExteriorDoorLeafTransform(EnterableBuildingProxy proxy, EnterableDoorRecord d)
        {
            var dRot = Basis.FromEuler(new Vector3(0f, proxy.YawRad + d.LocalYawRad, 0f));
            var leafW = MathF.Min(1.06f, MathF.Max(0.82f, d.WidthM - 0.04f));
            var leafH = MathF.Min(2.12f, d.HeightM > 0.45f ? d.HeightM : 2.08f);
            var hw = leafW * 0.5f;
            if (d.State == EnterableDoorState.Broken)
                return MakeBox(dRot, d.WorldPos, new Vector3(-hw * 0.6f, 0.22f, 0.18f), new Vector3(0.38f, 0.44f, 0.14f));

            var inwardAngle = -MathF.Abs(d.CurrentAngleRad);
            var hinge = d.WorldPos + dRot * new Vector3(-hw, 0f, 0f);
            var swingRot = dRot * Basis.FromEuler(new Vector3(0f, inwardAngle, 0f));
            var depth = MathF.Abs(inwardAngle) < 0.05f ? 0.28f : 0.13f;
            return MakeBox(swingRot, hinge, new Vector3(hw, leafH * 0.5f, 0f), new Vector3(leafW + 0.04f, leafH + 0.03f, depth));
        }

        public static InteractableHighlightPose BuildInteriorDoorPose(in InteractableTarget t)
        {
            var doorW = Math.Clamp(t.DoorWidthM > 0.1f ? t.DoorWidthM : 1.10f, 0.78f, 1.80f);
            var doorH = t.DoorHeightM > 0.45f ? t.DoorHeightM : 2.08f;
            var wallT = MathF.Max(0.14f, t.DoorWallThickM > 0.01f ? t.DoorWallThickM : 0.16f);
            var doorBasis = Basis.FromEuler(new Vector3(0f, t.YawRad, 0f));
            var body = ComputeInteriorDoorLeafTransform(
                t.BaseWorldPos, t.YawRad, t.DoorWidthM, t.DoorHeightM, t.DoorWallThickM, t.DoorSwingSide, t.DoorIsOpen);
            var jambX = doorW * 0.5f + 0.042f;
            var jambSz = new Vector3(0.104f, doorH + 0.018f, wallT + 0.115f);
            var left = MakeBox(doorBasis, t.BaseWorldPos, new Vector3(-jambX, doorH * 0.5f, 0f), jambSz);
            var right = MakeBox(doorBasis, t.BaseWorldPos, new Vector3(jambX, doorH * 0.5f, 0f), jambSz);
            var top = doorH > 0.90f
                ? MakeBox(doorBasis, t.BaseWorldPos, new Vector3(0f, doorH + 0.058f, 0f), new Vector3(doorW + 0.215f, 0.122f, wallT + 0.132f))
                : MakeBox(doorBasis, t.BaseWorldPos, new Vector3(0f, 0.018f, 0f), new Vector3(doorW + 0.08f, 0.032f, wallT + 0.12f));
            return new InteractableHighlightPose(body, left, right, top);
        }

        public static InteractableHighlightPose BuildExteriorDoorPose(EnterableBuildingProxy proxy, EnterableDoorRecord d)
        {
            var dRot = Basis.FromEuler(new Vector3(0f, proxy.YawRad + d.LocalYawRad, 0f));
            var leafW = MathF.Min(1.06f, MathF.Max(0.82f, d.WidthM - 0.04f));
            var leafH = MathF.Min(2.12f, d.HeightM > 0.45f ? d.HeightM : 2.08f);
            var body = ComputeExteriorDoorLeafTransform(proxy, d);
            var jambX = leafW * 0.5f + 0.075f;
            var jambSz = new Vector3(0.105f, leafH + 0.02f, 0.30f);
            var left = MakeBox(dRot, d.WorldPos, new Vector3(-jambX, leafH * 0.5f, 0f), jambSz);
            var right = MakeBox(dRot, d.WorldPos, new Vector3(jambX, leafH * 0.5f, 0f), jambSz);
            var top = MakeBox(dRot, d.WorldPos, new Vector3(0f, leafH + 0.072f, 0f), new Vector3(leafW + 0.25f, 0.115f, 0.30f));
            return new InteractableHighlightPose(body, left, right, top);
        }
    }

    public sealed class GodotInteractableContextMenu
    {
        private const int MaxOptionButtons = 4;
        private const float MenuWidthPx = 286f;
        private const float MenuPaddingPx = 14f;
        private const float BadgeMinWidthPx = 210f;
        private const string HighlightShaderPath = "res://shaders/interactable_mesh_highlight.gdshader";

        private static readonly StringName ParamHighlightColor = new("highlight_color");
        private static readonly StringName ParamPulse = new("pulse");
        private static readonly Color ColAmberBody = new(1.0f, 0.52f, 0.18f, 1.0f);
        private static readonly Color ColAmberFrame = new(1.0f, 0.60f, 0.24f, 0.68f);
        private static readonly Color ColWarnBody = new(0.98f, 0.22f, 0.26f, 1.0f);
        private static readonly Color ColWarnFrame = new(0.98f, 0.28f, 0.30f, 0.72f);

        private readonly Button[] _optionButtons = new Button[MaxOptionButtons];
        private CanvasLayer _layer;
        private PanelContainer _hoverBadge, _menuPanel, _areaBarPanel;
        private Label _hoverLabel, _menuTitle, _menuSubtitle, _areaLabel;
        private ColorRect _areaFill;
        private Node3D _highlightRoot;
        private MeshInstance3D _bodyMesh, _frameLeft, _frameRight, _frameTop;
        private Material _highlightMat, _frameMat;
        private ShaderMaterial _highlightShaderMat, _frameShaderMat;
        private StandardMaterial3D _highlightFallbackMat, _frameFallbackMat;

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

        public void UpdateHighlight3D(bool visible, in InteractableHighlightPose pose, bool isWarning, float dt)
        {
            if (_highlightRoot == null || !GodotObject.IsInstanceValid(_highlightRoot)) return;
            if (!visible) { _highlightRoot.Visible = false; return; }

            _pulseClock += Math.Clamp(dt, 0f, 0.10f);
            var pulse = 0.5f + 0.5f * MathF.Sin(_pulseClock * 4.4f);
            if (_lastHighlightWarn != isWarning) { _lastHighlightWarn = isWarning; ApplyHighlightColors(isWarning); }
            ApplyHighlightPulse(pulse);

            _highlightRoot.Visible = true;
            _bodyMesh.Transform = pose.BodyTransform;
            var showFrame = pose.ShowFrame;
            _frameLeft.Visible = _frameRight.Visible = _frameTop.Visible = showFrame;
            if (!showFrame) return;
            _frameLeft.Transform = pose.FrameLeftTransform;
            _frameRight.Transform = pose.FrameRightTransform;
            _frameTop.Transform = pose.FrameTopTransform;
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
            BuildHighlightMaterials();
            var unitBox = new BoxMesh { Size = Vector3.One };
            _highlightRoot = new Node3D { Name = "InteractableHighlight3D", Visible = false, TopLevel = true, Transform = Transform3D.Identity };
            _bodyMesh = CreateHighlightMesh("HighlightBodyMesh", unitBox, _highlightMat);
            _frameLeft = CreateHighlightMesh("HighlightFrameLeft", unitBox, _frameMat);
            _frameRight = CreateHighlightMesh("HighlightFrameRight", unitBox, _frameMat);
            _frameTop = CreateHighlightMesh("HighlightFrameTop", unitBox, _frameMat);
            _highlightRoot.AddChild(_bodyMesh);
            _highlightRoot.AddChild(_frameLeft);
            _highlightRoot.AddChild(_frameRight);
            _highlightRoot.AddChild(_frameTop);
            parent.AddChild(_highlightRoot);
        }

        private void BuildHighlightMaterials()
        {
            var shader = TryLoadHighlightShader();
            if (shader != null)
            {
                _highlightMat = _highlightShaderMat = new ShaderMaterial { Shader = shader, RenderPriority = 2 };
                _frameMat = _frameShaderMat = new ShaderMaterial { Shader = shader, RenderPriority = 1 };
            }
            else
            {
                _highlightMat = _highlightFallbackMat = MakeFallbackMat(ColAmberBody, 0.42f);
                _frameMat = _frameFallbackMat = MakeFallbackMat(ColAmberFrame, 0.28f);
            }
            _lastHighlightWarn = false;
            ApplyHighlightColors(false);
            ApplyHighlightPulse(0.5f);
        }

        private void ApplyHighlightColors(bool isWarning)
        {
            var bodyCol = isWarning ? ColWarnBody : ColAmberBody;
            var frameCol = isWarning ? ColWarnFrame : ColAmberFrame;
            if (_highlightShaderMat != null && _frameShaderMat != null)
            {
                _highlightShaderMat.SetShaderParameter(ParamHighlightColor, bodyCol);
                _frameShaderMat.SetShaderParameter(ParamHighlightColor, frameCol);
                return;
            }
            if (_highlightFallbackMat != null) { _highlightFallbackMat.AlbedoColor = new Color(bodyCol.R, bodyCol.G, bodyCol.B, 0.42f); _highlightFallbackMat.Emission = bodyCol; }
            if (_frameFallbackMat != null) { _frameFallbackMat.AlbedoColor = new Color(frameCol.R, frameCol.G, frameCol.B, 0.28f); _frameFallbackMat.Emission = frameCol; }
        }

        private void ApplyHighlightPulse(float pulse)
        {
            if (_highlightShaderMat != null && _frameShaderMat != null)
            {
                _highlightShaderMat.SetShaderParameter(ParamPulse, pulse);
                _frameShaderMat.SetShaderParameter(ParamPulse, pulse * 0.75f);
                return;
            }
            if (_highlightFallbackMat != null) _highlightFallbackMat.EmissionEnergyMultiplier = 1.15f + 0.55f * pulse;
            if (_frameFallbackMat != null) _frameFallbackMat.EmissionEnergyMultiplier = 0.85f + 0.35f * pulse;
        }

        private static Shader TryLoadHighlightShader()
        {
            var shader = ResourceLoader.Exists(HighlightShaderPath) ? ResourceLoader.Load<Shader>(HighlightShaderPath) : null;
            if (shader != null && !string.IsNullOrWhiteSpace(shader.Code)) return shader;
            var diskPath = ProjectSettings.GlobalizePath(HighlightShaderPath);
            return File.Exists(diskPath) ? new Shader { Code = File.ReadAllText(diskPath) } : null;
        }

        private static StandardMaterial3D MakeFallbackMat(Color col, float alpha) => new()
        {
            AlbedoColor = new Color(col.R, col.G, col.B, alpha), EmissionEnabled = true, Emission = col,
            EmissionEnergyMultiplier = 1.25f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };

        private static MeshInstance3D CreateHighlightMesh(string name, BoxMesh mesh, Material mat) => new()
        {
            Name = name, Mesh = mesh, MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, GIMode = GeometryInstance3D.GIModeEnum.Disabled
        };

        private void BuildHoverBadge(CanvasLayer root)
        {
            _hoverBadge = new PanelContainer { Name = "InteractHoverBadge", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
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
                Name = "InteractContextMenu", Visible = false,
                MouseFilter = Control.MouseFilterEnum.Stop, CustomMinimumSize = new Vector2(MenuWidthPx, 100f)
            };
            _menuPanel.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, borderW: 1, radius: 4, padH: 12, padV: 10, leftSlashW: 3));
            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Stop };
            vbox.AddThemeConstantOverride("separation", 5);
            _menuTitle = GodotCrimsonTheme.MakeLabel("INTERACT", 13, GodotCrimsonTheme.Bone);
            _menuSubtitle = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn);
            vbox.AddChild(_menuTitle); vbox.AddChild(_menuSubtitle); vbox.AddChild(GodotCrimsonTheme.MakeHairline());

            for (var i = 0; i < MaxOptionButtons; i++)
            {
                var btn = new Button
                {
                    Visible = false, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0f, 30f),
                    FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand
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
                Name = "AreaLootProgressBar", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -245f, OffsetRight = 245f, OffsetTop = -172f, OffsetBottom = -114f
            };
            _areaBarPanel.AddThemeStyleboxOverride("panel",
                GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, borderW: 1, radius: 4, padH: 14, padV: 8, leftSlashW: 3));
            var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            vbox.AddThemeConstantOverride("separation", 6);
            _areaLabel = GodotCrimsonTheme.MakeLabel("Scavenging Room...", 12, GodotCrimsonTheme.Bone, HorizontalAlignment.Center);
            _areaLabel.MouseFilter = Control.MouseFilterEnum.Ignore;

            var track = new ColorRect { Color = new Color(0.14f, 0.13f, 0.16f, 0.95f), CustomMinimumSize = new Vector2(0f, 9f), MouseFilter = Control.MouseFilterEnum.Ignore };
            _areaFill = new ColorRect { Color = GodotCrimsonTheme.CrimsonBright, AnchorLeft = 0f, AnchorTop = 0f, AnchorRight = 0f, AnchorBottom = 1f, MouseFilter = Control.MouseFilterEnum.Ignore };
            track.AddChild(_areaFill);
            vbox.AddChild(_areaLabel); vbox.AddChild(track);
            _areaBarPanel.AddChild(vbox);
            root.AddChild(_areaBarPanel);
        }

        private Vector2 GetViewportSize() => _layer?.GetViewport() is { } vp ? vp.GetVisibleRect().Size : new Vector2(1600f, 900f);

        private void DisposeUi()
        {
            _layer = null;
            _hoverBadge = _menuPanel = _areaBarPanel = null;
            _hoverLabel = _menuTitle = _menuSubtitle = _areaLabel = null;
            _areaFill = null;
            if (_highlightRoot != null && GodotObject.IsInstanceValid(_highlightRoot)) _highlightRoot.QueueFree();
            _highlightRoot = null;
            _bodyMesh = _frameLeft = _frameRight = _frameTop = null;
            _highlightMat = _frameMat = null;
            _highlightShaderMat = _frameShaderMat = null;
            _highlightFallbackMat = _frameFallbackMat = null;
            _lastHighlightWarn = false;
        }
    }
}
