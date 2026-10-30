// Metrics.cs — an ordered metric bag with invariant formatting, so reports are byte-stable.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.BuildingLab.Sim
{
    public sealed class MetricBag
    {
        private readonly List<Metric> _items = new List<Metric>();
        private readonly Dictionary<string, string> _index = new Dictionary<string, string>(StringComparer.Ordinal);

        public IReadOnlyList<Metric> Items => _items;

        public void Add(string key, string value)
        {
            if (_index.ContainsKey(key)) throw new InvalidOperationException("duplicate metric '" + key + "'");
            var text = value ?? "";
            _items.Add(new Metric(key, text));
            _index.Add(key, text);
        }

        public void Add(string key, double value) => Add(key, Format(value));

        public void Add(string key, int value) => Add(key, value.ToString(CultureInfo.InvariantCulture));

        public void Add(string key, bool value) => Add(key, value ? "1" : "0");

        public void AddValue(string key, float value) => Add(key, (double)value);

        public bool TryGet(string key, out string value) => _index.TryGetValue(key, out value);

        public static string Format(double value)
        {
            if (double.IsNaN(value)) return "nan";
            if (double.IsPositiveInfinity(value)) return "inf";
            if (double.IsNegativeInfinity(value)) return "-inf";
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
