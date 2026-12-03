// ZomberaCameraController.cs — 3-mode camera controller: DirectThirdPerson ([V] 3RD),
// FirstPerson ([V] 1ST) eye-mounted look with ADS FOV zoom, and RtsTactical ([V] RTS) orbit camera.
// Preserves ApplyCameraSpec / JumpTo / TargetXZ / YawRad / PitchDeg / Distance for Gate 3 QA benchmarks.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum GodotCameraControlMode
    {
        DirectThirdPerson = 0,
        FirstPerson = 1,
        RtsTactical = 2
    }

    public sealed class ZomberaCameraController
    {
        private const float DefaultThirdPersonDist = 13.5f;
        private const float DefaultThirdPersonPitchDeg = 28f;
        private const float DefaultRtsDist = 68f;
        private const float DefaultRtsPitchDeg = 46f;
        private const float FirstPersonEyeHeight = 1.66f;
        private const float FirstPersonEyeForward = 0.16f;
        private const float FirstPersonBaseFov = 72f;
        private const float FirstPersonAdsFov = 56f;
        private const float DefaultTacticalFov = 54f;

        public Camera3D Camera { get; private set; }
        public Vector2 TargetXZ { get; private set; }
        public float YawRad { get; private set; } = 0.65f;
        public float PitchDeg { get; private set; } = 46f;
        public float Distance { get; private set; } = 78f;
        public bool SuppressWasdPan { get; set; }

        public GodotCameraControlMode ControlMode { get; private set; } = GodotCameraControlMode.RtsTactical;
        public float FirstPersonPitchDeg { get; private set; } = -4f;
        public bool FirstPersonAiming { get; set; }
        public bool AllowRightDragOrbit { get; set; } = true;
        public bool DirectAimActive { get; set; }
        public bool IsFirstPersonMouseCaptured { get; private set; }
        public bool DriveChaseLockActive { get; private set; }
        public float? PivotHeightOverride { get; private set; }
        public Func<float, float, float> GroundYSampler { get; set; }

        public Vector2 ForwardXZ => new(-Mathf.Sin(YawRad), -Mathf.Cos(YawRad));
        public Vector2 RightXZ => new(Mathf.Cos(YawRad), -Mathf.Sin(YawRad));

        public Vector3 EyeLookDirection
        {
            get
            {
                var pRad = Mathf.DegToRad(FirstPersonPitchDeg);
                var cosP = Mathf.Cos(pRad);
                return new Vector3(-Mathf.Sin(YawRad) * cosP, Mathf.Sin(pRad), -Mathf.Cos(YawRad) * cosP).Normalized();
            }
        }

        public string ModeBadgeText => ControlMode switch
        {
            GodotCameraControlMode.DirectThirdPerson => "[V] 3RD",
            GodotCameraControlMode.FirstPerson => "[V] 1ST",
            _ => "[V] RTS"
        };

        public event Action<float, float> GroundClicked;

        private bool _orbitingRight;
        private bool _orbitingMiddle;
        private float _savedThirdDist = DefaultThirdPersonDist;
        private float _savedThirdPitch = DefaultThirdPersonPitchDeg;
        private float _savedRtsDist = DefaultRtsDist;
        private float _savedRtsPitch = DefaultRtsPitchDeg;
        private float _driveChaseYawRad;
        private float _driveChasePitch = 16f;
        private float _driveChaseDist = 8.2f;
        private WorldTerrainSampler _terrain;

        public void Initialize(Node3D parent, Vector2 startXZ, WorldTerrainSampler terrain)
        {
            _terrain = terrain;
            TargetXZ = startXZ;
            Camera = new Camera3D
            {
                Name = "TacticalCamera",
                Current = true,
                Fov = DefaultTacticalFov,
                Near = 0.25f,
                Far = 8500f
            };
            parent.AddChild(Camera);
            UpdateTransform();
        }

        public void SetControlMode(
            GodotCameraControlMode mode,
            Vector2? snapXZ = null,
            float? distance = null,
            float? pitchDeg = null,
            float? yawDeg = null)
        {
            DriveChaseLockActive = false;
            PivotHeightOverride = null;
            if (ControlMode == GodotCameraControlMode.DirectThirdPerson)
            {
                _savedThirdDist = Mathf.Clamp(Distance, 6f, 42f);
                _savedThirdPitch = Mathf.Clamp(PitchDeg, 12f, 68f);
            }
            else if (ControlMode == GodotCameraControlMode.RtsTactical)
            {
                _savedRtsDist = Mathf.Clamp(Distance, 14f, 340f);
                _savedRtsPitch = Mathf.Clamp(PitchDeg, 14f, 82f);
            }

            if (ControlMode == GodotCameraControlMode.FirstPerson && mode != GodotCameraControlMode.FirstPerson)
                ReleaseMouseCapture();

            ControlMode = mode;
            FirstPersonAiming = false;
            _orbitingRight = false;
            _orbitingMiddle = false;
            if (snapXZ.HasValue) TargetXZ = snapXZ.Value;
            if (yawDeg.HasValue) YawRad = Mathf.DegToRad(yawDeg.Value);

            ApplyModeOptics(mode, distance, pitchDeg);
            UpdateTransform();
        }

        public void SetDriveChaseLock(Vector2? snapXZ, float yawDeg, float pitchDeg = 16f, float dist = 8.2f, float? pivotHeight = 1.65f)
        {
            if (ControlMode == GodotCameraControlMode.FirstPerson) ReleaseMouseCapture();
            ControlMode = GodotCameraControlMode.DirectThirdPerson;
            if (Camera != null) { Camera.Near = 0.25f; Camera.Fov = DefaultTacticalFov; }
            DriveChaseLockActive = true;
            _driveChaseYawRad = Mathf.DegToRad(yawDeg);
            _driveChasePitch = Mathf.Clamp(pitchDeg, 6f, 42f);
            _driveChaseDist = Mathf.Clamp(dist, 5.5f, 12f);
            PivotHeightOverride = pivotHeight;
            if (snapXZ.HasValue) TargetXZ = snapXZ.Value;
            YawRad = _driveChaseYawRad;
            PitchDeg = _driveChasePitch;
            Distance = _driveChaseDist;
            UpdateTransform();
        }

        public void ClearDriveChaseLock() { DriveChaseLockActive = false; PivotHeightOverride = null; }

        public GodotCameraControlMode CycleControlMode(bool allowFirstPerson, Vector2? focusXZ = null)
        {
            var next = ControlMode switch
            {
                GodotCameraControlMode.DirectThirdPerson => allowFirstPerson
                    ? GodotCameraControlMode.FirstPerson
                    : GodotCameraControlMode.RtsTactical,
                GodotCameraControlMode.FirstPerson => GodotCameraControlMode.RtsTactical,
                _ => GodotCameraControlMode.DirectThirdPerson
            };
            SetControlMode(next, focusXZ);
            return next;
        }

        public void SetFirstPersonMouseCapture(bool capture)
        {
            var shouldCapture = capture && ControlMode == GodotCameraControlMode.FirstPerson
                && !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
            IsFirstPersonMouseCaptured = shouldCapture;
            if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase)) return;
            var target = shouldCapture ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
            if (Input.MouseMode != target) Input.MouseMode = target;
        }

        public void ReleaseMouseCapture()
        {
            IsFirstPersonMouseCaptured = false;
            FirstPersonAiming = false;
            _orbitingRight = false;
            _orbitingMiddle = false;
            if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase)) return;
            if (Input.MouseMode == Input.MouseModeEnum.Captured)
                Input.MouseMode = Input.MouseModeEnum.Visible;
        }

        public void JumpTo(Vector2 xz, float distance = 78f)
        {
            TargetXZ = xz;
            if (DriveChaseLockActive)
            {
                YawRad = _driveChaseYawRad;
                PitchDeg = _driveChasePitch;
                Distance = _driveChaseDist;
            }
            else
            {
                Distance = Mathf.Clamp(distance, 6f, 480f);
            }
            UpdateTransform();
        }

        public void UpdateFollowPose(Vector2 xz, float dt, float? overrideDist = null)
        {
            TargetXZ = xz;
            if (DriveChaseLockActive)
            {
                YawRad = _driveChaseYawRad;
                PitchDeg = _driveChasePitch;
                Distance = _driveChaseDist;
            }
            else if (overrideDist.HasValue && ControlMode != GodotCameraControlMode.FirstPerson)
            {
                Distance = Mathf.Clamp(overrideDist.Value, 6f, 42f);
            }
            if (Camera != null && ControlMode == GodotCameraControlMode.FirstPerson)
            {
                var targetFov = FirstPersonAiming ? FirstPersonAdsFov : FirstPersonBaseFov;
                var blend = 1f - MathF.Exp(-14f * Math.Clamp(dt, 0.001f, 0.1f));
                Camera.Fov = Mathf.Lerp(Camera.Fov, targetFov, blend);
            }
            UpdateTransform();
        }

        public void ApplyCameraSpec(float x, float z, float yawDeg, float pitchDeg, float distance, float? pivotHeight = null)
        {
            DriveChaseLockActive = false;
            PivotHeightOverride = pivotHeight;
            if (ControlMode != GodotCameraControlMode.RtsTactical)
            {
                ReleaseMouseCapture();
                ControlMode = GodotCameraControlMode.RtsTactical;
                if (Camera != null) { Camera.Near = 0.25f; Camera.Fov = DefaultTacticalFov; }
            }
            TargetXZ = new Vector2(x, z);
            YawRad = Mathf.DegToRad(yawDeg);
            PitchDeg = Mathf.Clamp(pitchDeg, 2f, 86f);
            Distance = Mathf.Clamp(distance, 2.2f, 600f);
            UpdateTransform();
        }

        public void HandleInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb)
            {
                HandleMouseButton(mb);
                return;
            }
            if (ev is InputEventMouseMotion mm)
                HandleMouseMotion(mm);
        }

        public void Update(float dt)
        {
            if (Camera == null) return;
            var move = Vector2.Zero;
            var canPan = !SuppressWasdPan && ControlMode == GodotCameraControlMode.RtsTactical;
            if (canPan)
            {
                if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Y -= 1f;
                if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Y += 1f;
                if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X -= 1f;
                if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X += 1f;
            }
            if (Input.IsKeyPressed(Key.Q)) YawRad += 1.4f * dt;
            if (Input.IsKeyPressed(Key.E)) YawRad -= 1.4f * dt;

            if (move.LengthSquared() > 0.001f)
            {
                move = move.Normalized();
                var speed = (Input.IsKeyPressed(Key.Shift) ? 1.85f : 0.9f) * Mathf.Max(22f, Distance * 0.85f);
                TargetXZ += (RightXZ * move.X - ForwardXZ * move.Y) * speed * dt;
            }

            if (ControlMode == GodotCameraControlMode.FirstPerson)
            {
                var targetFov = FirstPersonAiming ? FirstPersonAdsFov : FirstPersonBaseFov;
                var blend = 1f - MathF.Exp(-14f * Math.Clamp(dt, 0.001f, 0.1f));
                Camera.Fov = Mathf.Lerp(Camera.Fov, targetFov, blend);
            }

            UpdateTransform();
        }

        public bool TryProjectGroundPoint(Vector2 screenPos, out Vector3 hitWorld)
        {
            hitWorld = Vector3.Zero;
            if (Camera == null) return false;
            var origin = Camera.ProjectRayOrigin(screenPos);
            var dir = Camera.ProjectRayNormal(screenPos);
            if (dir.Y >= -0.01f) return false;

            var baseY = SampleGroundY(TargetXZ.X, TargetXZ.Y);
            var t = (baseY - origin.Y) / dir.Y;
            if (t <= 0f || t > 1800f) return false;

            var hit = origin + dir * t;
            var refinedY = SampleGroundY(hit.X, hit.Z);
            t = (refinedY - origin.Y) / dir.Y;
            if (t > 0f && t < 1800f) hit = origin + dir * t;
            hitWorld = new Vector3(hit.X, SampleGroundY(hit.X, hit.Z), hit.Z);
            return true;
        }

        private void ApplyModeOptics(GodotCameraControlMode mode, float? distance, float? pitchDeg)
        {
            if (mode == GodotCameraControlMode.FirstPerson)
            {
                FirstPersonPitchDeg = Mathf.Clamp(pitchDeg ?? -4f, -72f, 78f);
                if (Camera != null) { Camera.Near = 0.08f; Camera.Fov = FirstPersonBaseFov; }
                return;
            }

            if (Camera != null) { Camera.Near = 0.25f; Camera.Fov = DefaultTacticalFov; }
            if (mode == GodotCameraControlMode.DirectThirdPerson)
            {
                Distance = Mathf.Clamp(distance ?? _savedThirdDist, 6f, 42f);
                PitchDeg = Mathf.Clamp(pitchDeg ?? _savedThirdPitch, 12f, 68f);
                return;
            }
            Distance = Mathf.Clamp(distance ?? _savedRtsDist, 14f, 340f);
            PitchDeg = Mathf.Clamp(pitchDeg ?? _savedRtsPitch, 14f, 82f);
        }

        private void HandleMouseButton(InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Middle)
            {
                _orbitingMiddle = mb.Pressed;
                return;
            }
            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (ControlMode == GodotCameraControlMode.FirstPerson)
                {
                    _orbitingRight = mb.Pressed;
                    return;
                }
                _orbitingRight = mb.Pressed && AllowRightDragOrbit && !DirectAimActive;
                return;
            }
            if (ControlMode == GodotCameraControlMode.FirstPerson) return;

            var minDist = ControlMode == GodotCameraControlMode.DirectThirdPerson ? 6f : 12f;
            var maxDist = ControlMode == GodotCameraControlMode.DirectThirdPerson ? 42f : 340f;
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
                Distance = Mathf.Clamp(Distance * 0.88f, minDist, maxDist);
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
                Distance = Mathf.Clamp(Distance * 1.12f, minDist, maxDist);
            else if (mb.ButtonIndex == MouseButton.Left && mb.Pressed && ControlMode == GodotCameraControlMode.RtsTactical)
                TryPickGround(mb.Position);
        }

        private void HandleMouseMotion(InputEventMouseMotion mm)
        {
            if (ControlMode == GodotCameraControlMode.FirstPerson)
            {
                var captured = IsFirstPersonMouseCaptured || Input.MouseMode == Input.MouseModeEnum.Captured;
                if (!captured && !_orbitingRight && !_orbitingMiddle) return;
                YawRad -= mm.Relative.X * 0.0032f;
                FirstPersonPitchDeg = Mathf.Clamp(FirstPersonPitchDeg - mm.Relative.Y * 0.22f, -72f, 78f);
                return;
            }

            if (!_orbitingMiddle && !(_orbitingRight && AllowRightDragOrbit && !DirectAimActive)) return;
            var minPitch = ControlMode == GodotCameraControlMode.DirectThirdPerson ? 12f : 14f;
            var maxPitch = ControlMode == GodotCameraControlMode.DirectThirdPerson ? 68f : 82f;
            YawRad -= mm.Relative.X * 0.0055f;
            PitchDeg = Mathf.Clamp(PitchDeg + mm.Relative.Y * 0.25f, minPitch, maxPitch);
        }

        private void UpdateTransform()
        {
            if (Camera == null) return;
            var groundY = SampleGroundY(TargetXZ.X, TargetXZ.Y);
            if (ControlMode == GodotCameraControlMode.FirstPerson)
            {
                var fwd = ForwardXZ;
                var eye = new Vector3(TargetXZ.X + fwd.X * FirstPersonEyeForward, groundY + FirstPersonEyeHeight, TargetXZ.Y + fwd.Y * FirstPersonEyeForward);
                Camera.GlobalPosition = eye;
                Camera.LookAt(eye + EyeLookDirection * 24f, Vector3.Up);
                return;
            }

            var baseY = PivotHeightOverride.HasValue ? MathF.Max(0f, groundY) : groundY;
            var pivotY = PivotHeightOverride.HasValue ? baseY + PivotHeightOverride.Value : (ControlMode == GodotCameraControlMode.DirectThirdPerson ? groundY + 1.55f : groundY + 1.5f);
            var pivot = new Vector3(TargetXZ.X, pivotY, TargetXZ.Y);
            var pitchRad = Mathf.DegToRad(PitchDeg);
            var horiz = Mathf.Cos(pitchRad) * Distance;
            var vert = Mathf.Sin(pitchRad) * Distance;
            var offset = new Vector3(Mathf.Sin(YawRad) * horiz, vert, Mathf.Cos(YawRad) * horiz);
            var eyePosition = pivot + offset;
            if (ControlMode == GodotCameraControlMode.RtsTactical && _terrain != null)
            {
                // The orbit can swing uphill from its pivot and intersect the opposite side of a ridge.
                eyePosition.Y = MathF.Max(eyePosition.Y, _terrain.Sample(eyePosition.X, eyePosition.Z) + 2f);
            }
            Camera.GlobalPosition = eyePosition;
            Camera.LookAt(pivot, Vector3.Up);
        }

        private float SampleGroundY(float x, float z) =>
            GroundYSampler != null ? GroundYSampler(x, z) : (_terrain != null ? _terrain.Sample(x, z) : 0f);

        private void TryPickGround(Vector2 screenPos)
        {
            if (TryProjectGroundPoint(screenPos, out var hit))
                GroundClicked?.Invoke(hit.X, hit.Z);
        }
    }
}
