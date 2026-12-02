// GodotRtsCommandOverlay.cs — Live RTS right-click ground command ring marker, 1-4 squad
// quick-select, Space tactical pause/resume, and Tier-1 SimSquadEngine move/rally order dispatch.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotRtsCommandOverlay
    {
        private const float RightClickDragLimitPx = 6.0f;
        private const float PulseDurationSec = 1.6f;
        private const float MarkerLifetimeSec = 2.4f;

        private static readonly Color MoveRingColor = new(0.96f, 0.74f, 0.24f, 0.94f);
        private static readonly Color AttackRingColor = new(0.94f, 0.22f, 0.28f, 0.96f);

        private Node3D _markerRoot;
        private MeshInstance3D _outerRing, _innerDisc, _beaconPin;
        private StandardMaterial3D _outerMat, _innerMat;

        private Vector2 _rmbDownPos;
        private bool _rmbDown, _markerActive;
        private float _pulseElapsed;
        private int _selectedSquadIdx;
        private Vector3 _activeTargetWorld;
        private string _activeOrder = "MoveTo";
        private Color _activeColor = MoveRingColor;

        public bool MarkerActive => _markerActive;
        public Vector3 ActiveTargetWorld => _activeTargetWorld;
        public Vector2 ActiveTargetXZ => new(_activeTargetWorld.X, _activeTargetWorld.Z);
        public string ActiveOrder => _activeOrder;
        public int SelectedSquadIndex => _selectedSquadIdx;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _markerRoot != null) return;

            _markerRoot = new Node3D { Name = "RtsCommandMarker", Visible = false };
            _outerMat = MakeUnshadedMat(MoveRingColor);
            _innerMat = MakeUnshadedMat(new Color(MoveRingColor.R, MoveRingColor.G, MoveRingColor.B, 0.45f));

            var torus = new TorusMesh { InnerRadius = 0.62f, OuterRadius = 0.82f, Rings = 20, RingSegments = 8 };
            _outerRing = new MeshInstance3D
            {
                Name = "RtsExpandingRing", Mesh = torus, MaterialOverride = _outerMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _markerRoot.AddChild(_outerRing);

            var disc = new CylinderMesh { TopRadius = 0.26f, BottomRadius = 0.26f, Height = 0.04f, RadialSegments = 16 };
            _innerDisc = new MeshInstance3D
            {
                Name = "RtsAnchorDisc", Mesh = disc, MaterialOverride = _innerMat,
                Position = new Vector3(0f, 0.03f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _markerRoot.AddChild(_innerDisc);

            var pin = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.06f, Height = 0.65f, RadialSegments = 8 };
            _beaconPin = new MeshInstance3D
            {
                Name = "RtsBeaconPin", Mesh = pin, MaterialOverride = _outerMat,
                Position = new Vector3(0f, 0.34f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _markerRoot.AddChild(_beaconPin);
            parent.AddChild(_markerRoot);
        }

        public bool TryHandleRightClick(
            InputEvent ev,
            ZomberaCameraController camera,
            GodotPhysicsAndNavSystem physicsNav,
            Func<float, float, float> sampleGroundY,
            out Vector3 hitWorld)
        {
            hitWorld = Vector3.Zero;
            if (ev is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Right) return false;

            if (mb.Pressed)
            {
                _rmbDown = true;
                _rmbDownPos = mb.Position;
                return false;
            }

            if (!_rmbDown) return false;
            _rmbDown = false;
            if ((mb.Position - _rmbDownPos).Length() > RightClickDragLimitPx) return false;

            return TryPickGroundPoint(mb.Position, camera, physicsNav, sampleGroundY, out hitWorld);
        }

        public string SelectSquadMember(int idx, GodotCrimsonUiController crimsonUi, GodotAudioBridge audio)
        {
            _selectedSquadIdx = Math.Clamp(idx, 0, 3);
            crimsonUi?.SelectHotbarSlot(_selectedSquadIdx);
            audio?.PlayCue("ui_click");
            return $"Squad [{_selectedSquadIdx + 1}] selected for RTS orders";
        }

        public GameSimFrame IssueMoveOrder(
            Vector3 targetWorld,
            string orderKind,
            int squadIdx,
            GameSimWorldHost simHost,
            GodotAudioBridge audio)
        {
            _activeTargetWorld = targetWorld;
            _activeOrder = string.IsNullOrWhiteSpace(orderKind) ? "MoveTo" : orderKind;
            _selectedSquadIdx = Math.Clamp(squadIdx, 0, 3);
            _markerActive = true;
            _pulseElapsed = 0f;

            var isAttack = _activeOrder.Contains("Attack", StringComparison.OrdinalIgnoreCase);
            _activeColor = isAttack ? AttackRingColor : MoveRingColor;
            ApplyMarkerTransformAndColor(0f, 1f);

            audio?.PlayCue("ui_click");
            if (simHost == null) return null;

            return simHost.Step(new GameSimStepRequest
            {
                Ticks = 2,
                FocusX = targetWorld.X,
                FocusZ = targetWorld.Z,
                PlayerTargetX = targetWorld.X,
                PlayerTargetZ = targetWorld.Z,
                SquadOrder = _activeOrder,
                SquadTargetX = targetWorld.X,
                SquadTargetZ = targetWorld.Z
            });
        }

        public void ClearMarker()
        {
            _markerActive = false;
            _pulseElapsed = 0f;
            if (_markerRoot != null) _markerRoot.Visible = false;
        }

        public void Update(float dt)
        {
            if (!_markerActive || _markerRoot == null) return;
            _pulseElapsed += Math.Clamp(dt, 0f, 0.1f);
            if (_pulseElapsed >= MarkerLifetimeSec) { ClearMarker(); return; }
            var cycle = (_pulseElapsed % PulseDurationSec) / PulseDurationSec;
            var fade = Math.Clamp((MarkerLifetimeSec - _pulseElapsed) / 0.6f, 0f, 1f);
            ApplyMarkerTransformAndColor(cycle, fade);
        }

        private void ApplyMarkerTransformAndColor(float cycle01, float fade01)
        {
            if (_markerRoot == null) return;
            _markerRoot.Visible = true;
            _markerRoot.Position = new Vector3(_activeTargetWorld.X, _activeTargetWorld.Y + 0.08f, _activeTargetWorld.Z);

            var ringScale = 0.55f + cycle01 * 1.15f;
            if (_outerRing != null) _outerRing.Scale = new Vector3(ringScale, 1f, ringScale);

            var ringAlpha = Math.Clamp(((1f - cycle01) * 0.92f + 0.12f) * fade01, 0f, 0.95f);
            if (_outerMat != null)
                _outerMat.AlbedoColor = new Color(_activeColor.R, _activeColor.G, _activeColor.B, ringAlpha);
            if (_innerMat != null)
                _innerMat.AlbedoColor = new Color(_activeColor.R, _activeColor.G, _activeColor.B, 0.42f * fade01);

            var bob = MathF.Sin(_pulseElapsed * 5.0f) * 0.08f;
            if (_beaconPin != null) _beaconPin.Position = new Vector3(0f, 0.36f + bob, 0f);
        }

        private static bool TryPickGroundPoint(
            Vector2 screenPos,
            ZomberaCameraController camera,
            GodotPhysicsAndNavSystem physicsNav,
            Func<float, float, float> sampleGroundY,
            out Vector3 hitWorld)
        {
            hitWorld = Vector3.Zero;
            var cam = camera?.Camera;
            if (cam == null) return false;

            var from = cam.ProjectRayOrigin(screenPos);
            var dir = cam.ProjectRayNormal(screenPos);
            if (physicsNav != null && physicsNav.TryRaycastWorld(from, from + dir * 600f, out var hit, out _, out _))
            {
                var gy = sampleGroundY != null ? sampleGroundY(hit.X, hit.Z) : hit.Y;
                hitWorld = new Vector3(hit.X, gy, hit.Z);
                return true;
            }

            if (dir.Y >= -0.01f) return false;
            var baseY = sampleGroundY != null ? sampleGroundY(camera.TargetXZ.X, camera.TargetXZ.Y) : 0f;
            var t = (baseY - from.Y) / dir.Y;
            if (t <= 0f || t > 1400f) return false;

            var pt = from + dir * t;
            var refinedY = sampleGroundY != null ? sampleGroundY(pt.X, pt.Z) : pt.Y;
            hitWorld = new Vector3(pt.X, refinedY, pt.Z);
            return true;
        }

        private static StandardMaterial3D MakeUnshadedMat(Color col) => new()
        {
            AlbedoColor = col,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = false
        };
    }
}
