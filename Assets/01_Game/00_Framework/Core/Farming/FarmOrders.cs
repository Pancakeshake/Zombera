// Per-plot crop orders: the player's chosen crop and the plot-id set the hourly poster walks.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Farming
{
    public sealed class FarmOrders
    {
        private readonly Dictionary<long, string> _byPlot =
            new Dictionary<long, string>();

        private readonly List<long> _plotIds = new List<long>();

        // Managed plots stay in _plotIds without an order, so a mature plot can still be harvested
        // after the player clears its crop choice; they simply stop replanting.
        private readonly HashSet<long> _managed = new HashSet<long>();

        public int Count
        {
            get { return _byPlot.Count; }
        }

        public IReadOnlyList<long> PlotIds
        {
            get { return _plotIds; }
        }

        public bool Set(long plotId, string cropId)
        {
            if (string.IsNullOrEmpty(cropId))
            {
                return Clear(plotId);
            }

            string existing;
            if (_byPlot.TryGetValue(plotId, out existing))
            {
                _byPlot[plotId] = cropId;
                return !string.Equals(existing, cropId, StringComparison.Ordinal);
            }

            _byPlot.Add(plotId, cropId);
            if (!_plotIds.Contains(plotId))
            {
                _plotIds.Add(plotId);
            }

            return true;
        }

        public bool TryGet(long plotId, out string cropId)
        {
            return _byPlot.TryGetValue(plotId, out cropId);
        }

        public bool MarkManaged(long plotId)
        {
            var added = _managed.Add(plotId);
            if (!_plotIds.Contains(plotId))
            {
                _plotIds.Add(plotId);
                added = true;
            }

            return added;
        }

        public bool UnmarkManaged(long plotId)
        {
            if (!_managed.Remove(plotId))
            {
                return false;
            }

            if (!_byPlot.ContainsKey(plotId))
            {
                _plotIds.Remove(plotId);
            }

            return true;
        }

        public bool Clear(long plotId)
        {
            if (!_byPlot.Remove(plotId))
            {
                return false;
            }

            if (!_managed.Contains(plotId))
            {
                _plotIds.Remove(plotId);
            }

            return true;
        }

        public FarmOrdersSaveData ToSave()
        {
            var data = new FarmOrdersSaveData();
            for (var i = 0; i < _plotIds.Count; i++)
            {
                var plotId = _plotIds[i];
                string cropId;
                if (!_byPlot.TryGetValue(plotId, out cropId))
                {
                    // Managed-only plots have no choice to save; placement re-marks them on load.
                    continue;
                }

                data.orders.Add(new FarmOrderSaveData
                {
                    plotId = plotId,
                    cropId = cropId
                });
            }

            return data;
        }

        public int Restore(FarmOrdersSaveData data, CropCatalog catalog, List<string> warnings)
        {
            _byPlot.Clear();
            _plotIds.Clear();
            _managed.Clear();
            if (data == null || data.orders == null)
            {
                return 0;
            }

            var warningList = warnings ?? new List<string>();
            var restored = 0;
            for (var i = 0; i < data.orders.Count; i++)
            {
                var row = data.orders[i];
                if (row == null || string.IsNullOrEmpty(row.cropId))
                {
                    warningList.Add(RowPrefix(i) + "cropId is required");
                    continue;
                }

                if (_byPlot.ContainsKey(row.plotId))
                {
                    warningList.Add(RowPrefix(i) + "duplicate plotId " +
                                    row.plotId.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                if (catalog != null)
                {
                    CropDef def;
                    if (!catalog.TryGet(row.cropId, out def))
                    {
                        warningList.Add(RowPrefix(i) + "unknown crop '" + row.cropId + "'");
                        continue;
                    }
                }

                Set(row.plotId, row.cropId);
                restored++;
            }

            return restored;
        }

        private static string RowPrefix(int index)
        {
            return "orders[" + index.ToString(CultureInfo.InvariantCulture) + "]: ";
        }
    }
}
