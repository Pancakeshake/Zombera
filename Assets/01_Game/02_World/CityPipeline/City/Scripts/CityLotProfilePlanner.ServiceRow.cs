// CityLotProfilePlanner partial: what a fallback service row builds and where its lots may not stand.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        // A hamlet's row has a lot for each service it should have, so the mix does not stack four onto one counter (R43: 25 of 49 villages).
        private static string[] RowServices(CitySiteType siteType, IReadOnlyList<CityGroundLot> own)
        {
            var services = Unstack(own);
            foreach (var service in RequiredServices(siteType))
                AddRowService(services, service, own);
            foreach (var quota in ServiceQuotas)
                if (siteType >= quota.MinType)
                    AddRowService(services, quota.Service, own);
            return services.ToArray();
        }

        private static string[] RequiredServices(CitySiteType siteType) =>
            siteType == CitySiteType.Village ? VillageServices : TownServices;

        // A service the town's own lots already hold stays there: the row builds no second pub (R45 s2 Village_1).
        private static void AddRowService(List<string> services, string service, IReadOnlyList<CityGroundLot> own)
        {
            if (!services.Contains(service) && (own == null || !ContainsUse(own, service)))
                services.Add(service);
        }

        // A spot another lot already holds is skipped; its service stacks on the town's own lots (R45 s3 Village_11 inside Metropolis_1).
        private static bool OverlapsPlaced(float[] b, IReadOnlyList<CityGroundLot> placed)
        {
            for (var i = 0; placed != null && i < placed.Count; i++)
                if (placed[i]?.Bounds is { Length: 4 } p && b[0] < p[2] && p[0] < b[2] && b[1] < p[3] && p[1] < b[3])
                    return true;
            return false;
        }

        private const float ServiceRowOwnReachMeters = 200f;

        // A row stands within reach of its town's own lots, not 318 m off (R49 s3 Village_11); a town with none has no limit.
        private static bool NearOwnLots(Vector2 site, IReadOnlyList<CityGroundLot> own)
        {
            var any = false;
            for (var i = 0; own != null && i < own.Count; i++)
            {
                if (!CentreOf(own[i], out var c))
                    continue;
                any = true;
                if (Vector2.Distance(c, site) <= ServiceRowOwnReachMeters)
                    return true;
            }

            return !any;
        }

        // No clear ground near the town: the row stays at its centre and a lot another town holds is left out.
        private static Vector2 NearOwnOr(Vector2 site, IReadOnlyList<CityGroundLot> own, Vector2 centre) =>
            NearOwnLots(site, own) ? site : centre;

        // An own lot stacked with 3+ services keeps its first; the row takes the rest (R51 s2 SmallTown_5: 9 on one lot).
        private static List<string> Unstack(IReadOnlyList<CityGroundLot> own)
        {
            var moved = new List<string>();
            for (var i = 0; own != null && i < own.Count; i++)
            {
                var uses = own[i]?.Use?.Split(',');
                if (uses == null || uses.Length < 3)
                    continue;
                own[i].Use = uses[0].Trim();
                for (var u = 1; u < uses.Length; u++)
                    if (!moved.Contains(uses[u].Trim()))
                        moved.Add(uses[u].Trim());
            }

            return moved;
        }
    }
}
