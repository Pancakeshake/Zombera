using System.Collections.Generic;

namespace Zombera.InventoryLab
{
    internal sealed class ScenarioResult
    {
        public ScenarioResult(string id, string name, string expectation, bool passed, string detail)
        {
            Id = id;
            Name = name;
            Expectation = expectation;
            Passed = passed;
            Detail = detail ?? string.Empty;
        }

        public string Id { get; }
        public string Name { get; }
        public string Expectation { get; }
        public bool Passed { get; }
        public string Detail { get; }
    }

    internal sealed class DistributionRow
    {
        public DistributionRow(string kind, string stage, double meanCount, double fillRatio)
        {
            Kind = kind;
            Stage = stage;
            MeanCount = meanCount;
            FillRatio = fillRatio;
        }

        public string Kind { get; }
        public string Stage { get; }
        public double MeanCount { get; }
        public double FillRatio { get; }
    }

    internal sealed class ScenarioReport
    {
        private readonly List<ScenarioResult> _results = new List<ScenarioResult>();
        private readonly List<DistributionRow> _distribution = new List<DistributionRow>();

        public IReadOnlyList<ScenarioResult> Results { get { return _results; } }
        public IReadOnlyList<DistributionRow> Distribution { get { return _distribution; } }

        public void Add(ScenarioResult result)
        {
            _results.Add(result);
        }

        public void AddDistribution(DistributionRow row)
        {
            _distribution.Add(row);
        }

        public ScenarioResult Find(string id)
        {
            for (var i = 0; i < _results.Count; i++)
            {
                if (_results[i].Id == id)
                {
                    return _results[i];
                }
            }

            return null;
        }
    }
}
