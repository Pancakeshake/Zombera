// GodotLivingStreetscapeSystem.SelfTest.cs — Milestone G55 headless verification:
// verifies urban junction detection, full Green->Yellow->AllRed->Red orthogonal FSM cycle,
// G38 Day-14 Power Shutoff -> FlashingRedOutage transition, signs/guardrails, parks/wilderness POIs,
// and sagging catenary overhead power line spans.

using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        public LivingStreetscapeSelfTestResult RunHeadlessSelfTest()
        {
            if (_signals.Count == 0)
            {
                return new LivingStreetscapeSelfTestResult(
                    false, 0, false, false, _signs.Count, _guardrails.Count, _pois.Count, _powerSpans.Count);
            }

            var savedGridPower = _gridPowered;
            var utilGrid = _host?.UtilitiesSystem?.Grid;
            var savedUtilPower = utilGrid?.PowerGridActive ?? true;
            var savedUtilWater = utilGrid?.WaterGridActive ?? true;
            var savedJunction0 = _signals[0];

            // 1. Verify full Green (14s) -> Yellow (3s) -> AllRed (1s) -> Red orthogonal FSM
            if (utilGrid != null) utilGrid.PowerGridActive = true;
            SetCityPowerGrid(true);
            var j0 = _signals[0];
            j0.TimerSec = 1.0f;
            _signals[0] = j0;
            Tick(0.1f);
            var pGreenNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pGreenEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            j0 = _signals[0]; j0.TimerSec = 15.0f; _signals[0] = j0;
            Tick(0.1f);
            var pYellowNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);

            j0 = _signals[0]; j0.TimerSec = 17.4f; _signals[0] = j0;
            Tick(0.1f);
            var pAllRedNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pAllRedEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            j0 = _signals[0]; j0.TimerSec = 20.0f; _signals[0] = j0;
            Tick(0.1f);
            var pRedNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pGreenEwFlip = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            var signalFsmOk = pGreenNs == StreetSignalPhase.Green
                && pGreenEw == StreetSignalPhase.Red
                && pYellowNs == StreetSignalPhase.Yellow
                && pAllRedNs == StreetSignalPhase.Red
                && pAllRedEw == StreetSignalPhase.Red
                && pRedNs == StreetSignalPhase.Red
                && pGreenEwFlip == StreetSignalPhase.Green;

            // 2. Verify G38 Day-14 Power Shutoff flips every signal into FlashingRedOutage & toggles flash
            if (_host?.UtilitiesSystem != null)
            {
                _host.UtilitiesSystem.Tick(0.05f, 12.0f, UtilityState.PowerShutoffDay, WeatherPreset.Clear);
                Tick(0.05f);
            }
            else
            {
                SetCityPowerGrid(false);
            }
            var flashBefore = _lastFlashOn;
            Tick(0.25f);
            Tick(0.25f);
            var flashToggled = _lastFlashOn != flashBefore;
            var outageNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var outageEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);
            var powerOutageOk = !_signals[0].IsGridPowered
                && outageNs == StreetSignalPhase.FlashingRedOutage
                && outageEw == StreetSignalPhase.FlashingRedOutage
                && flashToggled
                && (_powerSpans.Count == 0 || !_powerSpans[0].Energized);

            // Restore grid & junction 0 state cleanly so downstream tests see unmutated live state
            if (utilGrid != null)
            {
                utilGrid.PowerGridActive = savedUtilPower;
                utilGrid.WaterGridActive = savedUtilWater;
            }
            _signals[0] = savedJunction0;
            SetCityPowerGrid(savedGridPower);

            // 3. Verify 3-lens signal heads, readable street signs, guardrails, POIs, and twin sagging cables
            var hasLenses = _signalLampMm == null || _signalLampMm.VisibleInstanceCount >= _signals.Count * LensesPerJunction;
            var hasSignsAndRails = _signs.Count >= 4 && _guardrails.Count >= 2 && ReadableSignLabelCount >= 4;
            var hasPois = _pois.Count >= 8;
            var hasSpans = _powerSpans.Count >= 4
                && _powerSpans[0].SagM > 0.2f
                && (_powerWireMm == null || _powerWireMm.VisibleInstanceCount >= _powerSpans.Count * CatenarySubdivisions * WireStrandsPerSpan);

            var pass = _signals.Count >= 4 && signalFsmOk && powerOutageOk && hasLenses && hasSignsAndRails && hasPois && hasSpans;
            return new LivingStreetscapeSelfTestResult(
                pass,
                _signals.Count,
                signalFsmOk,
                powerOutageOk,
                _signs.Count,
                _guardrails.Count,
                _pois.Count,
                _powerSpans.Count,
                ActiveSignalLensCount,
                ReadableSignLabelCount);
        }
    }
}
