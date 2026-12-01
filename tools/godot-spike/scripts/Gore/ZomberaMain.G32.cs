// ZomberaMain.G32.cs — Zero-collision G32 parity hook wiring for 5-zone gore,
// severable limbs, dynamic blood/wetness/infection shader, and articulated ragdolls.

using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotGoreAndRagdollSystem _goreSystem = new();
        private int _g32DevTriggerSeq;

        public GodotGoreAndRagdollSystem GoreSystem => _goreSystem;

        partial void InitParityG32()
        {
            _goreSystem.Initialize(this, _worldScene);
        }

        partial void TickParityG32(float dt)
        {
            _goreSystem.Update(dt, _weather);
        }

        partial void InputParityG32(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo) return;
            if (key.Keycode != Key.K || !key.CtrlPressed) return;

            var p = _lastFrame?.Player;
            var x = p?.X ?? _camera.TargetXZ.X;
            var z = p?.Z ?? _camera.TargetXZ.Y;
            var y = (_worldScene?.Terrain.Sample(x, z) ?? 0f) + 1.32f;
            var zone = (GoreZone)(1 << (_g32DevTriggerSeq % GodotGoreAndRagdollSystem.GoreZoneCount));
            var lethal = (_g32DevTriggerSeq % 3) == 2 || zone == GoreZone.Head;
            _g32DevTriggerSeq++;

            _goreSystem.ApplyHitGore(
                actorId: 7000 + (_g32DevTriggerSeq / 3),
                worldPos: new Vector3(x, y, z),
                hitDir: new Vector3(0.8f, 0.2f, 0.55f),
                damage: lethal ? 120f : 65f,
                targetZone: zone,
                heavyOrExplosive: true,
                lethal: lethal);
            handled = true;
        }

        partial void SmokeParityG32(ref bool allOk)
        {
            var res = _goreSystem.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
        }

        partial void DisposeParityG32()
        {
            _goreSystem.ClearAll();
        }
    }
}
