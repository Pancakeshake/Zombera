// SandboxRun.cs — the tick loop. Program.Main owns the SimClock here: one 0.25 s tick, a 10 s world tick
// for every city, one metrics line per city per world tick, and one frame per in-game hour for one city.
// Everything written to metrics/summary is deterministic; wall time goes to timings.json only.
//
// Brief 45A adds four opt-in layers, all inert on a default run so the seed-1 golden is unchanged:
//   --rules turning   the linked CollapseBudget/CollapsePicker policy and TurnScheduler/TurnRules rise delay
//   --trace           events.ndjson (state-diff events, one line per turn/collapse/spawn/death/shelter)
//   --resident-snapshot  residents-final.ndjson (one line per registered house, after the last tick)
//   --scenario ...    triggers, a forced day, a forced outbreak origin and the home monitor
//   player home       an IHouseRecord/HouseLab adapter over the shipped ownership + door stores
//
// The invariants live in SandboxRun.Invariants.cs and the scenario hooks in SandboxRun.Scenario.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Metrics;
using Zombera.Sandbox.Render;
using Zombera.Sandbox.World;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal sealed class SandboxOptions
    {
        public int Seed = 1;
        public int Days = 7;
        public string City;
        public string OutDir;
        public bool Timing;
        public string RepoRoot;
        public bool SelfTest;
        public bool CheckGolden;
        public string GoldenPath;

        // Brief 45A — all default off so a plain run is byte-identical to the frozen golden.
        public bool RulesTurning;
        public bool Trace;
        public bool ClaimPlayerHome;
        public float HomeRadiusM = 3f;
        public int DayShift;
        public ScenarioFile Scenario;
        public string ScenarioPath;
        public string AllScenarios;

        // Brief 57 — opt-in end-of-run per-house resident state. Off by default: a run without it writes
        // no extra file and every existing output (metrics, summary, events, frames) is unchanged.
        public bool ResidentSnapshot;
        public bool PositionFrames;

        // Brief 45B — both default off; `--layers` only changes the opt-in render path and `--seeds`
        // dispatches to the sweep before a single run is started.
        public OverlayLayer Layers;
        public List<int> Seeds;

        // Brief 46 — population input variants, both default off so a plain run keeps the frozen golden.
        // `PopulationFallback` reproduces the live host as measured on 2026-10-28 (it called
        // PopulationGenerator without a HouseBedroomTable); `StoreysFromData` feeds the live
        // HousePlanAsset._plan.storeyCount instead of the record default 1.
        public bool PopulationFallback;
        public bool StoreysFromData;
        public bool PlanFootprint;

        // Brief 58 — `--outbreak-grace off|auto|0..60`, default off. The static default is what lets
        // SeedSweep's per-seed options (which copy only their own fields) inherit the process's flag
        // without a SeedSweep.cs edit; a parsed run always assigns its own value.
        public static string DefaultOutbreakGrace = "off";
        private string _outbreakGrace;

        public string OutbreakGrace
        {
            get => _outbreakGrace ?? DefaultOutbreakGrace;
            set => _outbreakGrace = value;
        }

        public int OutbreakGraceDays;
    }

    internal sealed class SandboxResult
    {
        public SummaryRoot Summary;
        public int FrameCount;
        public long ElapsedMs;
        public double SumTickMs;
        public double MaxTickMs;
        public int WorldTicks;
        public List<string> FrameNames = new();
        public int EventsWritten;
        public int HomeViolations;
        public int HomeFirstTick = -1;
        public int HomeViolationTicks;
        public LabHouse PlayerHome;
        public int TriggeredEvents;
    }

    internal sealed partial class SandboxRun
    {
        private const float FullOutbreakThreshold = 0.85f;

        private readonly ChainInputs _inputs;
        private readonly SandboxOptions _options;
        private readonly List<CityRuntime> _cities = new();
        private readonly List<TurnHost> _turning = new();
        private readonly List<int[]> _previousState = new();
        private readonly int[] _counts = new int[PopulationStates.Count];
        private int _conservationChecks;
        private int _conservationBreaks;
        private int _maxBeforeOutbreak;
        private int _badFrontSamples;
        private float _maxFrontRadius;
        private string _renderCityId;
        private HouseLab _houses;
        private EventTrace _trace;
        private int _triggerCursor;
        private int _homeMaxViolations;
        private string _homeDetail;

        // Brief 58 — the run's effective first outbreak day. `off` leaves it at DefaultStartDay and
        // touches no product state, so metrics and summary stay byte-identical to the golden.
        private int _outbreakStartDay = OutbreakStep.DefaultStartDay;
        private bool _outbreakGraceOn;

        private SandboxRun(ChainInputs inputs, SandboxOptions options)
        {
            _inputs = inputs;
            _options = options;
        }

        public static SandboxResult Run(ChainInputs inputs, List<CityDefinition> definitions,
            SandboxOptions options)
        {
            return new SandboxRun(inputs, options).Execute(definitions);
        }

        private SandboxResult Execute(List<CityDefinition> definitions)
        {
            var started = Stopwatch.StartNew();
            _outbreakGraceOn = !OutbreakGrace.IsOff(_options);
            _outbreakStartDay = OutbreakGrace.ResolveStartDay(_options, _options.Seed);
            var framesDirectory = Path.Combine(_options.OutDir, "frames");
            Directory.CreateDirectory(framesDirectory);
            foreach (var stale in Directory.GetFiles(framesDirectory, "*.png")) File.Delete(stale);
            foreach (var definition in definitions)
            {
                var field = DensityField.Build(definition.Settlement);
                var generation = PopulationGenerator.Generate(_options.Seed, definition.Settlement,
                    definition.Houses, field, _options.PopulationFallback ? null : _inputs.Bedrooms);
                var policy = _options.RulesTurning ? new TurningSeedingPolicy() : null;
                var city = new CityRuntime(definition, _inputs, _options.Seed, generation, policy);
                _cities.Add(city);
                _turning.Add(_options.RulesTurning
                    ? new TurnHost(city.Settlement.Id, city.Store.PersonCount, city.Seed)
                    : null);
                _previousState.Add(new int[city.Store.PersonCount]);
            }

            var renderCity = ResolveRenderCity(_cities, _options.City);
            _renderCityId = renderCity.Settlement.Id;
            var renderer = new TopDownMap(renderCity, _inputs, _options.Layers);
            var clock = new SimClock();
            var result = new SandboxResult();
            var lastWholeHour = 0;
            var phase = clock.Phase;
            PrepareHouses(result);
            _trace = new EventTrace(_options.OutDir, _options.Trace, _houses?.HouseIdsByCity());
            PrepareTriggers();
            var metricsPath = Path.Combine(_options.OutDir, "metrics.ndjson");
            try
            {
                ApplyOutbreakSchedule();
                using var metrics = new StreamWriter(metricsPath, false, new UTF8Encoding(false));
                using var positions = _options.PositionFrames
                    ? File.Create(Path.Combine(_options.OutDir, "positions.ndjson"))
                    : null;
                metrics.NewLine = "\n";
                var totalTicks = _options.Days * SimClock.TicksPerGameDay;
                for (var step = 0; step < totalTicks; step++)
                {
                    clock.Advance();
                    if (clock.IsWorldTick) StepWorld(clock, metrics, result);
                    else CollectTurns(clock);
                    var hourTick = clock.TickHour(lastWholeHour, phase);
                    lastWholeHour = hourTick.LastWholeHour;
                    phase = hourTick.Phase;
                    if (hourTick.HourChanged) RenderFrame(renderer, renderCity, clock, result, positions);
                }
            }
            finally
            {
                _trace?.Dispose();
                OutbreakGrace.Restore();
            }

            started.Stop();
            result.ElapsedMs = started.ElapsedMilliseconds;
            result.PlayerHome = _houses?.PlayerHome;
            result.HomeViolations = _homeMaxViolations;
            result.HomeFirstTick = _homeFirstTick;
            result.HomeViolationTicks = _homeViolationTicks;
            result.Summary = BuildSummary(result);
            WriteSummary(result.Summary);
            // Brief 57: after the last tick, beside the summary, and only for an opted-in run.
            if (_options.ResidentSnapshot) ResidentSnapshot.Write(_options.OutDir, _cities, _houses);
            WritePopulationInputs();
            WriteScenarioInputs(result);
            return result;
        }

        /// <summary>
        ///     Puts the resolved day on the gate and on every city's step. Both are set on purpose: the
        ///     worktree Model copies the gate into OutbreakStep.BeginTick while main's Model reads its own
        ///     StartDay field, so one write alone would only work on one of the two trees.
        /// </summary>
        private void ApplyOutbreakSchedule()
        {
            if (!_outbreakGraceOn) return;
            OutbreakGrace.Apply(_outbreakStartDay);
            foreach (var city in _cities) city.Outbreak.StartDay = _outbreakStartDay;
        }

        /// <summary>
        ///     Records the non-default population path beside the run. Written only when a brief-46 flag is on,
        ///     so a default run's file set (and therefore the golden) is untouched.
        /// </summary>
        private void WritePopulationInputs()
        {
            if (!_options.PopulationFallback && !_options.StoreysFromData && !_options.PlanFootprint) return;
            var payload = new
            {
                bedroomTable = _options.PopulationFallback ? "fallback" : "plans",
                storeys = _options.StoreysFromData ? "archetype-storeys.json" : "one",
                footprint = _options.PlanFootprint ? "plan-cells" : "placed-bounds"
            };
            File.WriteAllText(Path.Combine(_options.OutDir, "population-inputs.json"),
                JsonSerializer.Serialize(payload, JsonOptions()) + "\n", new UTF8Encoding(false));
        }

        private int _homeFirstTick = -1;
        private int _homeViolationTicks;

        private void StepWorld(SimClock clock, StreamWriter metrics, SandboxResult result)
        {
            result.WorldTicks++;
            var day = clock.Day + _options.DayShift;
            SetGateClock(day, clock.DayFraction);
            RunTriggers(clock, day, result);
            for (var i = 0; i < _cities.Count; i++)
            {
                var city = _cities[i];
                var watch = _options.Timing ? Stopwatch.StartNew() : null;
                city.Outbreak.Step(day, clock.DayFraction, clock.Seconds);
                if (_turning[i] != null)
                    _turning[i].ObserveCollapses(city.Store, _previousState[i], clock.Seconds);
                watch?.Stop();
                var tickMs = watch != null ? watch.Elapsed.TotalMilliseconds : 0d;
                city.UpdateFront();
                _trace?.Observe(city, clock, day, city.Store);

                city.Store.CollectStateCounts(_counts);
                var total = 0;
                for (var s = 0; s < _counts.Length; s++) total += _counts[s];
                _conservationChecks++;
                if (total != city.Store.PersonCount) _conservationBreaks++;
                if (day < _outbreakStartDay) TrackPreOutbreak(_counts);
                TrackFront(city);
                CheckPlayerHome(city, clock, day);

                var sample = new TickSample(clock.Tick, day, clock.DayFraction, city.Settlement.Id,
                    city.Snapshot(), tickMs);
                metrics.WriteLine(TickMetrics.Line(sample));
                result.SumTickMs += tickMs;
                if (tickMs > result.MaxTickMs) result.MaxTickMs = tickMs;

                if (clock.Tick == 3 * SimClock.TicksPerGameDay) city.Day3 = city.Snapshot();
                if (clock.Tick == _options.Days * SimClock.TicksPerGameDay) city.Day7 = city.Snapshot();
            }
        }

        /// <summary>Runs the linked turn queue on every 0.25 s tick, as DeathTurnService.Update does.</summary>
        private void CollectTurns(SimClock clock)
        {
            if (!_options.RulesTurning) return;
            var gateOpen = OutbreakGateRules.AllowsSpawningOnDay(_gateDay);
            for (var i = 0; i < _turning.Count; i++) _turning[i]?.CollectDue(clock.Seconds, gateOpen);
        }

        private static int _gateDay = 1;

        /// <summary>Feeds the pure outbreak gate clock day, so AllowsSpawningOnDay is live with zero Unity shims.</summary>
        private static void SetGateClock(int day, float dayFraction)
        {
            _gateDay = day;
        }

        private void TrackPreOutbreak(int[] counts)
        {
            var infected = counts[(int)PersonState.Infected] + counts[(int)PersonState.Collapsed] +
                           counts[(int)PersonState.Turned] + counts[(int)PersonState.Dead];
            if (infected > _maxBeforeOutbreak) _maxBeforeOutbreak = infected;
        }

        private void TrackFront(CityRuntime city)
        {
            if (city.FrontCells < 0 || float.IsNaN(city.FrontRadiusM) || float.IsInfinity(city.FrontRadiusM))
                _badFrontSamples++;
            var diagonal = MathF.Sqrt(city.Grid.Columns * city.Grid.Columns + city.Grid.Rows * city.Grid.Rows) *
                           WalkGrid.CellSizeMeters;
            if (city.FrontRadiusM > diagonal + 1f) _badFrontSamples++;
            if (city.FrontRadiusM > _maxFrontRadius) _maxFrontRadius = city.FrontRadiusM;
        }

        private void RenderFrame(TopDownMap renderer, CityRuntime city, SimClock clock, SandboxResult result, Stream positions)
        {
            var name = "t" + clock.Tick.ToString("00000", System.Globalization.CultureInfo.InvariantCulture) + ".png";
            renderer.RenderFrame(Path.Combine(_options.OutDir, "frames", name), city, clock.Tick);
            if (positions != null)
                PositionFrames.Write(positions, city.Store, city.Settlement.Id, clock, _options.DayShift);
            result.FrameNames.Add(name);
            result.FrameCount++;
        }

        private static CityRuntime ResolveRenderCity(List<CityRuntime> cities, string requested)
        {
            if (string.IsNullOrEmpty(requested)) return cities[0];
            foreach (var city in cities)
            {
                if (string.Equals(city.Settlement.Id, requested, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(city.Settlement.Name, requested, StringComparison.OrdinalIgnoreCase))
                    return city;
            }

            throw new ArgumentException("no seed city matches '" + requested + "'");
        }

        private SummaryRoot BuildSummary(SandboxResult result)
        {
            var cities = new List<CitySummary>(_cities.Count);
            foreach (var city in _cities)
            {
                cities.Add(new CitySummary
                {
                    Id = city.Settlement.Id,
                    Name = city.Settlement.Name,
                    Kind = city.Definition.Site != null ? city.Definition.Site.Kind : "spatial",
                    Houses = city.Houses,
                    ResidentialHouses = city.ResidentialHouses,
                    Households = city.Households,
                    Persons = city.Persons,
                    CitySeed = city.Seed,
                    Day3 = ToBlock(city.Day3),
                    Day7 = ToBlock(city.Day7)
                });
            }

            var residential = 0;
            foreach (var city in _cities)
                foreach (var house in city.Definition.Houses)
                    if (house.Residential) residential++;

            return new SummaryRoot
            {
                Seed = _options.Seed,
                Days = _options.Days,
                TickSeconds = SimClock.TickSeconds,
                WorldTickEvery = SimClock.WorldTickEvery,
                RenderCity = _renderCityId,
                Totals = new TotalsSummary
                {
                    Cities = _cities.Count,
                    Records = TotalPersons(),
                    Buildings = _inputs.Buildings.Count,
                    Lots = _inputs.Lots.Count,
                    Streets = _inputs.Streets.Count,
                    RoadPolylines = _inputs.Roads.Count,
                    CitySites = _inputs.CitySites.Count,
                    LandmarkSites = _inputs.LandmarkSites.Count,
                    ResidentialBuildings = residential
                },
                Cities = cities,
                Live = new LiveReference(),
                Invariants = BuildInvariants(result)
            };
        }

        private int TotalPersons()
        {
            var total = 0;
            foreach (var city in _cities) total += city.Store.PersonCount;
            return total;
        }

        private static CountBlock ToBlock(DayCounts counts)
        {
            if (counts == null) return new CountBlock();
            return new CountBlock
            {
                Alive = counts.Alive,
                Sheltering = counts.Sheltering,
                Infected = counts.Infected,
                Collapsed = counts.Collapsed,
                Turned = counts.Turned,
                Dead = counts.Dead,
                Fled = counts.Fled,
                FrontCells = counts.FrontCells,
                FrontRadiusM = counts.FrontRadiusM
            };
        }

        private void WriteSummary(SummaryRoot summary)
        {
            var options = JsonOptions();
            var path = Path.Combine(_options.OutDir, "summary.json");
            var text = JsonSerializer.Serialize(summary, options);
            if (_outbreakGraceOn) text = AddOutbreakKeys(text);
            File.WriteAllText(path, text + "\n", new UTF8Encoding(false));
        }

        /// <summary>
        ///     Brief 58: only a flagged run gains the two schedule keys, so the off path keeps the exact
        ///     summary bytes the golden hashes. Appending through JsonNode leaves every existing field alone.
        /// </summary>
        private string AddOutbreakKeys(string text)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(text).AsObject();
            node["outbreakStartDay"] = _outbreakStartDay;
            node["outbreakGraceDays"] = _outbreakStartDay - 1;
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        internal static JsonSerializerOptions JsonOptions()
        {
            return new JsonSerializerOptions { WriteIndented = true, IncludeFields = true };
        }
    }
}
