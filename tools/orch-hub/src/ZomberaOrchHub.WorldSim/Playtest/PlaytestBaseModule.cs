// PlaytestBaseModule.cs — Hosts Zombera's exact Building (BuildCatalog), Power (PowerNetworkBuilder,
// PowerCatalog, PowerGridState), Farming (FarmField, CropCatalog, ButcheryRules), and Fire (FireRules, BurnTable).

using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Building;
using Zombera.Farming;
using Zombera.Fire;
using Zombera.Power;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestBaseModule
    {
        private sealed class PowerSourceEntry { public string Id; public string Kind; public float X; public float Z; public float Watts; public float Range; public bool Running; public float FuelHours; }
        private sealed class PowerLoadEntry { public string Id; public string Kind; public float X; public float Z; public float Watts; public int ShedRank; public bool SwitchedOn; }
        private sealed class FireEntry { public int Id; public float X; public float Y; public float Z; public FireState State; public FireTuning Tuning; }

        private readonly UnityLoadedCatalog _catalog;
        private readonly PlaytestInventoryModule _inv;
        private readonly PlaytestCombatModule _combat;
        private readonly List<PlaytestPlacedPieceDto> _placed = new();
        private readonly List<PowerSourceEntry> _sources = new();
        private readonly List<PowerLoadEntry> _loads = new();
        private readonly FarmField _farm = new();
        private readonly List<long> _plotIds = new();
        private readonly List<FireEntry> _fires = new();
        private readonly BurnTable _burnTable = new(64);
        private readonly BurnDamage[] _burnBuf = new BurnDamage[64];
        private PowerGridState _grid;
        private double _nowGameHours = 8.5;
        private int _nextPieceId = 1;
        private int _nextFireId = 1;

        public PlaytestBaseModule(UnityLoadedCatalog catalog, PlaytestInventoryModule inv, PlaytestCombatModule combat)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _inv = inv ?? throw new ArgumentNullException(nameof(inv));
            _combat = combat ?? throw new ArgumentNullException(nameof(combat));
            InitDefaults();
        }

        private void InitDefaults()
        {
            for (long i = 1; i <= 4; i++) { _farm.AddPlot(i, _nowGameHours); _plotIds.Add(i); }
            if (_catalog.Crops.Count > 0)
            {
                _farm.Plant(1, _catalog.Crops.All[0], _nowGameHours);
                _farm.Water(1, _nowGameHours);
            }
            AddPowerNode("generator", 0f, 0f, out _);
            AddPowerNode("water_pump", 6f, 2f, out _);
            AddPowerNode("floodlight", 8f, -3f, out _);
            RebuildPowerGrid();
        }

        public void Tick(float dtSeconds, float dtGameHours)
        {
            _nowGameHours += dtGameHours;
            _farm.AdvanceTo(_nowGameHours, 0f);
            var fireInput = new FireTickInput(_nowGameHours, dtSeconds, dtGameHours, 0f);
            for (var i = 0; i < _fires.Count; i++)
            {
                var f = _fires[i];
                var s = f.State;
                FireRules.Tick(ref s, f.Tuning, in fireInput);
                f.State = s;
            }
            _burnTable.Tick(dtSeconds, _burnBuf);
            if (dtGameHours > 0f)
            {
                var changed = false;
                foreach (var src in _sources)
                {
                    if (!src.Running) continue;
                    src.FuelHours = MathF.Max(0f, src.FuelHours - dtGameHours);
                    if (src.FuelHours <= 0f) { src.Running = false; changed = true; }
                }
                if (changed) RebuildPowerGrid();
            }
        }

        public (bool Ok, string Summary, object Detail) PlaceBuildPiece(string pieceId, int tier, float x, float y, float z, bool freeSandbox, float yawDeg = 0f)
        {
            if (string.IsNullOrWhiteSpace(pieceId) || !BuildCatalog.TryGet(pieceId, out var def))
                return (false, $"Unknown build piece '{pieceId}' (catalog has {BuildCatalog.Count} pieces)", null);

            var clampedTier = Math.Clamp(tier <= 0 ? def.MinTier : tier, def.MinTier, def.MaxTier);
            var costs = def.CostByTier[clampedTier];
            if (!freeSandbox && costs != null)
            {
                foreach (var c in costs)
                    if (_inv.PlayerBag.Count(c.ItemId) < c.Count)
                        return (false, $"Need {c.Count}x {c.ItemId} to build {def.Id} T{clampedTier}", null);
                foreach (var c in costs) _inv.RemoveItem(c.ItemId, c.Count, out _);
            }
            var maxHp = def.MaxHpByTier[clampedTier];
            var piece = new PlaytestPlacedPieceDto
            {
                Id = _nextPieceId++, PieceId = def.Id, Category = def.Category.ToString(), Tier = clampedTier,
                X = MathF.Round(x, 2), Y = MathF.Round(y, 2), Z = MathF.Round(z, 2),
                YawDeg = MathF.Round(yawDeg, 1),
                Width = MathF.Max(0.8f, def.FootprintMeters.X),
                Height = MathF.Max(1.0f, def.FootprintMeters.Y > 0.2f ? def.FootprintMeters.Y : 2.6f),
                Depth = MathF.Max(0.35f, def.FootprintMeters.Z),
                Hp = maxHp, MaxHp = maxHp
            };
            _placed.Add(piece);
            _combat.AddSkillXp("Construction", 5f);
            return (true, $"Placed {def.Id} (Tier {clampedTier}, {maxHp:F0} HP) at ({x:F1}, {z:F1})", piece);
        }

        public (bool Ok, string Summary, object Detail) RemoveBuildPiece(int pieceId)
        {
            var idx = _placed.FindIndex(p => p.Id == pieceId);
            if (idx < 0) return (false, $"Placed piece #{pieceId} not found", null);
            var name = _placed[idx].PieceId;
            _placed.RemoveAt(idx);
            return (true, $"Removed {name} #{pieceId}", null);
        }

        public (bool Ok, string Summary, object Detail) AddPowerNode(string kind, float x, float z, out string nodeId)
        {
            var k = (kind ?? "").Trim().ToLowerInvariant();
            if (PowerCatalog.TryGetSource(k, out var sDef))
            {
                nodeId = $"{k}_{_sources.Count + 1}";
                _sources.Add(new PowerSourceEntry { Id = nodeId, Kind = k, X = x, Z = z, Watts = sDef.RatedWatts, Range = sDef.RangeMeters, Running = true, FuelHours = 18f });
                RebuildPowerGrid();
                return (true, $"Added power source {nodeId} ({sDef.RatedWatts:F0}W)", null);
            }
            if (PowerCatalog.TryGetLoad(k, out var lDef))
            {
                nodeId = $"{k}_{_loads.Count + 1}";
                _loads.Add(new PowerLoadEntry { Id = nodeId, Kind = k, X = x, Z = z, Watts = lDef.Watts, ShedRank = lDef.ShedRank, SwitchedOn = true });
                RebuildPowerGrid();
                return (true, $"Added power load {nodeId} ({lDef.Watts:F0}W, priority {lDef.ShedRank})", null);
            }
            nodeId = "";
            return (false, $"Unknown power piece '{kind}' (valid: generator, generator_large, water_pump, floodlight, lamp)", null);
        }

        public (bool Ok, string Summary, object Detail) TogglePowerNode(string nodeId)
        {
            var src = _sources.FirstOrDefault(s => s.Id == nodeId);
            if (src != null)
            {
                src.Running = !src.Running;
                if (src.Running && src.FuelHours <= 0f) src.FuelHours = 12f;
                RebuildPowerGrid();
                return (true, $"Source {src.Id} -> {(src.Running ? "ON" : "OFF")}", null);
            }
            var ld = _loads.FirstOrDefault(l => l.Id == nodeId);
            if (ld != null)
            {
                ld.SwitchedOn = !ld.SwitchedOn;
                RebuildPowerGrid();
                return (true, $"Load {ld.Id} -> {(ld.SwitchedOn ? "ON" : "OFF")}", null);
            }
            return (false, $"Power node '{nodeId}' not found", null);
        }

        public (bool Ok, string Summary, object Detail) FarmAction(string op, long plotId, string cropId, float growHours)
        {
            if (op == "plant")
            {
                var def = !string.IsNullOrWhiteSpace(cropId) && _catalog.Crops.TryGet(cropId, out var c) ? c : _catalog.Crops.All.FirstOrDefault();
                if (def == null) return (false, "No crops in CropCatalog", null);
                var ok = _farm.Plant(plotId, def, _nowGameHours);
                return (ok, ok ? $"Planted {def.DisplayName} in Plot #{plotId}" : $"Plot #{plotId} not empty or invalid", null);
            }
            if (op == "water")
            {
                var ok = _farm.Water(plotId, _nowGameHours);
                return (ok, ok ? $"Watered Plot #{plotId}" : $"Cannot water Plot #{plotId}", null);
            }
            if (op == "grow")
            {
                var hrs = Math.Clamp(growHours <= 0f ? 24f : growHours, 1f, 240f);
                _nowGameHours += hrs;
                _farm.AdvanceTo(_nowGameHours, 0.2f);
                return (true, $"Advanced farm +{hrs:F0}h (total {_nowGameHours:F1}h)", null);
            }
            if (op == "harvest")
            {
                var farmLvl = (int)MathF.Round(_combat.GetSkillLevel("Farming"));
                if (!_farm.TryHarvest(plotId, farmLvl, out var res))
                    return (false, $"Plot #{plotId} is not ready to harvest yet", null);
                _inv.GiveItem(res.CropItemId, res.Quantity, false);
                if (res.Seeds > 0) _inv.GiveItem(res.SeedItemId, res.Seeds, false);
                _combat.AddSkillXp("Farming", 8f);
                return (true, $"Harvested {res.Quantity}x {res.CropItemId} + {res.Seeds}x {res.SeedItemId}", res);
            }
            if (op == "butcher")
            {
                var row = !string.IsNullOrWhiteSpace(cropId) && _catalog.Butchery.TryGet(cropId, out var r) ? r : _catalog.Butchery.All.FirstOrDefault();
                if (row == null) return (false, "No butchery rows in ButcheryTable", null);
                var cookLvl = (int)MathF.Round(_combat.GetSkillLevel("Cooking"));
                var res = ButcheryRules.For(row, cookLvl);
                var outs = new List<string>();
                foreach (var o in res.Outputs) { _inv.GiveItem(o.ItemId, o.Qty, false); outs.Add($"{o.Qty}x {o.ItemId}"); }
                _combat.AddSkillXp("Cooking", 6f);
                return (true, $"Butchered {row.CarcassItemId} (Cooking {cookLvl}) -> {string.Join(", ", outs)}", outs);
            }
            return (false, $"Unknown farm op '{op}'", null);
        }

        public (bool Ok, string Summary, object Detail) FireAction(string op, float x, float y, float z, float fuel)
        {
            if (op == "ignite")
            {
                var tuning = new FireTuning();
                var state = default(FireState);
                FireRules.Ignite(ref state, tuning, _nowGameHours, MathF.Max(1f, fuel));
                var entry = new FireEntry { Id = _nextFireId++, X = MathF.Round(x, 1), Y = MathF.Round(y, 2), Z = MathF.Round(z, 1), State = state, Tuning = tuning };
                _fires.Add(entry);
                _burnTable.Apply(entry.Id, 8f, 6f, entry.Id);
                return (true, $"Ignited fire #{entry.Id} at ({x:F1}, {z:F1}) with {MathF.Max(1f, fuel):F1} fuel", entry.Id);
            }
            if (op == "extinguish")
            {
                var count = 0;
                for (var i = 0; i < _fires.Count; i++)
                {
                    var s = _fires[i].State;
                    FireRules.Extinguish(ref s, FireOutReason.Extinguished);
                    _fires[i].State = s;
                    count++;
                }
                _burnTable.Clear();
                return (true, $"Extinguished {count} fire(s)", null);
            }
            return (false, $"Unknown fire op '{op}'", null);
        }

        public PlaytestProbeResult RunPowerProbe(PlaytestProbeRequest req)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RebuildPowerGrid();
            var produced = _grid.Networks.Sum(n => n.AvailableWatts);
            var demand = _grid.Networks.Sum(n => n.DemandWatts);
            var shed = _grid.Networks.Sum(n => n.ShedLoadIds.Count);
            sw.Stop();
            return new PlaytestProbeResult
            {
                Ok = true, Probe = "power_grid_24h", ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = $"{_grid.Networks.Count} net(s): {produced:F0}W supply vs {demand:F0}W demand, overload={_grid.AnyOverload}, shed={shed}",
                Metrics = new Dictionary<string, object> { ["networks"] = _grid.Networks.Count, ["supplyW"] = produced, ["demandW"] = demand, ["overload"] = _grid.AnyOverload, ["shedLoads"] = shed }
            };
        }

        public PlaytestBaseSnapshot BuildSnapshot()
        {
            RebuildPowerGrid();
            var nodes = new List<PlaytestPowerNodeDto>();
            foreach (var s in _sources)
                nodes.Add(new PlaytestPowerNodeDto { Id = s.Id, Kind = s.Kind, Role = "Source", Watts = s.Watts, X = s.X, Z = s.Z, Online = s.Running, Powered = s.Running, LoadState = s.Running ? "Supplying" : "Off", FuelHours = MathF.Round(s.FuelHours, 1) });
            foreach (var l in _loads)
            {
                var powered = _grid.HasPower(l.Id);
                var st = _grid.TryGetLoad(l.Id, out var r) ? r.State.ToString() : "Unconnected";
                nodes.Add(new PlaytestPowerNodeDto { Id = l.Id, Kind = l.Kind, Role = "Load", Watts = l.Watts, X = l.X, Z = l.Z, Online = l.SwitchedOn, Powered = powered, LoadState = st });
            }

            var plots = new List<PlaytestFarmPlotDto>();
            foreach (var pid in _plotIds)
            {
                if (_farm.TryGetPlot(pid, out var v))
                    plots.Add(new PlaytestFarmPlotDto { PlotId = pid, CropId = v.CropId ?? "", Stage = v.Stage.ToString(), Progress01 = MathF.Round((float)v.GrowthFraction, 2), Watered = v.WetUntilHours > _nowGameHours, Ready = v.Stage == CropStage.Mature });
            }

            var fires = _fires.Select(f => new PlaytestFireSpotDto
            {
                Id = f.Id, X = f.X, Y = f.Y, Z = f.Z,
                Tier = f.State.Phase.ToString(), Heat = MathF.Round(f.State.Intensity01 * 100f, 0),
                Fuel = MathF.Round((float)Math.Max(0.0, f.State.BurnEndGameHour - _nowGameHours), 1),
                Lit = f.State.Phase == FirePhase.Igniting || f.State.Phase == FirePhase.Burning
            }).ToList();

            return new PlaytestBaseSnapshot
            {
                CatalogPieceCount = BuildCatalog.Count,
                PlacedPieces = new List<PlaytestPlacedPieceDto>(_placed),
                PowerNetworkCount = _grid.Networks.Count,
                PowerProducedWatts = (float)_grid.Networks.Sum(n => n.AvailableWatts),
                PowerDemandWatts = (float)_grid.Networks.Sum(n => n.DemandWatts),
                PowerOverload = _grid.AnyOverload,
                PowerNodes = nodes,
                FarmPlots = plots,
                Fires = fires,
                ActiveBurningTargets = _burnTable.Count
            };
        }

        private void RebuildPowerGrid()
        {
            var srcs = _sources.Select(s => new PowerSourceInput(s.Id, s.X, s.Z, s.Watts, s.Range, s.Running)).ToList();
            var lds = _loads.Select(l => new PowerLoadInput(l.Id, l.X, l.Z, l.Watts, l.ShedRank, l.SwitchedOn)).ToList();
            _grid = PowerNetworkBuilder.Build(srcs, Array.Empty<PowerPoleInput>(), lds, PowerTuning.Default);
        }
    }
}
