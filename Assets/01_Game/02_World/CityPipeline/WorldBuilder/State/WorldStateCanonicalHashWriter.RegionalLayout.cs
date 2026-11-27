using System;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    public sealed partial class WorldStateCanonicalHashWriter
    {
        private void WriteRegionalLayout(RegionalLayoutState layout)
        {
            WriteString("regional-layout-v1");
            WriteList(layout.roads, road =>
            {
                WriteInt32(road.id);
                WriteInt32((int)road.roadClass);
                WriteSingle(road.widthMeters);
                WriteBool(road.isDirtTrack);
                WriteList(road.pointsXZ, WriteVector2);
            });
            WriteList(layout.sites, site =>
            {
                WriteString(site.id);
                WriteInt32((int)site.kind);
                WriteVector2(site.center);
                WriteRegionalArray(site.outline, WriteVector2);
                WriteRegionalArray(site.access, WriteRegionalAccess);
            });
            WriteList(layout.parts, part =>
            {
                WriteString(part.siteId);
                WriteString(part.kind);
                WriteString(part.name);
                WriteBool(part.collidable);
                WriteRegionalArray(part.vertices, WriteVector3);
                WriteRegionalArray(part.triangles, WriteInt32);
            });
            WriteList(layout.dryJunctions, WriteVector2);
            if (layout.railServices is { Count: > 0 })
            {
                WriteString("regional-rail-v1");
                WriteList(layout.railServices, WriteRegionalRailService);
                foreach (var rail in layout.railServices)
                    if (rail.physicalTrack is { Length: > 0 })
                        WritePhysicalRail(rail);
            }
        }

        private void WritePhysicalRail(RegionalLayoutRailService service)
        {
            WriteString("rail-vehicle-v1");
            WriteString(service.fromStation);
            WriteString(service.toStation);
            WriteString(service.fromName);
            WriteString(service.toName);
            WriteVector2(service.fromAxis);
            WriteVector2(service.toAxis);
            WriteRegionalArray(service.physicalTrack, WriteVector3);
            WriteRegionalArray(service.trackGround, WriteSingle);
            WriteRegionalArray(service.fromApproach, WriteVector3);
            WriteRegionalArray(service.toApproach, WriteVector3);
            if (service.overpassEnds is { Length: > 0 })
            {
                WriteString("rail-road-overpasses-v1");
                WriteRegionalArray(service.overpassEnds, WriteVector2);
            }
        }

        private void WriteRegionalRailService(RegionalLayoutRailService service)
        {
            WriteString(service.fromStation);
            WriteString(service.toStation);
            WriteInt32(service.fromRoad);
            WriteInt32(service.toRoad);
            WriteRegionalArray(service.fromWalk, WriteVector2);
            WriteRegionalArray(service.toWalk, WriteVector2);
            WriteRegionalArray(service.track, WriteVector2);
        }

        private void WriteRegionalAccess(RegionalLayoutAccess access)
        {
            WriteString(access.kind);
            WriteInt32(access.roadId);
            WriteRegionalArray(access.points, WriteVector2);
        }

        private void WriteRegionalArray<T>(T[] values, Action<T> write)
        {
            WriteInt32(values?.Length ?? 0);
            if (values == null)
                return;
            foreach (var value in values)
                write(value);
        }
    }
}
