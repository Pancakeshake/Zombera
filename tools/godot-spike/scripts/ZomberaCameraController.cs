// ZomberaCameraController.cs — Kenshi/RTS tactical orbit camera with WASD pan,
// right-drag orbit/pitch, wheel zoom, and left-click ground target picking.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class ZomberaCameraController
    {
        public Camera3D Camera { get; private set; }
        public Vector2 TargetXZ { get; private set; }
        public float YawRad { get; private set; } = 0.65f;
        public float PitchDeg { get; private set; } = 46f;
        public float Distance { get; private set; } = 78f;
        public bool SuppressWasdPan { get; set; }

        public event Action<float, float> GroundClicked;

        private bool _orbiting;
        private WorldTerrainSampler _terrain;

        public void Initialize(Node3D parent, Vector2 startXZ, WorldTerrainSampler terrain)
        {
            _terrain = terrain;
            TargetXZ = startXZ;
            Camera = new Camera3D
            {
                Name = "TacticalCamera",
                Current = true,
                Fov = 54f,
                Near = 0.25f,
                Far = 8500f
            };
            parent.AddChild(Camera);
            UpdateTransform();
        }

        public void JumpTo(Vector2 xz, float distance = 78f)
        {
            TargetXZ = xz;
            Distance = Mathf.Clamp(distance, 6f, 480f);
            UpdateTransform();
        }

        public void ApplyCameraSpec(float x, float z, float yawDeg, float pitchDeg, float distance)
        {
            TargetXZ = new Vector2(x, z);
            YawRad = Mathf.DegToRad(yawDeg);
            PitchDeg = Mathf.Clamp(pitchDeg, 6f, 86f);
            Distance = Mathf.Clamp(distance, 4f, 600f);
            UpdateTransform();
        }

        public void HandleInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == MouseButton.Right)
                    _orbiting = mb.Pressed;
                else if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
                    Distance = Mathf.Clamp(Distance * 0.88f, 12f, 340f);
                else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
                    Distance = Mathf.Clamp(Distance * 1.12f, 12f, 340f);
                else if (mb.ButtonIndex == MouseButton.Left && mb.Pressed)
                    TryPickGround(mb.Position);
            }
            else if (ev is InputEventMouseMotion mm && _orbiting)
            {
                YawRad -= mm.Relative.X * 0.0055f;
                PitchDeg = Mathf.Clamp(PitchDeg + mm.Relative.Y * 0.25f, 14f, 82f);
            }
        }

        public void Update(float dt)
        {
            if (Camera == null) return;
            var move = Vector2.Zero;
            if (!SuppressWasdPan)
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
                var sin = Mathf.Sin(YawRad);
                var cos = Mathf.Cos(YawRad);
                var fwd = new Vector2(-sin, -cos);
                var right = new Vector2(cos, -sin);
                TargetXZ += (right * move.X - fwd * move.Y) * speed * dt;
            }

            UpdateTransform();
        }

        private void UpdateTransform()
        {
            var groundY = _terrain != null ? _terrain.Sample(TargetXZ.X, TargetXZ.Y) : 0f;
            var pivot = new Vector3(TargetXZ.X, groundY + 1.5f, TargetXZ.Y);
            var pitchRad = Mathf.DegToRad(PitchDeg);
            var horiz = Mathf.Cos(pitchRad) * Distance;
            var vert = Mathf.Sin(pitchRad) * Distance;
            var offset = new Vector3(Mathf.Sin(YawRad) * horiz, vert, Mathf.Cos(YawRad) * horiz);
            Camera.GlobalPosition = pivot + offset;
            Camera.LookAt(pivot, Vector3.Up);
        }

        private void TryPickGround(Vector2 screenPos)
        {
            if (Camera == null) return;
            var origin = Camera.ProjectRayOrigin(screenPos);
            var dir = Camera.ProjectRayNormal(screenPos);
            if (dir.Y >= -0.01f) return;

            var baseY = _terrain != null ? _terrain.Sample(TargetXZ.X, TargetXZ.Y) : 0f;
            var t = (baseY - origin.Y) / dir.Y;
            if (t <= 0f || t > 1800f) return;

            var hit = origin + dir * t;
            // Refine once against actual terrain height
            if (_terrain != null)
            {
                var refinedY = _terrain.Sample(hit.X, hit.Z);
                t = (refinedY - origin.Y) / dir.Y;
                if (t > 0f && t < 1800f) hit = origin + dir * t;
            }
            GroundClicked?.Invoke(hit.X, hit.Z);
        }
    }
}
