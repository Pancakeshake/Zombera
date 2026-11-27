using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct RegionalBusBay
    {
        public RegionalAccess Entry { get; }
        public RegionalAccess Exit { get; }
        public Vector2 PlatformXZ { get; }

        internal RegionalBusBay(RegionalAccess entry, RegionalAccess exit, Vector2 platform)
        {
            Entry = entry;
            Exit = exit;
            PlatformXZ = platform;
        }
    }

    public static class RegionalBusVehicleLayout
    {
        public const float LengthMeters = 8.4f;
        public const float WidthMeters = 2.45f;
        public const float DoorForwardMeters = 1.8f;
        public const float BayWidthMeters = 5.4f;
        public const float BayTurnRadiusMeters = 8f;
        internal const float CurbFromBerthMeters = 1.65f;
        internal const float PlatformFromBerthMeters = 2.2f;
        public const int BayRoadId = int.MinValue;
        internal const string RegionalLinkPrefix = "RegionalBusLink:";
        internal const string UrbanTransferPrefix = "UrbanBusTransfer:";

        internal static bool IsRegionalLink(RegionalAccess access) =>
            access.Kind?.StartsWith(RegionalLinkPrefix, StringComparison.Ordinal) == true;

        internal static bool IsNetworkTag(RegionalAccess access) => IsRegionalLink(access) ||
            access.Kind?.StartsWith(UrbanTransferPrefix, StringComparison.Ordinal) == true;

        public static bool IsBusStop(RegionalSiteKind kind) =>
            kind is RegionalSiteKind.BusStop or RegionalSiteKind.UrbanBusStop;

        public static bool TryGetBay(RegionalSite site, out RegionalBusBay bay)
        {
            RegionalAccess entry = null, exit = null, walk = null;
            foreach (var access in site.Access)
            {
                if (access?.PointsXZ is not { Count: >= 2 })
                    continue;
                switch (access.Kind)
                {
                    case "BusBayIn": entry = access; break;
                    case "BusBayOut": exit = access; break;
                    case "BusStopWalk": walk = access; break;
                }
            }
            bay = default;
            if (entry == null || exit == null || walk == null)
                return false;
            bay = new RegionalBusBay(entry, exit, walk.PointsXZ[^1]);
            return true;
        }

        public static Vector2 PlatformXZ(RegionalSite site)
        {
            if (TryGetBay(site, out var bay))
                return bay.PlatformXZ;
            foreach (var access in site.Access)
                if (access.Kind == "BusStopWalk" && access.PointsXZ.Count >= 2)
                    return Vector2.Lerp(access.PointsXZ[0], access.PointsXZ[1], 0.68f);
            throw new ArgumentException("Bus stop has no roadside walk.", nameof(site));
        }

        public static Vector2 PassengerDoorXZ(RegionalBusPose pose, Vector2 platform)
        {
            var right = new Vector2(pose.ForwardXZ.y, -pose.ForwardXZ.x);
            var side = Vector2.Dot(platform - pose.PositionXZ, right) >= 0f ? 1f : -1f;
            return pose.PositionXZ + pose.ForwardXZ * DoorForwardMeters + right * (side * WidthMeters * 0.5f);
        }
    }
}
