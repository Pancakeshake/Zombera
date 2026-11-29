// ScenarioModel.cs — the scenario JSON wire shape and the report shape. Pure DTOs: nothing here runs a
// simulation, so the file stays readable as the documented format.
//
//   {
//     "name": "forced-origin-metropolis",
//     "seed": 1, "days": 7, "cities": ["Metropolis_1"],
//     "expectFail": false,
//     "overrides": {
//       "forceDay": 2,
//       "outbreakOrigin": { "city": "Metropolis_1", "x": -1200, "z": 400 },
//       "rules": { "turning": true, "playerHome": true, "homeRadiusM": 3 }
//     },
//     "events": [ { "atTick": 4800, "kind": "forceOutbreak",
//                   "args": { "city": "Metropolis_1", "x": -1200, "z": 400 } } ],
//     "assertions": [
//       { "kind": "metricAtDay", "metric": "turned", "city": "Metropolis_1", "day": 3, "op": ">=", "value": 100 },
//       { "kind": "noZombiesNearPlayerHome", "radiusM": 3 },
//       { "kind": "invariant", "name": "population_conserved" },
//       { "kind": "eventExists", "kind": "turn", "city": "Metropolis_1", "beforeDay": 4 }
//     ]
//   }

using System.Collections.Generic;

namespace Zombera.Sandbox.Sim
{
    internal sealed class ScenarioFile
    {
        public string Name { get; set; }
        public int Seed { get; set; } = 1;
        public int Days { get; set; } = 7;
        public List<string> Cities { get; set; }
        public bool ExpectFail { get; set; }
        public ScenarioOverrides Overrides { get; set; }
        public List<ScenarioTrigger> Events { get; set; }
        public List<ScenarioAssertion> Assertions { get; set; }
    }

    internal sealed class ScenarioOverrides
    {
        public int? ForceDay { get; set; }
        public ScenarioOrigin OutbreakOrigin { get; set; }
        public ScenarioRules Rules { get; set; }
    }

    internal sealed class ScenarioOrigin
    {
        public string City { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
    }

    internal sealed class ScenarioRules
    {
        public bool Turning { get; set; }
        public bool PlayerHome { get; set; }
        public float? HomeRadiusM { get; set; }
    }

    internal sealed class ScenarioTrigger
    {
        public int? AtTick { get; set; }
        public int? AtDay { get; set; }
        public string Kind { get; set; }
        public TriggerArgs Args { get; set; }
    }

    internal sealed class TriggerArgs
    {
        public string City { get; set; }
        public float? X { get; set; }
        public float? Z { get; set; }
        public int? Day { get; set; }
    }

    internal sealed class ScenarioAssertion
    {
        public string Kind { get; set; }
        public string Metric { get; set; }
        public string City { get; set; }
        public int? Day { get; set; }
        public string Op { get; set; }
        public double? Value { get; set; }
        public string Name { get; set; }
        public float? RadiusM { get; set; }
        public int? BeforeDay { get; set; }

        /// <summary>The event kind an <c>eventExists</c> assertion looks for (its own <see cref="Kind" /> is the assertion kind).</summary>
        public string EventKind { get; set; }
    }

    internal sealed class AssertionReport
    {
        public string Kind { get; set; }
        public bool Pass { get; set; }
        public string Expected { get; set; }
        public string Actual { get; set; }
        public int? FirstFailingTick { get; set; }
    }

    internal sealed class ScenarioReport
    {
        public string Name { get; set; }
        public int Seed { get; set; }
        public int Days { get; set; }
        public bool ExpectFail { get; set; }
        public bool Passed { get; set; }
        public string RunDir { get; set; }
        public List<AssertionReport> Assertions { get; set; } = new();
    }

    internal sealed class ScenarioSuiteReport
    {
        public bool Passed { get; set; }
        public List<ScenarioReport> Scenarios { get; set; } = new();
    }
}
