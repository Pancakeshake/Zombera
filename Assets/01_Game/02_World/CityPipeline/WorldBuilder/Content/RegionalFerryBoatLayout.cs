using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct RegionalFerryBoatPose
    {
        public readonly Vector2 PositionXZ;
        public readonly Vector2 ForwardXZ;
        public readonly ulong DockedLandingId;
        public readonly ulong DestinationLandingId;
        public readonly double NextDepartureMinute;

        public RegionalFerryBoatPose(Vector2 position, Vector2 forward, ulong docked, ulong destination, double departure)
        {
            PositionXZ = position;
            ForwardXZ = forward;
            DockedLandingId = docked;
            DestinationLandingId = destination;
            NextDepartureMinute = departure;
        }
    }

    public readonly struct RegionalFerryDock
    {
        public readonly ulong Id;
        public readonly Vector2 ShoreXZ;
        public readonly Vector2 BerthXZ;
        public readonly Vector2 WaterwardXZ;
        public readonly Vector2 BoardingXZ;

        internal RegionalFerryDock(ulong id, Vector2 shore, Vector2 berth)
        {
            Id = id;
            ShoreXZ = shore;
            BerthXZ = berth;
            WaterwardXZ = (berth - shore).normalized;
            BoardingXZ = berth - WaterwardXZ * 0.55f;
        }
    }

    /// <summary>Shared geometry and clock sampling for the moving passenger launch.</summary>
    public static class RegionalFerryBoatLayout
    {
        public const float LengthMeters = 7.2f;
        public const float BeamMeters = 3.2f;
        public const float DeckAboveWaterMeters = 0.75f;
        internal const float SternGapMeters = 0.4f;
        internal const float PassengerForwardMeters = -1.5f;

        public static bool TryGetDock(RegionalSite site, out RegionalFerryDock dock)
        {
            dock = default;
            if (site?.Kind != RegionalSiteKind.FerryLanding || site.Access == null)
                return false;
            foreach (var access in site.Access)
            {
                if (access.Kind != "FerryBoardwalk" || access.PointsXZ is not { Count: >= 2 } points ||
                    (points[^1] - points[0]).sqrMagnitude < 4f)
                    continue;
                dock = new RegionalFerryDock(site.Id, points[0], points[^1]);
                return true;
            }
            return false;
        }

        public static RegionalFerryBoatPose Sample(RegionalFerryService service,
            RegionalFerryDock from, RegionalFerryDock to, double minute)
        {
            var raw = service.SampleBoat(minute);
            if (raw.DockedLandingId != 0)
            {
                var dock = raw.DockedLandingId == from.Id ? from : to;
                return new RegionalFerryBoatPose(DockedCenter(dock), dock.WaterwardXZ,
                    dock.Id, raw.DestinationLandingId, raw.NextDepartureMinute);
            }

            var leaving = raw.DestinationLandingId == to.Id ? from : to;
            var arriving = raw.DestinationLandingId == to.Id ? to : from;
            var progress = Mathf.Clamp01((float)(1d - (raw.NextDepartureMinute - service.TurnaroundMinutes - minute)
                / service.DurationMinutes));
            // Move clear of each pier before turning. Leaving and approaching use the same hull heading.
            const float maneuverFraction = 0.23f;
            var depart = Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(progress / maneuverFraction));
            var arrive = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - 1f + maneuverFraction) / maneuverFraction));
            var offset = (LeavingOffset(leaving, depart) + LeavingOffset(arriving, arrive));
            var heading = BlendHeading(raw.ForwardXZ, leaving.WaterwardXZ, depart);
            heading = BlendHeading(heading, arriving.WaterwardXZ, arrive);
            return new RegionalFerryBoatPose(raw.PositionXZ + offset, heading, 0, raw.DestinationLandingId,
                raw.NextDepartureMinute);
        }

        private static Vector2 BlendHeading(Vector2 a, Vector2 b, float t)
        {
            var from = Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg;
            var to = Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg;
            var angle = (from + Mathf.DeltaAngle(from, to) * t) * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }

        internal static Vector2 DockedCenter(RegionalFerryDock dock) =>
            dock.BerthXZ + LeavingOffset(dock, 1f);

        private static Vector2 LeavingOffset(RegionalFerryDock dock, float amount) =>
            dock.WaterwardXZ * ((LengthMeters * 0.5f + SternGapMeters) * amount);

        public static Vector2 PassengerXZ(RegionalFerryBoatPose pose) =>
            pose.PositionXZ + pose.ForwardXZ * PassengerForwardMeters;

        // Clockwise plan, with the bow at positive local Z.
        public static IReadOnlyList<Vector2> HullOutline { get; } = Array.AsReadOnly(new[]
        {
            new Vector2(-1.45f, -3.60f), new Vector2(-1.60f, 1.65f),
            new Vector2(-0.85f, 2.92f), new Vector2(0f, 3.60f),
            new Vector2(0.85f, 2.92f), new Vector2(1.60f, 1.65f), new Vector2(1.45f, -3.60f)
        });
    }
}
