#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly Dictionary<RoomType, RoomType> s_PolicePropFallback = new()
        {
            [RoomType.Briefing] = RoomType.Dining,
            [RoomType.Records] = RoomType.Office,
            [RoomType.Evidence] = RoomType.StorageUnit,
            [RoomType.Booking] = RoomType.Office,
            [RoomType.Interview] = RoomType.Dining
        };

        /// <summary>The existing room type whose props a police room borrows.</summary>
        internal static RoomType PolicePropFallback(RoomType type) =>
            s_PolicePropFallback.TryGetValue(type, out var fallback) ? fallback : SchoolPropFallback(type); // high-school dispatch
    }
}
#endif
