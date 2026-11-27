using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Spreads one 10 s outbreak tick per city across frames. Each city's <see cref="OutbreakStep" /> keeps
    ///     its own resumable cursor; this scheduler hands out a fair share of the frame's person budget and
    ///     removes a city's request once its tick completes. No allocation after the first few ticks: the
    ///     pending list and its entries are reused.
    ///     Unity-free on purpose: popsim2d and the EditMode tests link this file unchanged.
    /// </summary>
    public sealed class PopulationTickScheduler
    {
        /// <summary>Smallest slice worth handing to a city, so a household overrun can finish atomically.</summary>
        public const int MinimumSlicePersons = 8;

        public int MaxPersonsPerFrame = 2000;

        private readonly List<Entry> _pending = new(16);

        private struct Entry
        {
            public OutbreakStep Step;
            public int Day;
            public float Fraction;
            public float Now;
            public bool Started;
        }

        public int PendingCount => _pending.Count;

        /// <summary>True when this step already has a tick waiting, so a caller never double-requests one.</summary>
        public bool IsPending(OutbreakStep step)
        {
            for (var i = 0; i < _pending.Count; i++)
                if (ReferenceEquals(_pending[i].Step, step)) return true;
            return false;
        }

        /// <summary>
        ///     Queues one tick for a city. Returns false when that city already has a tick queued (the first
        ///     request wins, so a busy frame cannot double the work).
        /// </summary>
        public bool Request(OutbreakStep step, int day, float fraction, float now)
        {
            if (step == null) throw new ArgumentNullException(nameof(step));
            if (IsPending(step)) return false;
            _pending.Add(new Entry { Step = step, Day = day, Fraction = fraction, Now = now });
            return true;
        }

        /// <summary>
        ///     Runs up to <see cref="MaxPersonsPerFrame" /> person visits across the pending ticks and returns
        ///     how many were spent. Finished ticks are removed. Call once per frame.
        /// </summary>
        public int Advance()
        {
            var budget = MaxPersonsPerFrame < MinimumSlicePersons
                ? MinimumSlicePersons
                : MaxPersonsPerFrame;
            var spent = 0;
            var index = 0;
            while (index < _pending.Count && spent < budget)
            {
                var entry = _pending[index];
                var share = Share(budget - spent, _pending.Count - index);
                if (!entry.Started)
                {
                    entry.Step.BeginTick(entry.Day, entry.Fraction, entry.Now);
                    entry.Started = true;
                    _pending[index] = entry;
                }

                var complete = entry.Step.AdvanceTick(share);
                spent += entry.Step.LastSlicePersons;
                if (complete)
                {
                    RemoveAt(index);
                    continue;
                }

                index++;
            }

            return spent;
        }

        /// <summary>Drops every pending tick, for a world-session reset.</summary>
        public void Clear()
        {
            _pending.Clear();
        }

        private static int Share(int remaining, int cities)
        {
            if (cities <= 0) return remaining;
            var share = remaining / cities;
            return share < 1 ? 1 : share;
        }

        private void RemoveAt(int index)
        {
            var last = _pending.Count - 1;
            if (index != last) _pending[index] = _pending[last];
            _pending.RemoveAt(last);
        }
    }
}
