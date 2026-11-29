// HordeSiege.cs - the SiegeSim caller for hordes (docs/zombie-hordes-design.md section 6). A horde
// inside the player's base claim radius becomes a siege, resolved in whole game hours with the pure
// SiegeSim rules. It only reports structure damage and the raiders traps and towers killed: it
// never removes the claim flag or the house, and the caller kills the bodies so nothing counts twice.
//
// Unity-free on purpose: the outbreak lab links this file and drives it from its horde stage.

using System;

namespace Zombera.Building
{
    public sealed class HordeSiege
    {
        private readonly float _centreX;
        private readonly float _centreZ;
        private readonly float _claimRadius;
        private readonly RaidTuning _tuning;
        private SiegeInputs _inputs;
        private SiegeState _state;
        private DeterministicRandom _rng;
        private float _carryHours;

        public HordeSiege(float centreX, float centreZ, float claimRadius, SiegeInputs inputs, RaidTuning tuning, ulong seed)
        {
            _centreX = centreX;
            _centreZ = centreZ;
            _claimRadius = claimRadius;
            _inputs = inputs;
            _tuning = tuning;
            _rng = new DeterministicRandom(seed);
        }

        /// <summary>True while a horde is inside the claim radius.</summary>
        public bool Active { get; private set; }

        public int Sieges { get; private set; }
        public int HoursResolved { get; private set; }
        public int RaidersKilled { get; private set; }
        public SiegeState State => _state;

        public bool Contains(float x, float z)
        {
            var dx = x - _centreX;
            var dz = z - _centreZ;
            return dx * dx + dz * dz <= _claimRadius * _claimRadius;
        }

        /// <summary>
        /// Advances the siege by <paramref name="gameHours"/> for a horde of <paramref name="strength"/>
        /// at (x, z) and returns the raiders killed in the whole hours that finished. Leaving the radius
        /// or running out of raiders ends the siege; the next entry starts a new one.
        /// </summary>
        public int Advance(float hordeX, float hordeZ, int strength, float gameHours)
        {
            if (strength <= 0 || !Contains(hordeX, hordeZ))
            {
                Active = false;
                _carryHours = 0f;
                return 0;
            }

            if (!Active) Begin(hordeX, hordeZ, strength);
            _carryHours += gameHours > 0f ? gameHours : 0f;
            var hours = (int)Math.Floor(_carryHours);
            if (hours <= 0) return 0;

            _carryHours -= hours;
            // The horde can lose members outside the siege (deaths, splits) between hours.
            _state.RaidersRemaining = Math.Min(_state.RaidersRemaining, strength);
            var outcome = SiegeSim.Resolve(hours, ref _state, in _inputs, in _tuning, ref _rng);
            HoursResolved += outcome.Steps;
            RaidersKilled += outcome.RaidersKilled;
            return outcome.RaidersKilled;
        }

        private void Begin(float hordeX, float hordeZ, int strength)
        {
            var dx = hordeX - _centreX;
            var dz = hordeZ - _centreZ;
            _inputs.ApproachAngleDegrees = (float)(Math.Atan2(dz, dx) * 180.0 / Math.PI);
            _inputs.ArrivalDistanceMetres = (float)Math.Sqrt(dx * dx + dz * dz);
            _state = SiegeState.Create(strength, _inputs);
            _carryHours = 0f;
            Active = true;
            Sieges++;
        }
    }
}
