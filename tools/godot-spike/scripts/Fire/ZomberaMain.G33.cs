// ZomberaMain.G33.cs — Zero-conflict ParityHooks binding for Milestone G33
// (3D Fire, Smoke Plumes, Burn Propagation, Molotov & Extinguisher).

using Godot;
using Zombera.GodotSpike.Fire;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotFireAndSmokeSystem _fireSystem = new();

        public GodotFireAndSmokeSystem FireSystem => _fireSystem;

        partial void InitParityG33()
        {
            _fireSystem.Initialize(this);
        }

        partial void TickParityG33(float dt)
        {
            if (FireClockPaused()) return;
            _fireSystem.Update(dt, _lastFrame, _weather, _camera.TargetXZ);
        }

        private bool FireClockPaused() => _paused || _subsystems?.GameplaySystem is GodotPlaytestController
            { IsMenuActive: true } or GodotPlaytestController { IsTacticalPaused: true };

        partial void InputParityG33(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || FireClockPaused() || @event is not InputEventKey key || !key.Pressed || key.Echo || !key.ShiftPressed)
                return;

            var targetXZ = _camera.TargetXZ;
            var groundY = _worldScene?.Terrain?.Sample(targetXZ.X, targetXZ.Y) ?? 0f;
            var focusPos = new Vector3(targetXZ.X, groundY, targetXZ.Y);
            var playerPos = _subsystems?.ActorSystem?.PlayerRoot != null
                ? _subsystems.ActorSystem.PlayerRoot.GlobalPosition
                : focusPos + new Vector3(-6f, 0f, -6f);

            if (key.Keycode == Key.M)
            {
                _fireSystem.ThrowMolotov(playerPos + new Vector3(0f, 1.5f, 0f), focusPos, impactRadius: 4.0f);
                handled = true;
            }
            else if (key.Keycode == Key.X)
            {
                var fwd = (focusPos - playerPos);
                if (fwd.LengthSquared() < 0.01f) fwd = Vector3.Forward;
                _fireSystem.SprayExtinguisher(playerPos + new Vector3(0f, 1.2f, 0f), fwd.Normalized());
                handled = true;
            }
        }

        partial void SmokeParityG33(ref bool allOk)
        {
            var res = _fireSystem.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            if (!res.Ok) allOk = false;
        }

        partial void DisposeParityG33()
        {
            _fireSystem.Dispose();
        }
    }
}
