using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    /// A residency read that also exposes the D4 "living" count in one call. The core seam only
    /// exposes person-by-person reads; world behaviours need the aggregate and this keeps the
    /// reusable buffer inside the adapter.
    /// </summary>
    public interface IHouseResidencyQuery
    {
        bool TryGetResidency(string stableKey, out int residents, out int living);
    }

    /// <summary>D4: a house with residents but no living human left is unowned.</summary>
    public static class HouseResidencyRules
    {
        public static bool IsUninhabited(int residents, int living)
        {
            return residents > 0 && living <= 0;
        }
    }

    /// <summary>
    /// Process-wide seam holder for the Unity-free inventory core. Every seam has a null-object
    /// default, so a missing Stealth / Population / UMA adapter degrades to "no noise, no report,
    /// unknown residency, pre-outbreak" instead of a null reference.
    /// </summary>
    /// <remarks>
    /// Main-thread state only. <see cref="Version" /> moves whenever a seam changes so
    /// <see cref="InventoryWorld" /> can rebuild its search against the current seams.
    /// </remarks>
    public static class InventorySeams
    {
        private sealed class NoSearchNoise : ISearchNoiseSink
        {
            public void Publish(WorldPoint p, float radiusM, object source)
            {
            }
        }

        private sealed class NoTheftReporter : ITheftReporter
        {
            public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
            {
                return 0;
            }
        }

        private sealed class UnknownHouseResidency : IHouseResidency
        {
            public int CopyResidentsByStableKey(string stableKey, int[] buffer)
            {
                return 0;
            }

            public bool TryGetPersonAlive(int personId, out bool aliveHuman)
            {
                aliveHuman = false;
                return false;
            }

            public bool TryGetHouseWealth(string stableKey, out int tier0to3)
            {
                tier0to3 = 0;
                return false;
            }
        }

        private sealed class PreOutbreakStages : IOutbreakStageSource
        {
            public OutbreakStage GetStage(WorldPoint p)
            {
                return OutbreakStage.PreOutbreak;
            }
        }

        private static readonly NoSearchNoise _defaultNoise = new NoSearchNoise();
        private static readonly NoTheftReporter _defaultTheft = new NoTheftReporter();
        private static readonly UnknownHouseResidency _defaultResidency = new UnknownHouseResidency();
        private static readonly PreOutbreakStages _defaultStages = new PreOutbreakStages();

        private static ISearchNoiseSink _noise = _defaultNoise;
        private static ITheftReporter _theft = _defaultTheft;
        private static IHouseResidency _residency = _defaultResidency;
        private static IOutbreakStageSource _stages = _defaultStages;
        private static int _version = 1;

        public static ISearchNoiseSink NoiseSink { get { return _noise; } }
        public static ITheftReporter TheftReporter { get { return _theft; } }
        public static IHouseResidency HouseResidency { get { return _residency; } }
        public static IOutbreakStageSource OutbreakStageSource { get { return _stages; } }

        /// <summary>Bumped on every seam change; <see cref="InventoryWorld" /> compares it.</summary>
        public static int Version { get { return _version; } }

        public static void InstallNoiseSink(ISearchNoiseSink sink)
        {
            var next = sink ?? _defaultNoise;
            if (ReferenceEquals(_noise, next))
            {
                return;
            }

            _noise = next;
            _version++;
            LogActive("ISearchNoiseSink", next);
        }

        public static void InstallTheftReporter(ITheftReporter reporter)
        {
            var next = reporter ?? _defaultTheft;
            if (ReferenceEquals(_theft, next))
            {
                return;
            }

            _theft = next;
            _version++;
            LogActive("ITheftReporter", next);
        }

        public static void InstallHouseResidency(IHouseResidency residency)
        {
            var next = residency ?? _defaultResidency;
            if (ReferenceEquals(_residency, next))
            {
                return;
            }

            _residency = next;
            _version++;
            LogActive("IHouseResidency", next);
        }

        public static void InstallOutbreakStageSource(IOutbreakStageSource source)
        {
            var next = source ?? _defaultStages;
            if (ReferenceEquals(_stages, next))
            {
                return;
            }

            _stages = next;
            _version++;
            LogActive("IOutbreakStageSource", next);
        }

        /// <summary>Restores every null object. Tests only; runtime installers never uninstall.</summary>
        public static void ResetForTests()
        {
            _noise = _defaultNoise;
            _theft = _defaultTheft;
            _residency = _defaultResidency;
            _stages = _defaultStages;
            _version++;
        }

        private static void LogActive(string seam, object implementation)
        {
            Debug.Log("[InventorySeams] " + seam + " = " + implementation.GetType().Name + ".");
        }
    }
}
