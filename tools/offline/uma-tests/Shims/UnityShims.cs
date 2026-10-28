// Minimal shims for UMA-zombies harness types that are not available offline.
// The GrandPlan traffic/road shims were not ported: the compiled UMA-zombies folders do not
// reference those types. Add a shim here (same namespace and shape as the real type) only
// when a linked source needs one; this file is never compiled into Unity.

using UnityEngine;

namespace Zombera.Environment
{
    /// <summary>Shim for the real DayNightController. Only DayNumber is read.</summary>
    public class DayNightController : MonoBehaviour
    {
        public int DayNumber;
    }
}

namespace Zombera.OfflineTests
{
    internal static class ShimMarker
    {
        public const string Ported = "UMA-zombies";
    }
}
