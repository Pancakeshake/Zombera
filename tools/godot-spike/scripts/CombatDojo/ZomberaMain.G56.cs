// ZomberaMain.G56.cs — Zero-collision G56 parity hook wiring for Orch Combat Arena Dojo,
// Kenshi Elevation Combat, Couched Mounted Lance (Tier-1 Zombera.Riding + G37 HorseRiding),
// and the disk-cached Extended Animation Catalog.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotCombatDojoAndLanceSystem _combatDojo = new();

        public GodotCombatDojoAndLanceSystem CombatDojo => _combatDojo;

        partial void InitParityG56()
        {
            _combatDojo.Initialize(_paths?.RepoRoot, this);
        }

        partial void TickParityG56(float dt)
        {
            float mountSpeed = HorseRiding?.ActiveHorse?.Speed ?? 0f;
            bool mounted = HorseRiding?.IsMounted ?? false;
            bool blockHeld = Input.IsMouseButtonPressed(MouseButton.Right);
            _combatDojo.Tick(dt, mountSpeed, mounted, lanceEquipped: true, blockHeld: blockHeld);
        }

        partial void InputParityG56(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || handled || @event is not InputEventKey { Pressed: true, Echo: false } key)
                return;
            if (key.Keycode == Key.N && key.CtrlPressed && key.AltPressed && _combatDojo.HasNpcDuel)
            {
                _combatDojo.NextNpcBattle();
                handled = true;
                return;
            }
            if (key.Keycode == Key.L && key.CtrlPressed)
            {
                if (key.AltPressed)
                {
                    if (_combatDojo.HasNpcDuel) _combatDojo.StopNpcDuel();
                    else _combatDojo.StartNpcDuel();
                }
                else if (key.ShiftPressed)
                {
                    var next = _combatDojo.CyclePreset();
                    GD.Print($"[CombatDojo] SelectedPreset={next.PresetId} ({next.DisplayName})");
                }
                else
                {
                    var duel = _combatDojo.RunActivePreset(maxTicks: 240);
                    GD.Print($"[CombatDojo] QuickDuel={duel.PresetId} Winner={duel.Winner} Ticks={duel.Ticks} DPS={duel.Dps:F1}");
                }
                handled = true;
            }
        }

        partial void SmokeParityG56(ref bool allOk)
        {
            var res = _combatDojo.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
            allOk &= _combatDojo.RunNpcDuelSmoke();
        }

        partial void DisposeParityG56()
        {
            _combatDojo.Dispose();
        }
    }
}
