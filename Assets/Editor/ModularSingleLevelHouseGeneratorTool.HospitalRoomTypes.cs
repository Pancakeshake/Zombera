#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly Dictionary<RoomType, RoomType> s_HospitalPropFallback = new()
        {
            [RoomType.Reception] = RoomType.Office,
            [RoomType.NurseStation] = RoomType.Office,
            [RoomType.Waiting] = RoomType.LivingRoom,
            [RoomType.Lounge] = RoomType.LivingRoom,
            [RoomType.Physio] = RoomType.LivingRoom,
            [RoomType.Emergency] = RoomType.Bedroom,
            [RoomType.ExamRoom] = RoomType.Bedroom,
            [RoomType.Recovery] = RoomType.Bedroom,
            [RoomType.Ward] = RoomType.Bedroom,
            [RoomType.Imaging] = RoomType.Utility,
            [RoomType.OperatingTheatre] = RoomType.Utility,
            [RoomType.CleanUtility] = RoomType.Utility,
            [RoomType.DirtyUtility] = RoomType.Utility,
            [RoomType.Laboratory] = RoomType.Kitchen,
            [RoomType.Scrub] = RoomType.Bathroom,
            [RoomType.LiftShaft] = RoomType.Storage
        };

        /// <summary>
        ///     The existing room type whose props, size and privacy class a hospital room borrows.
        ///     Types outside the table return themselves.
        /// </summary>
        internal static RoomType HospitalPropFallback(RoomType type) =>
            s_HospitalPropFallback.TryGetValue(type, out var fallback) ? fallback : PolicePropFallback(type); // police-station dispatch
    }
}
#endif
