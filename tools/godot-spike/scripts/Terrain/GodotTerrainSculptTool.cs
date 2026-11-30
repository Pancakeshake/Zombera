// GodotTerrainSculptTool.cs — Interactive in-game Terrain Sculpt Tool (hotkey T in Playing state
// or HTTP POST /terrain/tool): live Jolt/walkable raycast, terrain-hugging 3D glowing radius ring
// (green Raise, amber Dig/Trench, cyan Level/Smooth), and Crimson-styled bottom-left brush toolbar.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotTerrainSculptTool
    {
        private const int RingSegments = 48;
        private const float MinRadius = 2.0f, MaxRadius = 12.0f, RayLength = 650f;

        private static readonly string[] ModeKeys = { "dig", "trench", "raise", "level", "smooth" };
        private static readonly string[] ModeLabels = { "Dig", "Trench", "Raise", "Level", "Smooth" };
        private static readonly Color ColRaise = new(0.22f, 0.88f, 0.48f, 0.92f), ColDig = new(0.96f, 0.66f, 0.16f, 0.92f), ColLevel = new(0.22f, 0.80f, 0.98f, 0.92f);

        private GodotLandscapingController _landscaping;
        private ZomberaCameraController _camera;
        private GodotPhysicsAndNavSystem _physicsNav;
        private MeshInstance3D _ringNode;
        private ImmediateMesh _ringMesh;
        private StandardMaterial3D _ringMat;
        private CanvasLayer _layer;
        private PanelContainer _toolbar;
        private Button[] _modeButtons;
        private Button _undoBtn, _redoBtn;
        private Label _radiusLbl, _statsLbl;
        private int _modeIdx;
        private float _radius = 4.5f, _depth = 1.0f, _yawDeg;
        private Vector3 _hitPos;
        private bool _hasHit, _active;

        public bool IsActive => _active;
        public string ActiveMode => ModeKeys[_modeIdx];
        public float BrushRadius => _radius;
        public float BrushDepth => _depth;

        public void Initialize(
            Node3D parent, GodotLandscapingController landscaping,
            ZomberaCameraController camera, GodotPhysicsAndNavSystem physicsNav)
        {
            _landscaping = landscaping;
            _camera = camera;
            _physicsNav = physicsNav;
            BuildBrushRing(parent);
            BuildToolbarUi(parent);
            SetActive(false);
        }

        public void SetActive(bool active)
        {
            _active = active;
            if (_toolbar != null) _toolbar.Visible = active;
            if (_ringNode != null) _ringNode.Visible = active && _hasHit;
            if (!active) return;

            if (_camera != null)
            {
                var t = _camera.TargetXZ;
                _hitPos = new Vector3(t.X, _landscaping.SampleModifiedHeight(t.X, t.Y), t.Y);
                _hasHit = true;
                RebuildBrushRing();
            }
            RefreshUi();
        }

        public void Configure(bool? active, string mode, float? radius, float? depth, float? yawDeg)
        {
            if (!string.IsNullOrWhiteSpace(mode)) SelectModeByName(mode);
            if (radius.HasValue) _radius = Math.Clamp(radius.Value, MinRadius, MaxRadius);
            if (depth.HasValue) _depth = Math.Clamp(depth.Value, 0.1f, 3.5f);
            if (yawDeg.HasValue) _yawDeg = yawDeg.Value;
            if (active.HasValue) SetActive(active.Value);
            else if (_active) { RebuildBrushRing(); RefreshUi(); }
        }

        public bool HandleInput(InputEvent ev, bool isPlayingState)
        {
            if (ev is InputEventKey key && key.Pressed && !key.Echo)
                return HandleKey(key, isPlayingState);

            if (!_active || !isPlayingState) return false;
            if (ev is InputEventMouseMotion mm) { UpdateRaycast(mm.Position); return false; }
            if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                if (IsOverToolbar(mb.Position)) return false;
                UpdateRaycast(mb.Position);
                if (!_hasHit) return true;
                _landscaping.ApplyEdit(ModeKeys[_modeIdx], _hitPos.X, _hitPos.Z, _radius, _depth, _yawDeg);
                _hitPos.Y = _landscaping.SampleModifiedHeight(_hitPos.X, _hitPos.Z);
                RebuildBrushRing();
                RefreshUi();
                return true;
            }
            return false;
        }

        public void RefreshUi()
        {
            if (_toolbar == null || !_active) return;
            for (var i = 0; i < _modeButtons.Length; i++)
                GodotCrimsonTheme.ApplyButtonTheme(_modeButtons[i], i == _modeIdx, fontSize: 12, padH: 9, padV: 4);

            var s = _landscaping.GetStateSnapshot();
            _radiusLbl.Text = $"R: {_radius:F1}m";
            _undoBtn.Disabled = !s.CanUndo;
            _redoBtn.Disabled = !s.CanRedo;
            _statsLbl.Text =
                $"Cut: {s.TotalCutM3:F1} m\u00b3 | Fill: {s.TotalFillM3:F1} m\u00b3 | Soil: {s.SoilDirtUnits:+0;-0;0} u | Undo: {s.UndoCount}/{GodotLandscapingSurfaceAdapter.MaxUndoSteps}";
        }

        private bool HandleKey(InputEventKey key, bool isPlayingState)
        {
            if (key.Keycode == Key.T && isPlayingState) { SetActive(!_active); return true; }
            if (!_active || !isPlayingState) return false;

            if (key.Keycode == Key.Escape) { SetActive(false); return true; }
            if (key.CtrlPressed && key.Keycode == Key.Z) { PerformUndo(); return true; }
            if (key.CtrlPressed && key.Keycode == Key.Y) { PerformRedo(); return true; }
            if (key.Keycode == Key.Bracketleft) { AdjustRadius(-1f); return true; }
            if (key.Keycode == Key.Bracketright) { AdjustRadius(1f); return true; }
            if (key.Keycode == Key.R) { _yawDeg = (_yawDeg + 30f) % 360f; RebuildBrushRing(); return true; }
            return false;
        }

        private void UpdateRaycast(Vector2 screenPos)
        {
            var cam = _camera?.Camera;
            if (cam == null) return;
            var origin = cam.ProjectRayOrigin(screenPos);
            var dir = cam.ProjectRayNormal(screenPos);
            if (_physicsNav != null && _physicsNav.TryRaycastWorld(origin, origin + dir * RayLength, out var hit, out _, out _))
            {
                _hitPos = new Vector3(hit.X, _landscaping.SampleModifiedHeight(hit.X, hit.Z), hit.Z);
                _hasHit = true;
                RebuildBrushRing();
                return;
            }
            if (dir.Y >= -0.01f) return;
            var baseY = _landscaping.SampleModifiedHeight(_camera.TargetXZ.X, _camera.TargetXZ.Y);
            var t = (baseY - origin.Y) / dir.Y;
            if (t <= 0f || t > RayLength) return;
            var p = origin + dir * t;
            _hitPos = new Vector3(p.X, _landscaping.SampleModifiedHeight(p.X, p.Z), p.Z);
            _hasHit = true;
            RebuildBrushRing();
        }

        private void BuildBrushRing(Node3D parent)
        {
            _ringMesh = new ImmediateMesh();
            _ringMat = new StandardMaterial3D
            {
                AlbedoColor = ColDig,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _ringNode = new MeshInstance3D
            {
                Name = "TerrainSculptBrushRing",
                Mesh = _ringMesh,
                MaterialOverride = _ringMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            parent.AddChild(_ringNode);
        }

        private void RebuildBrushRing()
        {
            if (_ringMesh == null || _ringNode == null) return;
            _ringNode.Visible = _active && _hasHit;
            if (!_ringNode.Visible) return;

            _ringMat.AlbedoColor = _modeIdx == 2 ? ColRaise : (_modeIdx >= 3 ? ColLevel : ColDig);
            _ringMesh.ClearSurfaces();
            _ringMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
            DrawRingLoop(_radius, 0.10f);
            _ringMesh.SurfaceEnd();

            _ringMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
            DrawRingLoop(_radius * 0.55f, 0.10f);
            _ringMesh.SurfaceEnd();
        }

        private void DrawRingLoop(float r, float yLift)
        {
            var isTrench = _modeIdx == 1;
            var halfW = isTrench ? MathF.Max(1.1f, r * 0.325f) : r;
            var halfL = isTrench ? MathF.Max(2.0f, r * 1.2f) : r;
            var rad = Mathf.DegToRad(_yawDeg);
            var cos = MathF.Cos(rad); var sin = MathF.Sin(rad);
            var steps = isTrench ? 4 : RingSegments;
            for (var i = 0; i <= steps; i++)
            {
                float lx, lz;
                if (isTrench)
                {
                    var k = i & 3;
                    lx = (k == 0 || k == 3) ? -halfW : halfW;
                    lz = (k == 0 || k == 1) ? -halfL : halfL;
                }
                else
                {
                    var a = (i / (float)steps) * MathF.Tau;
                    lx = MathF.Cos(a) * r; lz = MathF.Sin(a) * r;
                }
                var wx = _hitPos.X + lx * cos - lz * sin;
                var wz = _hitPos.Z + lx * sin + lz * cos;
                _ringMesh.SurfaceAddVertex(new Vector3(wx, _landscaping.SampleModifiedHeight(wx, wz) + yLift, wz));
            }
        }

        private void BuildToolbarUi(Node3D parent)
        {
            _layer = new CanvasLayer { Name = "TerrainSculptLayer", Layer = 24 };
            parent.AddChild(_layer);

            _toolbar = new PanelContainer { Name = "TerrainSculptToolbar", Visible = false };
            _toolbar.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
            _toolbar.OffsetLeft = 18; _toolbar.OffsetTop = -222;
            _toolbar.OffsetRight = 468; _toolbar.OffsetBottom = -114;
            _toolbar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Crimson, 1, 2, 10, 8, 3));
            _layer.AddChild(_toolbar);

            var vbox = new VBoxContainer(); vbox.AddThemeConstantOverride("separation", 5);
            _toolbar.AddChild(vbox);
            vbox.AddChild(GodotCrimsonTheme.MakeLabel("TERRAIN SCULPT [T]  |  LMB Sculpt  |  [ / ] Radius  |  Ctrl+Z/Y", 11, GodotCrimsonTheme.CrimsonBright));

            var modeRow = new HBoxContainer(); modeRow.AddThemeConstantOverride("separation", 4);
            vbox.AddChild(modeRow);
            _modeButtons = new Button[ModeKeys.Length];
            for (var i = 0; i < ModeKeys.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(ModeLabels[i], i == 0, 12, 24);
                btn.Pressed += () => { _modeIdx = idx; RebuildBrushRing(); RefreshUi(); };
                modeRow.AddChild(btn);
                _modeButtons[i] = btn;
            }

            var ctrlRow = new HBoxContainer(); ctrlRow.AddThemeConstantOverride("separation", 6);
            vbox.AddChild(ctrlRow);
            _undoBtn = GodotCrimsonTheme.MakeCompactButton("Undo", false, 12, 24);
            _undoBtn.Pressed += PerformUndo; ctrlRow.AddChild(_undoBtn);
            _redoBtn = GodotCrimsonTheme.MakeCompactButton("Redo", false, 12, 24);
            _redoBtn.Pressed += PerformRedo; ctrlRow.AddChild(_redoBtn);
            var fortBtn = GodotCrimsonTheme.MakeCompactButton("Fortify", false, 12, 24);
            fortBtn.Pressed += PerformFortify; ctrlRow.AddChild(fortBtn);

            var decBtn = GodotCrimsonTheme.MakeCompactButton("R-", false, 12, 24);
            decBtn.Pressed += () => AdjustRadius(-1f); ctrlRow.AddChild(decBtn);
            _radiusLbl = GodotCrimsonTheme.MakeLabel("R: 4.5m", 12, GodotCrimsonTheme.Bone);
            ctrlRow.AddChild(_radiusLbl);
            var incBtn = GodotCrimsonTheme.MakeCompactButton("R+", false, 12, 24);
            incBtn.Pressed += () => AdjustRadius(1f); ctrlRow.AddChild(incBtn);

            _statsLbl = GodotCrimsonTheme.MakeLabel("Cut: 0.0 m\u00b3 | Fill: 0.0 m\u00b3 | Soil: 0 u", 11, GodotCrimsonTheme.Muted);
            vbox.AddChild(_statsLbl);
        }

        private void PerformUndo() { if (_landscaping.Undo()) { RebuildBrushRing(); RefreshUi(); } }
        private void PerformRedo() { if (_landscaping.Redo()) { RebuildBrushRing(); RefreshUi(); } }
        private void PerformFortify()
        {
            var pt = _hasHit ? new Vector2(_hitPos.X, _hitPos.Z) : (_camera?.TargetXZ ?? Vector2.Zero);
            _landscaping.FortifyTrench(pt.X, pt.Y, 13f);
            RefreshUi();
        }
        private void AdjustRadius(float delta) { _radius = Math.Clamp(_radius + delta, MinRadius, MaxRadius); RebuildBrushRing(); RefreshUi(); }

        private void SelectModeByName(string mode)
        {
            var m = mode.Trim().ToLowerInvariant();
            for (var i = 0; i < ModeKeys.Length; i++)
                if (ModeKeys[i] == m) { _modeIdx = i; return; }
        }

        private bool IsOverToolbar(Vector2 pos) => _toolbar != null && _toolbar.Visible && _toolbar.GetGlobalRect().HasPoint(pos);
    }
}
