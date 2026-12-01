// GodotSquadFormationVisuals.cs — 3D glowing squad selection ground rings (#1-#4),
// active member highlight pulse, and tactical formation preview pips + connector rails
// (Hold, Follow, Wedge, Line, Circle), automatically hidden when HideHud or menus are active.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotSquadFormationVisuals
    {
        public const int MaxSquadMembers = 4;

        private static readonly Color SelectedRingColor = new(0.20f, 0.96f, 0.58f, 0.94f);
        private static readonly Color SelectedPulseColor = new(1.00f, 0.82f, 0.28f, 0.78f);
        private static readonly Color AllyRingColor = new(0.26f, 0.74f, 0.96f, 0.62f);
        private static readonly Color FormationPipColor = new(0.98f, 0.74f, 0.24f, 0.90f);
        private static readonly Color FormationRailColor = new(0.95f, 0.68f, 0.22f, 0.52f);

        private readonly Node3D[] _ringRoots = new Node3D[MaxSquadMembers];
        private readonly MeshInstance3D[] _ringMeshes = new MeshInstance3D[MaxSquadMembers];
        private readonly MeshInstance3D[] _pulseRings = new MeshInstance3D[MaxSquadMembers];
        private readonly StandardMaterial3D[] _ringMats = new StandardMaterial3D[MaxSquadMembers];
        private readonly StandardMaterial3D[] _pulseMats = new StandardMaterial3D[MaxSquadMembers];
        private readonly Node3D[] _pipRoots = new Node3D[MaxSquadMembers];
        private readonly MeshInstance3D[] _railMeshes = new MeshInstance3D[MaxSquadMembers];
        private readonly Vector3[] _slotWorldPos = new Vector3[MaxSquadMembers];

        private Node3D _root, _formationRoot;
        private MeshInstance3D _formationAnchorDisc;
        private StandardMaterial3D _pipMat, _railMat;
        private bool _hidden, _formationPreviewActive;
        private int _selectedSquadIdx, _visibleRingCount;
        private string _activeFormation = "Wedge";
        private Vector3 _formationCenter;
        private float _formationYawRad, _formationSpacingM = 3.2f, _animTime, _selectBurstTimer;

        public int VisibleRingCount => _visibleRingCount;
        public int SelectedSquadIndex => _selectedSquadIdx;
        public bool FormationPreviewActive => _formationPreviewActive;
        public string ActiveFormation => _activeFormation;

        public void Initialize(Node3D parent, bool initiallyHidden = false)
        {
            if (parent == null || _root != null) return;
            _hidden = initiallyHidden;
            _root = new Node3D { Name = "GodotSquadFormationVisuals", Visible = !_hidden };
            parent.AddChild(_root);

            var baseTorus = new TorusMesh { InnerRadius = 0.52f, OuterRadius = 0.66f, Rings = 22, RingSegments = 8 };
            var pulseTorus = new TorusMesh { InnerRadius = 0.68f, OuterRadius = 0.78f, Rings = 22, RingSegments = 8 };

            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var ringRoot = new Node3D { Name = $"SquadRing_{i + 1}", Visible = false };
                var mat = MakeUnshadedMat(AllyRingColor);
                var pMat = MakeUnshadedMat(SelectedPulseColor);
                var mainRing = MakeOverlayMesh("BaseRing", baseTorus, mat);
                var outerPulse = MakeOverlayMesh("SelectedPulse", pulseTorus, pMat);
                outerPulse.Visible = false;
                ringRoot.AddChild(mainRing);
                ringRoot.AddChild(outerPulse);
                _root.AddChild(ringRoot);

                _ringRoots[i] = ringRoot;
                _ringMeshes[i] = mainRing;
                _pulseRings[i] = outerPulse;
                _ringMats[i] = mat;
                _pulseMats[i] = pMat;
            }
            BuildFormationPreviewNodes();
        }

        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.Visible = !_hidden;
        }

        public void NotifySquadSelected(int squadIdx)
        {
            _selectedSquadIdx = Math.Clamp(squadIdx, 0, MaxSquadMembers - 1);
            _selectBurstTimer = 0.85f;
        }

        public void ActivateFormationPreview(
            string formationName, string orderName, Vector3 centerWorld,
            float yawRad, float spacingM, Func<float, float, float> sampleGroundY)
        {
            _activeFormation = NormalizeFormationName(formationName, orderName);
            _formationCenter = centerWorld;
            _formationYawRad = yawRad;
            _formationSpacingM = Math.Clamp(spacingM, 1.8f, 6.0f);
            _formationPreviewActive = true;
            LayoutFormationPips(sampleGroundY);
        }

        public void ClearFormationPreview()
        {
            _formationPreviewActive = false;
            if (_formationRoot != null && GodotObject.IsInstanceValid(_formationRoot)) _formationRoot.Visible = false;
        }

        public void Update(
            GameSimFrame frame, int selectedSquadIdx,
            Func<float, float, float> sampleGroundY, bool hideOverlay, float dt)
        {
            if (_root == null) return;
            _root.Visible = !hideOverlay && !_hidden;
            if (!_root.Visible) return;

            _selectedSquadIdx = Math.Clamp(selectedSquadIdx, 0, MaxSquadMembers - 1);
            _animTime += Math.Clamp(dt, 0f, 0.1f);
            if (_selectBurstTimer > 0f) _selectBurstTimer = MathF.Max(0f, _selectBurstTimer - dt);

            UpdateSquadRings(frame, sampleGroundY);
            UpdateFormationAnimation();
        }

        public void RunHeadlessFormationCheck(Vector3 anchor, out int ringCount, out int pipCount, out bool ok)
        {
            ringCount = 0; pipCount = 0; ok = false;
            if (_root == null) return;

            var presets = new[] { "Hold", "Follow", "Wedge", "Line", "Circle" };
            var allDistinct = true;
            for (var p = 0; p < presets.Length; p++)
            {
                ActivateFormationPreview(presets[p], presets[p], anchor, 0.35f, 3.0f, null);
                if (!HasDistinctFormationSlots()) allDistinct = false;
            }
            ringCount = MaxSquadMembers;
            pipCount = MaxSquadMembers;
            ok = allDistinct && _formationPreviewActive;
            ClearFormationPreview();
        }

        private void BuildFormationPreviewNodes()
        {
            _formationRoot = new Node3D { Name = "FormationPreview", Visible = false };
            _root.AddChild(_formationRoot);
            _pipMat = MakeUnshadedMat(FormationPipColor);
            _railMat = MakeUnshadedMat(FormationRailColor);

            _formationAnchorDisc = MakeOverlayMesh(
                "FormationAnchor", new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.36f, Rings = 16, RingSegments = 8 }, _pipMat);
            _formationRoot.AddChild(_formationAnchorDisc);

            var pipRing = new TorusMesh { InnerRadius = 0.34f, OuterRadius = 0.46f, Rings = 16, RingSegments = 8 };
            var pipBeacon = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.14f, Height = 0.36f, RadialSegments = 6 };
            var railMesh = new BoxMesh { Size = new Vector3(0.08f, 0.03f, 1.0f) };

            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var pip = new Node3D { Name = $"FormationPip_{i + 1}" };
                pip.AddChild(MakeOverlayMesh("PipRing", pipRing, _pipMat));
                var chevron = MakeOverlayMesh("PipChevron", pipBeacon, _pipMat);
                chevron.Position = new Vector3(0f, 0.20f, 0f);
                pip.AddChild(chevron);
                _formationRoot.AddChild(pip);
                _pipRoots[i] = pip;

                var rail = MakeOverlayMesh($"FormationRail_{i + 1}", railMesh, _railMat);
                _formationRoot.AddChild(rail);
                _railMeshes[i] = rail;
            }
        }

        private void UpdateSquadRings(GameSimFrame frame, Func<float, float, float> sampleGroundY)
        {
            var squad = frame?.Squad;
            var count = squad != null ? Math.Min(squad.Count, MaxSquadMembers) : 0;
            _visibleRingCount = count;

            var pulse = 0.5f + 0.5f * MathF.Sin(_animTime * 4.8f);
            var burst = _selectBurstTimer > 0f ? 0.22f * (_selectBurstTimer / 0.85f) : 0f;

            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var active = i < count;
                _ringRoots[i].Visible = active;
                if (!active) continue;

                var m = squad[i];
                var y = sampleGroundY != null ? sampleGroundY(m.X, m.Z) : m.Y;
                _ringRoots[i].GlobalPosition = new Vector3(m.X, y + 0.06f, m.Z);

                var selected = i == _selectedSquadIdx;
                var scale = selected ? 1.12f + pulse * 0.08f + burst : 0.96f;
                _ringMeshes[i].Scale = new Vector3(scale, 1f, scale);
                _ringMats[i].AlbedoColor = selected ? SelectedRingColor : AllyRingColor;

                _pulseRings[i].Visible = selected;
                if (!selected) continue;
                var pScale = 1.06f + pulse * 0.26f + burst;
                _pulseRings[i].Scale = new Vector3(pScale, 1f, pScale);
                _pulseMats[i].AlbedoColor = new Color(SelectedPulseColor.R, SelectedPulseColor.G, SelectedPulseColor.B, 0.35f + (1f - pulse) * 0.50f);
            }
        }

        private void LayoutFormationPips(Func<float, float, float> sampleGroundY)
        {
            if (_formationRoot == null) return;
            _formationRoot.Visible = _formationPreviewActive;
            if (!_formationPreviewActive) return;

            var cy = sampleGroundY != null ? sampleGroundY(_formationCenter.X, _formationCenter.Z) : _formationCenter.Y;
            var anchor = new Vector3(_formationCenter.X, cy + 0.07f, _formationCenter.Z);
            _formationAnchorDisc.GlobalPosition = anchor;

            var fwd = new Vector2(MathF.Sin(_formationYawRad), MathF.Cos(_formationYawRad));
            var right = new Vector2(fwd.Y, -fwd.X);

            for (var i = 0; i < MaxSquadMembers; i++)
            {
                var local = ComputeSlotLocalOffset(_activeFormation, i, _formationSpacingM);
                var wx = _formationCenter.X + right.X * local.X + fwd.X * local.Y;
                var wz = _formationCenter.Z + right.Y * local.X + fwd.Y * local.Y;
                var pos = new Vector3(wx, (sampleGroundY != null ? sampleGroundY(wx, wz) : cy) + 0.07f, wz);
                _slotWorldPos[i] = pos;
                _pipRoots[i].GlobalPosition = pos;
                PositionRail(_railMeshes[i], anchor, pos);
            }
        }

        private void UpdateFormationAnimation()
        {
            if (!_formationPreviewActive || _formationRoot == null) return;
            _formationRoot.Visible = true;
            var glow = 0.72f + 0.26f * MathF.Sin(_animTime * 3.6f);
            _pipMat.AlbedoColor = new Color(FormationPipColor.R, FormationPipColor.G, FormationPipColor.B, glow);
            _railMat.AlbedoColor = new Color(FormationRailColor.R, FormationRailColor.G, FormationRailColor.B, glow * 0.55f);
            for (var i = 0; i < MaxSquadMembers; i++) _pipRoots[i].Rotation = new Vector3(0f, _animTime * 1.4f, 0f);
        }

        private bool HasDistinctFormationSlots()
        {
            for (var i = 0; i < MaxSquadMembers; i++)
                for (var j = i + 1; j < MaxSquadMembers; j++)
                    if (_slotWorldPos[i].DistanceSquaredTo(_slotWorldPos[j]) < 0.25f) return false;
            return true;
        }

        private static Vector2 ComputeSlotLocalOffset(string formation, int slotIdx, float s) => formation switch
        {
            "Wedge" => slotIdx switch { 0 => new(0f, s * 0.70f), 1 => new(-s * 0.85f, -s * 0.20f), 2 => new(s * 0.85f, -s * 0.20f), _ => new(0f, -s * 1.05f) },
            "Line" => new Vector2((slotIdx - 1.5f) * s * 0.85f, 0f),
            "Circle" => new Vector2(MathF.Cos(slotIdx * MathF.PI * 0.5f + MathF.PI * 0.25f) * s * 0.90f, MathF.Sin(slotIdx * MathF.PI * 0.5f + MathF.PI * 0.25f) * s * 0.90f),
            "Follow" => new Vector2((slotIdx % 2 == 0 ? -0.35f : 0.35f) * s, -slotIdx * s * 0.80f),
            _ => slotIdx switch { 0 => new(-s * 0.65f, s * 0.65f), 1 => new(s * 0.65f, s * 0.65f), 2 => new(-s * 0.65f, -s * 0.65f), _ => new(s * 0.65f, -s * 0.65f) }
        };

        private static void PositionRail(MeshInstance3D rail, Vector3 from, Vector3 to)
        {
            var delta = to - from;
            var len = delta.Length();
            if (len < 0.25f) { rail.Visible = false; return; }
            rail.Visible = true;
            rail.GlobalPosition = (from + to) * 0.5f;
            rail.Rotation = new Vector3(0f, MathF.Atan2(delta.X, delta.Z), 0f);
            rail.Scale = new Vector3(1f, 1f, len);
        }

        private static string NormalizeFormationName(string raw, string fallbackOrder)
        {
            var t = string.IsNullOrWhiteSpace(raw) ? (fallbackOrder ?? "") : raw.Trim();
            if (t.Contains("Wedge", StringComparison.OrdinalIgnoreCase) || t.Contains("Spear", StringComparison.OrdinalIgnoreCase)) return "Wedge";
            if (t.Contains("Line", StringComparison.OrdinalIgnoreCase) || t.Contains("Spread", StringComparison.OrdinalIgnoreCase)) return "Line";
            if (t.Contains("Circle", StringComparison.OrdinalIgnoreCase) || t.Contains("Defensive", StringComparison.OrdinalIgnoreCase)) return "Circle";
            if (t.Contains("Follow", StringComparison.OrdinalIgnoreCase)) return "Follow";
            return "Hold";
        }

        private static MeshInstance3D MakeOverlayMesh(string name, Mesh mesh, Material mat) => new()
        {
            Name = name, Mesh = mesh, MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };

        private static StandardMaterial3D MakeUnshadedMat(Color col) => new()
        {
            AlbedoColor = col, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
    }
}
