// WantedRootSweepRule: the pure half of the hidden-root sweep. The host creates three HideAndDontSave +
// DontDestroyOnLoad roots, which survive a play-mode exit in the Editor, so the next Install must remove any
// object that is still called one of those names at the scene root. The name set and the "is this a leftover"
// rule live here (Unity-free) so the offline tests can pin them without an editor.
namespace Zombera.Wanted
{
    public static class WantedRootSweepRule
    {
        public const string ServiceRootName = "~WantedService";
        public const string OfficerPoolRootName = "~PoliceOfficerPool";
        public const string OfficersRootName = "~PoliceOfficers";

        /// <summary>Exact, not a prefix: "~WantedService (1)" or "My~WantedService" is not a host root.</summary>
        public static bool IsRootName(string name)
        {
            return name == ServiceRootName || name == OfficerPoolRootName || name == OfficersRootName;
        }

        /// <summary>
        ///     A leftover is one of the three roots, parentless, and still carrying HideAndDontSave. The parent
        ///     test matters: an officer clone under ~PoliceOfficers is itself named "PoliceOfficer", never one of
        ///     these names, but a caller could reparent a root and the sweep must leave it alone.
        /// </summary>
        public static bool ShouldDestroy(string name, bool hasParent, bool hideAndDontSave)
        {
            return !hasParent && hideAndDontSave && IsRootName(name);
        }
    }
}
