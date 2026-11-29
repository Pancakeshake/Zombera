// HordeLab.Siege.cs - O4: the horde stage's SiegeSim caller. The player base sits on the centre of
// the densest cell (where hordes form, so sweeps exercise it); the first horde inside the claim
// radius is the siege. Raiders the traps and towers kill die through OutbreakStep.KillTurned and are
// released at once, so the O2 audit still holds after every tick.

using System;
using Zombera.Building;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        // shortcut: the lab day is OutbreakSweep.TicksPerDay ticks of 24 game hours; use the host clock when live.
        public const float GameHoursPerTick = 24f / OutbreakSweep.TicksPerDay;

        public HordeSiege Siege;
        public int SiegeKills;

        /// <summary>Negative-control switch: false drops the bodies instead of killing them.</summary>
        internal bool SiegeKillsBodies = true;

        private OutbreakStep _step;

        private void InitSiege(OutbreakStep step, int seed)
        {
            _step = step;
            var cell = DensestCell();
            Siege = NewBase(_field.CellCenterX(cell), _field.CellCenterZ(cell), StructureTuning.BaseClaimRadiusMeters, seed);
        }

        internal static HordeSiege NewBase(float x, float z, float claimRadius, int seed)
        {
            var inputs = new SiegeInputs
            {
                SpeedMetresPerHour = 600f,
                DamagePerRaiderHour = 4f,
                TrapKillsPerHour = 2f,
                TowerKillsPerHour = 3f,
                Structures = new[]
                {
                    new RaidPerimeterStructure(400f, 0f), new RaidPerimeterStructure(400f, 90f),
                    new RaidPerimeterStructure(400f, 180f), new RaidPerimeterStructure(400f, 270f)
                },
                StructureCount = 4
            };
            return new HordeSiege(x, z, claimRadius, inputs, RaidTuning.CreateDefault(), (ulong)(uint)seed ^ 0x51E6E5EEDUL);
        }

        private void TickSiege()
        {
            var index = SiegeHorde();
            if (index < 0)
            {
                Siege.Advance(float.MaxValue, float.MaxValue, 0, GameHoursPerTick);
                return;
            }

            var horde = Hordes[index];
            var killed = Siege.Advance(horde.centreX, horde.centreZ, horde.count, GameHoursPerTick);
            if (killed <= 0) return;
            for (var i = horde.count - 1; i >= 0 && killed > 0; i--)
            {
                if (SiegeKillsBodies && !_step.KillTurned(horde.ids[i])) continue;
                killed--;
                SiegeKills++;
            }

            if (SiegeKillsBodies) Prune(index);
        }

        private int SiegeHorde()
        {
            for (var i = 0; i < Hordes.Count; i++)
            {
                if (Siege.Contains(Hordes[i].centreX, Hordes[i].centreZ)) return i;
            }

            return -1;
        }

        /// <summary>
        /// A horde parked inside a base for 2 game hours: exactly 2 hourly steps, one siege, and every
        /// killed raider a new Dead record that left both the turned count and the horde.
        /// </summary>
        public static bool SiegeCheck(Action<HordeLab> fault = null)
        {
            var lab = Isolated(8);
            lab.ScenarioNoise = false;
            var horde = lab.Hordes[0];
            lab.Siege = NewBase(horde.centreX, horde.centreZ, 1e6f, 8);
            fault?.Invoke(lab);
            var members = horde.count;
            var turned = Count(lab._store, PersonState.Turned);
            var dead = Count(lab._store, PersonState.Dead);
            var violations = lab.Violations;
            var killsBefore = lab.SiegeKills;
            for (var tick = 0; tick < 10; tick++) lab.Tick();
            lab.Audit();
            var kills = lab.SiegeKills - killsBefore;
            return lab.Siege.Sieges == 1 && lab.Siege.HoursResolved == 2 && kills > 0
                   && lab.Siege.RaidersKilled == kills
                   && Count(lab._store, PersonState.Dead) - dead == kills
                   && turned - Count(lab._store, PersonState.Turned) == kills
                   && horde.count == members - kills && lab.Violations == violations;
        }

        private static int Count(PopulationStore store, PersonState state)
        {
            var count = 0;
            for (var i = 0; i < store.PersonCount; i++)
            {
                if (store.State[i] == (int)state) count++;
            }

            return count;
        }

        private int DensestCell()
        {
            var best = 0;
            for (var cell = 1; cell < _field.CellCount; cell++)
            {
                if (_field.CellDensity(cell) > _field.CellDensity(best)) best = cell;
            }

            return best;
        }
    }
}
