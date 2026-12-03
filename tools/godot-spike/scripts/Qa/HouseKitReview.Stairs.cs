// Camera positions follow the real stair and landing in the same full building mesh used during play.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class HouseKitReview
    {
        private OmniLight3D _stairStudioFill;

        private void FrameStairwell(KitStair stair, bool landing)
        {
            var runs = stair.Segments;
            var hasTurn = runs is { Length: > 1 };
            static Vector3 V(float[] p) => new(p[0], p[1], p[2]);
            var low = V(stair.Bottom);
            var high = V(stair.Top);
            var firstEnd = hasTurn ? V(runs[0].Top) : high;
            var lastStart = hasTurn ? V(runs[^1].Bottom) : low;
            var run = (firstEnd - low) with { Y = 0f };
            var uphill = run.Normalized();
            var across = hasTurn ? ((high - low) with { Y = 0f }).Normalized() : uphill.Cross(Vector3.Up);
            var eye = low - uphill * 0.89f - across * 0.77f + Vector3.Up * 1.83f;
            var target = firstEnd.Lerp(lastStart, 0.5f) - uphill * 0.6f + Vector3.Up * 0.28f;
            if (landing)
            {
                eye = high - uphill * 0.9f + across * 0.63f + Vector3.Up * 1.57f;
                target = lastStart.Lerp(firstEnd, 0.42f) - uphill * 0.56f;
            }
            _camera.Projection = Camera3D.ProjectionType.Perspective;
            _camera.Fov = 68f;
            _camera.Near = 0.045f;
            _camera.LookAtFromPosition(eye, target, Vector3.Up);
            if (_stairStudioFill == null)
            {
                _stairStudioFill = new OmniLight3D { LightColor = new Color(1f, 0.96f, 0.87f), LightEnergy = 2.4f,
                    OmniRange = 9f, ShadowEnabled = true };
                AddChild(_stairStudioFill);
            }
            _stairStudioFill.Position = firstEnd.Lerp(lastStart, 0.5f) - uphill * 1.3f + Vector3.Up * 2f;
        }
    }
}
