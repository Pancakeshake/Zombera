// CityOutbreakView.cs
// Scope: the outbreak snapshot another system (the Wanted/Police chat) reads for one city: the state histogram
// plus the one collapse number that says how much of the city is no longer civilian life. It is a copy, not a
// live handle, so the store may change underneath it on the next outbreak tick. Unity-free on purpose: popsim2d
// and the EditMode tests link this file unchanged.

using System;

namespace Zombera.World.Population
{
    /// <summary>One city's outbreak read model. Field order matches the public contract.</summary>
    public readonly struct CityOutbreakView
    {
        public readonly int CityOrdinal;
        public readonly string CityId;
        public readonly string CityName;
        public readonly int Total;
        public readonly int Alive;
        public readonly int Infected;
        public readonly int Collapsed;
        public readonly int Turned;
        public readonly int Dead;
        public readonly int Fled;
        public readonly int Sheltering;

        /// <summary>
        ///     Share of the city no longer living as civilians: <c>1 - (Alive + Sheltering) / Total</c>, or 0 when
        ///     the city has no records. 0 at the start of an outbreak, 1 when nobody is left alive or sheltering.
        /// </summary>
        public readonly float Collapse01;

        /// <param name="total">Must be the sum of the seven state counts; <see cref="CityOutbreakViewBuilder" /> guarantees it.</param>
        public CityOutbreakView(int cityOrdinal, string cityId, string cityName, int total, int alive, int infected,
            int collapsed, int turned, int dead, int fled, int sheltering)
        {
            CityOrdinal = cityOrdinal;
            CityId = cityId;
            CityName = cityName;
            Total = total;
            Alive = alive;
            Infected = infected;
            Collapsed = collapsed;
            Turned = turned;
            Dead = dead;
            Fled = fled;
            Sheltering = sheltering;
            Collapse01 = total <= 0 ? 0f : 1f - (alive + sheltering) / (float)total;
        }
    }

    /// <summary>
    ///     Builds a <see cref="CityOutbreakView" /> from a store's state histogram. The caller owns the scratch
    ///     buffer so a per-tick refresh never allocates: pass any array of at least
    ///     <see cref="CountsLength" /> ints and reuse it.
    /// </summary>
    public static class CityOutbreakViewBuilder
    {
        /// <summary>Length of the state buffer <see cref="Build" /> requires.</summary>
        public const int CountsLength = PopulationStates.Count;

        public static CityOutbreakView Build(int cityOrdinal, string cityId, string cityName, PopulationStore store,
            int[] counts)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (counts == null) throw new ArgumentNullException(nameof(counts));
            if (counts.Length < CountsLength)
                throw new ArgumentException("counts must hold " + CountsLength + " state slots.", nameof(counts));
            var total = store.CollectStateCounts(counts);
            return new CityOutbreakView(cityOrdinal, cityId, cityName, total,
                counts[(int)PersonState.Alive], counts[(int)PersonState.Infected],
                counts[(int)PersonState.Collapsed], counts[(int)PersonState.Turned], counts[(int)PersonState.Dead],
                counts[(int)PersonState.Fled], counts[(int)PersonState.Sheltering]);
        }
    }
}
