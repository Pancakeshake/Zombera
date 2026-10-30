// Rounds in the magazine plus the per-weapon reserve that feeds a reload.
using System;

namespace Zombera.Combat.Firearms
{
    public sealed class MagazineState
    {
        public MagazineState(int capacity, int rounds, int reserve)
        {
            Capacity = capacity > 0 ? capacity : 0;
            Rounds = Clamp(rounds, 0, Capacity);
            Reserve = reserve > 0 ? reserve : 0;
        }

        public int Capacity { get; }

        public int Rounds { get; internal set; }

        public int Reserve { get; internal set; }

        public bool IsEmpty => Rounds <= 0;

        public bool IsFull => Rounds >= Capacity;

        public int MissingRounds => Capacity - Rounds;

        public bool TryConsumeRound()
        {
            if (Rounds <= 0)
            {
                return false;
            }

            Rounds--;
            return true;
        }

        public void AddReserve(int rounds)
        {
            if (rounds > 0)
            {
                Reserve += rounds;
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
