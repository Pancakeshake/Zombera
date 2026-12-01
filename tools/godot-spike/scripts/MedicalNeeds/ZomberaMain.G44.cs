// ZomberaMain.G44.cs — Zero-collision G44 parity hook wiring for 6-zone body-part medical,
// survival needs, campfire cooking, water boiling, and G38 power-linked food spoilage.
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotMedicalAndSurvivalSystem _medicalNeeds = new();

        public GodotMedicalAndSurvivalSystem MedicalNeeds => _medicalNeeds;

        partial void InitParityG44()
        {
            _medicalNeeds.Initialize();
        }

        partial void TickParityG44(float dt)
        {
            bool gridPowerOn = UtilitiesSystem?.Grid?.PowerGridActive ?? true;
            var season = WeatherWater?.Season?.Current ?? Season.Spring;
            float wetness = WeatherWater?.Season?.Wetness ?? 0f;
            float dtGameHours = Mathf.Clamp(dt / 150f, 0f, 0.25f);
            _medicalNeeds.Tick(dt, dtGameHours, _weather, gridPowerOn, season, wetness);
        }

        partial void InputParityG44(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (!isPlaying || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
            if (key.Keycode != Key.M || !key.CtrlPressed) return;

            var n = _medicalNeeds.Needs;
            GD.Print($"[MedicalNeeds] State={_medicalNeeds.CurrentHealthState} Move={_medicalNeeds.MoveSpeedMultiplier:F2}x " +
                     $"Melee={_medicalNeeds.MeleeSpeedMultiplier:F2}x Hunger={n.Hunger:F0} Thirst={n.Thirst:F0} " +
                     $"Fatigue={n.Fatigue:F0} Temp={n.BodyTempC:F1}C Power={_medicalNeeds.GridPowerAvailable}");
            handled = true;
        }

        partial void SmokeParityG44(ref bool allOk)
        {
            var res = _medicalNeeds.RunHeadlessSelfTest();
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
        }

        partial void DisposeParityG44()
        {
            _medicalNeeds.Dispose();
        }
    }
}
