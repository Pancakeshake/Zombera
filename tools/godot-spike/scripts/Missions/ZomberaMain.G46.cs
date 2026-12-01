// ZomberaMain.G46.cs — Zero-conflict ParityHooks binding for Milestone G46
// (Multi-Stage Missions / Story Contracts [F5], Behind-Back Stealth Takedowns & NPC Pickpocketing).

using Godot;
using Zombera.GodotSpike.Missions;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotMissionsAndTakedownSystem _missionsSystem = new();

        public GodotMissionsAndTakedownSystem MissionsSystem => _missionsSystem;

        partial void InitParityG46()
        {
            _missionsSystem.Initialize(this);
        }

        partial void TickParityG46(float dt)
        {
            _missionsSystem.Tick(dt, ResolveG46PlayerPos());
        }

        partial void InputParityG46(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || @event is not InputEventKey key || !key.Pressed || key.Echo)
                return;

            if (key.ShiftPressed && key.Keycode == Key.T)
            {
                _missionsSystem.TryInteractiveTakedown(ResolveG46PlayerPos());
                handled = true;
            }
            else if (!key.ShiftPressed && !key.CtrlPressed && !key.AltPressed && key.Keycode == Key.P)
            {
                _missionsSystem.TryInteractivePickpocket(ResolveG46PlayerPos());
                handled = true;
            }
        }

        partial void SmokeParityG46(ref bool allOk)
        {
            var res = _missionsSystem.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            if (!res.Ok) allOk = false;
        }

        partial void DisposeParityG46()
        {
            _missionsSystem.Dispose();
        }

        private Vector3 ResolveG46PlayerPos()
        {
            if (_subsystems?.ActorSystem?.PlayerRoot != null)
                return _subsystems.ActorSystem.PlayerRoot.GlobalPosition;
            var xz = _camera.TargetXZ;
            return new Vector3(xz.X, _worldScene?.Terrain?.Sample(xz.X, xz.Y) ?? 0f, xz.Y);
        }
    }
}
