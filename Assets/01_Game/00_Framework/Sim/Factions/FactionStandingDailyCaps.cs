// FactionStandingDailyCaps.cs
// Scope: per-faction, per-day accumulators for the standing events that are capped (zombie clears and heals).
// Caps are NOT saved: a reload resets today's caps. Entries are created once and reused, never per call.

using System;
using System.Collections.Generic;

namespace Zombera.Factions
{
    /// <summary>Mutable daily accumulators keyed by faction id; day changes reset that faction's entry.</summary>
    public sealed class FactionStandingDailyCaps
    {
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        /// <summary>
        /// Adds <paramref name="kills"/> to today's total and returns the new zombie-clear points to award now.
        /// </summary>
        public int AddZombieKills(string factionId, int kills, int day, FactionStandingTuning t)
        {
            if (t == null || string.IsNullOrEmpty(factionId) || t.ZombieKillsPerPoint <= 0)
            {
                return 0;
            }

            var entry = GetEntry(factionId, day);
            if (kills <= 0)
            {
                return 0;
            }

            entry.totalKills += kills;

            int cap = t.ZombieDailyCap < 0 ? 0 : t.ZombieDailyCap;
            int earned = entry.totalKills / t.ZombieKillsPerPoint;
            if (earned > cap)
            {
                earned = cap;
            }

            int points = earned - entry.awardedZombiePoints;
            if (points <= 0)
            {
                return 0;
            }

            entry.awardedZombiePoints += points;
            return points;
        }

        /// <summary>Returns the heal points to award now, limited by today's heal cap.</summary>
        public int AddHeal(string factionId, int day, FactionStandingTuning t)
        {
            if (t == null || string.IsNullOrEmpty(factionId) || t.HealPoints <= 0)
            {
                return 0;
            }

            var entry = GetEntry(factionId, day);

            int cap = t.HealDailyCap < 0 ? 0 : t.HealDailyCap;
            int remaining = cap - entry.awardedHealPoints;
            if (remaining <= 0)
            {
                return 0;
            }

            int points = t.HealPoints;
            if (points > remaining)
            {
                points = remaining;
            }

            entry.awardedHealPoints += points;
            return points;
        }

        private Entry GetEntry(string factionId, int day)
        {
            if (!_entries.TryGetValue(factionId, out var entry))
            {
                entry = new Entry();
                _entries[factionId] = entry;
            }

            if (entry.day != day)
            {
                entry.day = day;
                entry.totalKills = 0;
                entry.awardedZombiePoints = 0;
                entry.awardedHealPoints = 0;
            }

            return entry;
        }

        private sealed class Entry
        {
            public int day;
            public int totalKills;
            public int awardedZombiePoints;
            public int awardedHealPoints;
        }
    }
}
