// CityZonePlan.Waterfront: the city's sea front (port, esplanade) and its lab summary.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private static readonly float[] ShoreBands = { 30f, 60f, 120f, 240f };

        /// <summary>Dry inside cells by distance from the sea and zone, for the lab log: "&lt;30:Low=12,Port=3 &lt;60:...".</summary>
        public string ShoreZoneSummary()
        {
            if (_zone == null)
                return string.Empty;
            var distance = SeaDistance();
            var kinds = Enum.GetValues(typeof(CityZoneKind)).Length;
            var counts = new int[ShoreBands.Length * kinds];
            for (var i = 0; i < _zone.Length; i++)
            {
                var band = Array.FindIndex(ShoreBands, limit => distance[i] < limit);
                if (band >= 0 && _inside[i] && !_water[i])
                    counts[band * kinds + (int)_zone[i]]++;
            }
            var text = new StringBuilder();
            for (var b = 0; b < ShoreBands.Length; b++)
            {
                text.Append(b == 0 ? "<" : " <").Append(ShoreBands[b]).Append(':');
                for (var k = 0; k < kinds; k++)
                    if (counts[b * kinds + k] > 0)
                        text.Append((CityZoneKind)k).Append('=').Append(counts[b * kinds + k]).Append(',');
            }
            return text.Append(PortLossSummary(distance)).ToString();
        }

        /// <summary>Lab log: planned Port cells the reserve pass took, by sea band, " portLost &lt;30:steep=4,other=9 ...".</summary>
        private string PortLossSummary(float[] distance)
        {
            if (_planned == null)
                return string.Empty;
            var counts = new int[ShoreBands.Length * 4];
            for (var i = 0; i < _zone.Length; i++)
            {
                var band = Array.FindIndex(ShoreBands, limit => distance[i] < limit);
                if (band >= 0 && _planned[i] == CityZoneKind.Port)
                    counts[band * 4 + PortLossKind(i)]++;
            }
            var text = new StringBuilder(" portLost");
            for (var b = 0; b < ShoreBands.Length; b++)
                text.Append(" <").Append(ShoreBands[b]).Append(":steep=").Append(counts[b * 4])
                    .Append(",off=").Append(counts[b * 4 + 1]).Append(",piece=").Append(counts[b * 4 + 2])
                    .Append(",kept=").Append(counts[b * 4 + 3]);
            return text.ToString();
        }

        /// <summary>0 steep, 1 shaped ground off the land, 2 other (small piece), 3 kept as Port.</summary>
        private int PortLossKind(int i)
        {
            if (_zone[i] == CityZoneKind.Port)
                return 3;
            if (_steep[i] > ReserveSlope)
                return 0;
            return _offGround != null && _offGround[i] ? 1 : 2;
        }

        private bool[] _offGround;

        /// <summary>Lab log: how many areas have their centre in each sea-distance band, "&lt;30=4 &lt;60=9 ...".</summary>
        public string ShoreAreaSummary(IEnumerable<CityNamedArea> areas)
        {
            if (_zone == null)
                return string.Empty;
            _seaDistance ??= SeaDistance();
            var counts = new int[ShoreBands.Length];
            foreach (var area in areas)
            {
                var x = Mathf.RoundToInt((area.centerXZ.x - _ground.OriginXZ.x) / _cell - 0.5f) - _x0;
                var z = Mathf.RoundToInt((area.centerXZ.y - _ground.OriginXZ.y) / _cell - 0.5f) - _z0;
                if (x < 0 || z < 0 || x >= _cols || z >= _rows)
                    continue;
                var band = Array.FindIndex(ShoreBands, limit => _seaDistance[z * _cols + x] < limit);
                if (band >= 0)
                    counts[band]++;
            }
            return string.Join(" ", Array.ConvertAll(ShoreBands, b => "<" + b + "=" + counts[Array.IndexOf(ShoreBands, b)]));
        }

        private float[] _seaDistance;

        private float[] SeaDistance()
        {
            var sea = new bool[_zone.Length];
            for (var i = 0; i < sea.Length; i++)
                sea[i] = IsSeaLocal(i % _cols, i / _cols);
            return DistanceTo(sea);
        }
    }
}
