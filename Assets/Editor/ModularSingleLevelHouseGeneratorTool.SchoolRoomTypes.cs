#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly Dictionary<RoomType, RoomType> s_SchoolPropFallback = new()
        {
            [RoomType.Classroom] = RoomType.Dining,
            [RoomType.Library] = RoomType.Office,
            [RoomType.Gym] = RoomType.Storage
        };

        /// <summary>The existing room type whose props a school room borrows.</summary>
        internal static RoomType SchoolPropFallback(RoomType type) =>
            s_SchoolPropFallback.TryGetValue(type, out var fallback) ? fallback : type;
    }
}
#endif
