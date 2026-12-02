// GodotLivingStreetscapeSystem.SelfTest.cs — Milestone G55 headless verification:
// verifies urban junction detection, Green->Yellow->AllRed->Red orthogonal FSM cycle,
// G38 Day-14 Power Shutoff -> BrownoutFlicker -> FlashingRedOutage transition & street lamps,
// readable district street signs, guardrails, POIs, twin sagging power spans,
// RoadClearanceViolations=0, GlbPropsLoaded>=64, and MultiMeshBatched=True.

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

            var signalFsmOk = VerifySignalFsm();
            var (powerOutageOk, outageFlickerOk) = VerifyPowerOutageAndFlicker();

            RestoreSelfTestState(savedUtilPower, savedUtilWater, savedJunction0, savedGridPower);

            var hasLenses = _signalLampMm == null || _signalLampMm.VisibleInstanceCount >= _signals.Count * LensesPerJunction;
            var hasSignsAndRails = _signs.Count >= 4 && _guardrails.Count >= 2 && ReadableSignLabelCount >= 4 && DistrictSignCount >= 4;
            var hasPois = _pois.Count >= 8;
            var hasSpans = _powerSpans.Count >= 4
                && _powerSpans[0].SagM > 0.2f
                && (_powerWireMm == null || _powerWireMm.VisibleInstanceCount >= _powerSpans.Count * CatenarySubdivisions * WireStrandsPerSpan);

            var roadViolations = _roadGuard.CountRoadClearanceViolations();
            var roadGuardNonVacuous = _roadGuard.VerifyClearanceGuardSelfCheck();

            _host?.UrbanPacks?.EnsureInitialized(_host.AssetPaths);
            _host?.PropPacks?.EnsureInitialized(_host.AssetPaths);
            var glbPropsLoaded = (_host?.UrbanPacks?.ExportedCount ?? 0) + (_host?.PropPacks?.TotalCount ?? 0);
            var glbLoadedOk = glbPropsLoaded >= 64;
            var multiMeshBatched = VerifyMultiMeshBatchedHierarchy();

            var pass = _signals.Count >= 4 && signalFsmOk && powerOutageOk && outageFlickerOk
                && hasLenses && hasSignsAndRails && hasPois && hasSpans
                && roadViolations == 0 && roadGuardNonVacuous && glbLoadedOk && multiMeshBatched;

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
                ReadableSignLabelCount,
                outageFlickerOk,
                DistrictSignCount,
                _streetLamps.Count,
                RealGlbBatchesCount,
                RealPackPropInstances,
                glbPropsLoaded,
                roadViolations,
                multiMeshBatched);
        }

        private bool VerifySignalFsm()
        {
            var utilGrid = _host?.UtilitiesSystem?.Grid;
            if (utilGrid != null) utilGrid.PowerGridActive = true;
            SetCityPowerGrid(true);
            var j0 = _signals[0];
            j0.TimerSec = 1.0f; _signals[0] = j0; Tick(0.1f);
            var pGreenNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pGreenEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            j0 = _signals[0]; j0.TimerSec = 15.0f; _signals[0] = j0; Tick(0.1f);
            var pYellowNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);

            j0 = _signals[0]; j0.TimerSec = 17.4f; _signals[0] = j0; Tick(0.1f);
            var pAllRedNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pAllRedEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            j0 = _signals[0]; j0.TimerSec = 20.0f; _signals[0] = j0; Tick(0.1f);
            var pRedNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var pGreenEwFlip = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);

            return pGreenNs == StreetSignalPhase.Green
                && pGreenEw == StreetSignalPhase.Red
                && pYellowNs == StreetSignalPhase.Yellow
                && pAllRedNs == StreetSignalPhase.Red
                && pAllRedEw == StreetSignalPhase.Red
                && pRedNs == StreetSignalPhase.Red
                && pGreenEwFlip == StreetSignalPhase.Green;
        }

        private (bool powerOutageOk, bool outageFlickerOk) VerifyPowerOutageAndFlicker()
        {
            var j0 = _signals[0];
            if (_host?.UtilitiesSystem != null)
            {
                _host.UtilitiesSystem.Tick(0.05f, 12.0f, UtilityState.PowerShutoffDay, WeatherPreset.Clear);
                Tick(0.05f);
            }
            else
            {
                SetCityPowerGrid(false);
            }

            var enteredBrownout = _outageState == PowerOutageFlickerState.BrownoutFlicker;
            var flickerSample = StreetscapeSignalTiming.EvaluateFlickerFactor(0, 0.35f);
            var lampOutageCol = StreetscapeSignalTiming.StreetLampGlobeColor(false, PowerOutageFlickerState.FlashingRedBackup, 1f);
            var lampPoweredCol = StreetscapeSignalTiming.StreetLampGlobeColor(true, PowerOutageFlickerState.SteadyPowered, 1f);

            var flashBefore = _lastFlashOn;
            Tick(0.25f);
            Tick(0.25f);
            var flashToggled = _lastFlashOn != flashBefore;

            for (var s = 0; s < 8; s++) Tick(0.20f);
            var settledBackup = _outageState == PowerOutageFlickerState.FlashingRedBackup;

            var outageNs = QuerySignalPhase(j0.PosXZ, isNorthSouth: true);
            var outageEw = QuerySignalPhase(j0.PosXZ, isNorthSouth: false);
            var powerOutageOk = !_signals[0].IsGridPowered
                && outageNs == StreetSignalPhase.FlashingRedOutage
                && outageEw == StreetSignalPhase.FlashingRedOutage
                && flashToggled
                && (_powerSpans.Count == 0 || !_powerSpans[0].Energized);
            var outageFlickerOk = enteredBrownout && settledBackup
                && flickerSample >= 0.10f && flickerSample <= 1.0f
                && lampOutageCol.R < lampPoweredCol.R;
            return (powerOutageOk, outageFlickerOk);
        }

        private void RestoreSelfTestState(
            bool savedUtilPower, bool savedUtilWater,
            TrafficSignalJunction savedJunction0, bool savedGridPower)
        {
            var utilGrid = _host?.UtilitiesSystem?.Grid;
            if (utilGrid != null)
            {
                utilGrid.PowerGridActive = savedUtilPower;
                utilGrid.WaterGridActive = savedUtilWater;
            }
            _signals[0] = savedJunction0;
            SetCityPowerGrid(savedGridPower);
        }

        private bool VerifyMultiMeshBatchedHierarchy()
        {
            if (_root == null || !GodotObject.IsInstanceValid(_root)) return true;
            var mmCount = 0;
            var looseMeshCount = 0;
            for (var i = 0; i < _root.GetChildCount(); i++)
            {
                var child = _root.GetChild(i);
                if (child is MultiMeshInstance3D mmi)
                {
                    if (mmi.Multimesh == null || mmi.Multimesh.VisibleInstanceCount > mmi.Multimesh.InstanceCount)
                        return false;
                    mmCount++;
                }
                else if (child is MeshInstance3D)
                {
                    looseMeshCount++;
                }
            }
            return mmCount >= 5 && looseMeshCount == 0;
        }
    }
}
