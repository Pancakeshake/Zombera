// HordeLab.Noise.cs - O3: zones + aggregated noise feeding horde drift. HordeLab runs as the
// OutbreakStep.HordeStage hook (after Barricades, before Flush). Scenario noise is the lab stand-in
// for player/patrol gunfire: one hot zone per 6 sim hours plus stray events across the city.
using System;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        private const int TicksPerHotZone = 30;
        private static readonly int[] HotNoiseTypes = { 1, 1, 1, 2, 3, 5, 6, 7 };

        public HordeZones Zones { get; private set; }
        public HordeNoise Noise { get; private set; }
        public bool ScenarioNoise = true;
        public float MaxStep;
        public double MaxLedgerError;
        public int AttractedSteps;
        private DeterministicRng _noiseRng;
        private int _noiseTicks, _hotZone;

        private void InitNoise(OutbreakStep step, int seed)
        {
            Zones = HordeZones.Build(_field, 0);
            Noise = new HordeNoise(Zones);
            _noiseRng = new DeterministicRng((ulong)(uint)seed * 0xD1B54A32D192ED03UL ^ 0x5EED015EUL);
            step.HordeStage = _ => Tick();
        }

        private void TickNoise()
        {
            Noise.Decay(OutbreakStep.TickSeconds);
            if (ScenarioNoise) EmitScenarioNoise();
            MaxLedgerError = Math.Max(MaxLedgerError, Noise.LedgerError());
        }

        private void EmitScenarioNoise()
        {
            if (_noiseTicks++ % TicksPerHotZone == 0) _hotZone = _noiseRng.Range(0, Zones.Zones.Count);
            if (_noiseRng.Chance(0.4f))
            {
                var zone = Zones.Zones[_hotZone];
                var type = HotNoiseTypes[_noiseRng.Range(0, HotNoiseTypes.Length)];
                Noise.Submit(type, _noiseRng.Range(zone.MinX, zone.MaxX), _noiseRng.Range(zone.MinZ, zone.MaxZ));
            }

            if (!_noiseRng.Chance(0.2f)) return;
            // Strays reach 10 % past the field so the unzoned ledger column is exercised.
            var pad = _field.Columns * _field.CellSizeMeters * 0.1f;
            var maxX = _field.MinX + _field.Columns * _field.CellSizeMeters;
            var maxZ = _field.MinZ + _field.Rows * _field.CellSizeMeters;
            Noise.Submit(_noiseRng.Range(0, 8), _noiseRng.Range(_field.MinX - pad, maxX + pad), _noiseRng.Range(_field.MinZ - pad, maxZ + pad));
        }

        /// <summary>Design section 4 states: a loud zone attracts; the target is kept for the zone's hold
        /// (clamp(20 + r/4, 20, 60) s) plus KeepSeconds after it goes quiet; a horde left outside its home
        /// zone for ReturnAfterSeconds without noise returns home, and drifts again once inside.</summary>
        private void UpdateState(LabHorde horde)
        {
            var zone = Noise.LoudestZone();
            if (zone >= 0)
            {
                Attract(horde, zone);
                return;
            }

            if (_clock < horde.holdUntil) return;
            var away = ZoneOfHorde(horde) != horde.homeZone;
            horde.state = away && _clock - horde.lastNoise >= ReturnAfterSeconds
                ? HordeState.Returning
                : HordeState.Drifting;
        }

        private void Attract(LabHorde horde, int zone)
        {
            Noise.TargetOf(zone, out var targetX, out var targetZ);
            horde.goalCell = _field.CellIndexAt(targetX, targetZ);
            horde.state = HordeState.Attracted;
            horde.lastNoise = _clock;
            horde.holdUntil = _clock + Noise.HoldSeconds[zone] + KeepSeconds;
        }
    }
}
