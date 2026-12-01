// ZomberaMain.G44.cs — Zero-collision G44 parity hook wiring for 6-zone body-part medical,
// survival needs, campfire cooking, water boiling, and G38 power-linked food spoilage.
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private readonly GodotMedicalAndSurvivalSystem _medicalNeeds = new();
        private readonly GodotCampfireCookingVfx _campfireCookingVfx = new();
        private readonly GodotMedicalNeedsOverlay _medicalNeedsOverlay = new();

        public GodotMedicalAndSurvivalSystem MedicalNeeds => _medicalNeeds;
        public GodotCampfireCookingVfx CampfireCookingVfx => _campfireCookingVfx;
        public GodotMedicalNeedsOverlay MedicalNeedsOverlay => _medicalNeedsOverlay;

        partial void InitParityG44()
        {
            _medicalNeeds.Initialize();
            _campfireCookingVfx.Initialize(this);
            _medicalNeedsOverlay.Initialize(this, _medicalNeeds, _campfireCookingVfx);
        }

        partial void TickParityG44(float dt)
        {
            bool gridPowerOn = UtilitiesSystem?.Grid?.PowerGridActive ?? true;
            var season = WeatherWater?.Season?.Current ?? Season.Spring;
            float wetness = WeatherWater?.Season?.Wetness ?? 0f;
            float dtGameHours = Mathf.Clamp(dt / 150f, 0f, 0.25f);
            _medicalNeeds.Tick(dt, dtGameHours, _weather, gridPowerOn, season, wetness);
            _campfireCookingVfx.Tick(dt);

            var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
            bool isPlaying = ptCtrl?.IsMenuActive != true;
            _medicalNeedsOverlay.Update(dt, ResolveG44PlayerPos(), isPlaying, HideHud || IsQaHudHidden);
        }

        partial void InputParityG44(InputEvent @event, bool isPlaying, ref bool handled)
        {
            if (handled) return;
            if (_medicalNeedsOverlay.HandleInput(@event, isPlaying))
            {
                var n = _medicalNeeds.Needs;
                GD.Print($"[MedicalNeeds] State={_medicalNeeds.CurrentHealthState} Move={_medicalNeeds.MoveSpeedMultiplier:F2}x " +
                         $"Melee={_medicalNeeds.MeleeSpeedMultiplier:F2}x Hunger={n.Hunger:F0} Thirst={n.Thirst:F0} " +
                         $"Fatigue={n.Fatigue:F0} Temp={n.BodyTempC:F1}C Power={_medicalNeeds.GridPowerAvailable}");
                handled = true;
            }
        }

        partial void SmokeParityG44(ref bool allOk)
        {
            var res = _medicalNeeds.RunHeadlessSelfTest(_medicalNeedsOverlay, _campfireCookingVfx);
            GD.Print(res.FormatSmokeLine());
            allOk &= res.Ok;
        }

        partial void DisposeParityG44()
        {
            _medicalNeedsOverlay.Dispose();
            _campfireCookingVfx.Dispose();
            _medicalNeeds.Dispose();
        }

        private Vector3 ResolveG44PlayerPos()
        {
            var p = _lastFrame?.Player;
            var x = p?.X ?? _camera.TargetXZ.X;
            var z = p?.Z ?? _camera.TargetXZ.Y;
            var y = _worldScene?.Terrain != null ? _worldScene.Terrain.Sample(x, z) : 0f;
            return new Vector3(x, y, z);
        }
    }
}
