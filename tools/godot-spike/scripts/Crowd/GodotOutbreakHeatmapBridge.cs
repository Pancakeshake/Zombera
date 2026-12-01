// GodotOutbreakHeatmapBridge.cs — Live 50m regional outbreak cell heatmap & noise-driven
// mega-horde surge coordinator synced with Tier-1 LoadedWorldSimScene buildings/cities,
// GameSimFrame.TacticalCells, and GodotMegaHordeDriver.TriggerNoiseLure.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Crowd
{
    public sealed record OutbreakHeatCellDto(int Gx, int Gz, float X, float Z, float NormX, float NormZ, float Heat01, int EstimatedInfected);

    public sealed class OutbreakNoiseEventDto
    {
        public int Id { get; init; }
        public float X { get; init; }
        public float Z { get; init; }
        public float NormX { get; init; }
        public float NormZ { get; init; }
        public float Decibels { get; init; }
        public float RadiusMeters { get; init; }
        public string Label { get; init; } = "Noise";
        public float AgeSec { get; set; }
        public float MaxAgeSec { get; init; } = 18f;
    }

    public sealed record OutbreakHeatmapSnapshot(
        bool Ok, float CellSizeMeters, int GridDim, float OriginX, float OriginZ, float SectorSpanMeters,
        int ActiveCells, float PeakHeat, float PeakX, float PeakZ, int TotalEstimatedInfected,
        int SurgeCount, string LastSurgeLabel, List<OutbreakHeatCellDto> Cells, List<OutbreakNoiseEventDto> NoiseEvents);

    public sealed record OutbreakSelfTestResult(bool Ok, int Cells, float PeakHeat, bool MigratedToNoiseOk, bool CrowdPanicOk = true)
    {
        public string FormatSmokeLine() =>
            $"[Outbreak] SelfTest={(Ok ? "PASS" : "FAIL")} Cells={Cells} PeakHeat={PeakHeat.ToString("F2", CultureInfo.InvariantCulture)} MigratedToNoiseOk={MigratedToNoiseOk} CrowdPanicOk={CrowdPanicOk}";
    }

    public sealed class GodotOutbreakHeatmapBridge
    {
        public const int GridDim = 16, GridCells = GridDim * GridDim;
        public const float CellSizeMeters = 50.0f, SectorSpanMeters = GridDim * CellSizeMeters, SurgeHeatThreshold = 0.55f;
        private const float InvCellSize = 1.0f / CellSizeMeters;
        private const int MaxNoiseEvents = 8;

        private readonly float[] _heat = new float[GridCells], _nextHeat = new float[GridCells], _density = new float[GridCells];
        private readonly List<OutbreakNoiseEventDto> _noiseEvents = new(MaxNoiseEvents);
        private readonly GodotPedestrianCrowdPanicSystem _crowdPanic = new();

        private GodotMegaHordeDriver _megaHorde;
        private float _originX, _originZ, _centerX, _centerZ, _stepAccum;
        private int _nextNoiseId, _surgeCount;
        private string _lastSurgeLabel = "";

        public float CenterX => _centerX;
        public float CenterZ => _centerZ;
        public int SurgeCount => _surgeCount;
        public ReadOnlySpan<float> HeatCells => _heat;
        public IReadOnlyList<OutbreakNoiseEventDto> NoiseEvents => _noiseEvents;
        public GodotPedestrianCrowdPanicSystem CrowdPanic => _crowdPanic;

        public void Initialize(LoadedWorldSimScene scene, Vector2 cityCenter, GodotMegaHordeDriver megaHorde = null)
        {
            _megaHorde = megaHorde;
            _centerX = cityCenter.X; _centerZ = cityCenter.Y;
            _originX = _centerX - SectorSpanMeters * 0.5f;
            _originZ = _centerZ - SectorSpanMeters * 0.5f;
            Array.Clear(_heat, 0, GridCells);
            Array.Clear(_density, 0, GridCells);
            _noiseEvents.Clear();
            _crowdPanic.Reset();
            SeedFromWorldScene(scene);
        }

        public void Update(float dt, GameSimFrame frame)
        {
            if (frame?.TacticalCells != null) AbsorbTacticalCells(frame.TacticalCells, frame.Outbreak);
            for (var i = _noiseEvents.Count - 1; i >= 0; i--)
            {
                _noiseEvents[i].AgeSec += dt;
                if (_noiseEvents[i].AgeSec >= _noiseEvents[i].MaxAgeSec) _noiseEvents.RemoveAt(i);
            }
            _crowdPanic.Update(dt, frame?.Pedestrians, frame?.Zombies, _noiseEvents);
            _stepAccum += dt;
            if (_stepAccum >= 0.25f) { StepOutbreak(_stepAccum); _stepAccum = 0f; }
        }

        public OutbreakNoiseEventDto TriggerNoiseEvent(float worldX, float worldZ, float decibels, string label = "Noise Pulse", bool stepImmediately = false)
        {
            var db = Math.Clamp(decibels, 45f, 140f);
            var radius = Math.Clamp((db - 40f) * 4.2f, 90f, 360f);
            var nx = Math.Clamp((worldX - _originX) / SectorSpanMeters, 0f, 1f);
            var nz = Math.Clamp((worldZ - _originZ) / SectorSpanMeters, 0f, 1f);
            var ev = new OutbreakNoiseEventDto
            {
                Id = ++_nextNoiseId, X = MathF.Round(worldX, 2), Z = MathF.Round(worldZ, 2),
                NormX = MathF.Round(nx, 4), NormZ = MathF.Round(nz, 4), Decibels = MathF.Round(db, 1),
                RadiusMeters = MathF.Round(radius, 1), Label = string.IsNullOrWhiteSpace(label) ? "Noise Pulse" : label.Trim()
            };
            if (_noiseEvents.Count >= MaxNoiseEvents) _noiseEvents.RemoveAt(0);
            _noiseEvents.Add(ev);

            var cell = WorldToCellIndex(worldX, worldZ);
            _heat[cell] = Math.Clamp(_heat[cell] + Math.Clamp((db - 60f) / 140f, 0.08f, 0.35f), 0f, 1f);
            if (stepImmediately) for (var s = 0; s < 6; s++) StepOutbreak(0.35f);

            if (db >= 85f || _heat[cell] >= SurgeHeatThreshold)
            {
                _surgeCount++;
                _lastSurgeLabel = $"{ev.Label} ({db:F0} dB)";
                _megaHorde?.TriggerNoiseLure(worldX, worldZ);
            }
            return ev;
        }

        public void StepOutbreak(float dt)
        {
            var diffRate = Math.Clamp(dt * 0.14f, 0.01f, 0.18f);
            Array.Copy(_heat, _nextHeat, GridCells);
            for (var gz = 0; gz < GridDim; gz++)
                for (var gx = 0; gx < GridDim; gx++)
                {
                    var idx = gz * GridDim + gx; var cur = _heat[idx];
                    if (cur < 0.01f) continue;
                    var share = cur * diffRate * 0.25f;
                    if (gx > 0) { _nextHeat[idx - 1] += share; _nextHeat[idx] -= share * 0.45f; }
                    if (gx + 1 < GridDim) { _nextHeat[idx + 1] += share; _nextHeat[idx] -= share * 0.45f; }
                    if (gz > 0) { _nextHeat[idx - GridDim] += share; _nextHeat[idx] -= share * 0.45f; }
                    if (gz + 1 < GridDim) { _nextHeat[idx + GridDim] += share; _nextHeat[idx] -= share * 0.45f; }
                }
            for (var e = 0; e < _noiseEvents.Count; e++) MigrateHeatTowardNoise(_noiseEvents[e], dt);
            for (var i = 0; i < GridCells; i++) _heat[i] = Math.Clamp(_nextHeat[i], 0f, 1f);
        }

        public float[] ExportHeatGrid()
        {
            var copy = new float[GridCells];
            Array.Copy(_heat, copy, GridCells);
            return copy;
        }

        public void ImportHeatGrid(float[] heatCells, int surgeCount, string lastSurgeLabel)
        {
            Array.Clear(_heat, 0, GridCells);
            if (heatCells != null)
            {
                var n = Math.Min(GridCells, heatCells.Length);
                for (var i = 0; i < n; i++) _heat[i] = Math.Clamp(heatCells[i], 0f, 1f);
            }
            _surgeCount = Math.Max(0, surgeCount);
            _lastSurgeLabel = lastSurgeLabel ?? "";
            _noiseEvents.Clear();
        }

        public OutbreakHeatmapSnapshot GetHeatmapSnapshot()
        {
            var cells = new List<OutbreakHeatCellDto>(64);
            float peakHeat = 0f, peakX = _centerX, peakZ = _centerZ;
            var totalInfected = 0;
            for (var gz = 0; gz < GridDim; gz++)
                for (var gx = 0; gx < GridDim; gx++)
                {
                    var idx = gz * GridDim + gx; var h = _heat[idx];
                    if (h < 0.06f) continue;
                    var wx = _originX + (gx + 0.5f) * CellSizeMeters;
                    var wz = _originZ + (gz + 0.5f) * CellSizeMeters;
                    var est = Math.Max(1, (int)MathF.Round(h * (18f + _density[idx] * 42f)));
                    totalInfected += est;
                    if (h > peakHeat) { peakHeat = h; peakX = wx; peakZ = wz; }
                    cells.Add(new OutbreakHeatCellDto(
                        gx, gz, MathF.Round(wx, 1), MathF.Round(wz, 1),
                        MathF.Round((gx + 0.5f) / GridDim, 4), MathF.Round((gz + 0.5f) / GridDim, 4),
                        MathF.Round(h, 3), est));
                }
            return new OutbreakHeatmapSnapshot(
                true, CellSizeMeters, GridDim, MathF.Round(_originX, 1), MathF.Round(_originZ, 1), SectorSpanMeters,
                cells.Count, MathF.Round(peakHeat, 3), MathF.Round(peakX, 1), MathF.Round(peakZ, 1),
                totalInfected, _surgeCount, _lastSurgeLabel, cells, new List<OutbreakNoiseEventDto>(_noiseEvents));
        }

        public OutbreakSelfTestResult RunSelfTest(LoadedWorldSimScene scene)
        {
            var probe = new GodotOutbreakHeatmapBridge();
            probe.Initialize(scene, new Vector2(_centerX, _centerZ), null);
            float tx = _centerX + 120f, tz = _centerZ - 95f;
            var targetCell = probe.WorldToCellIndex(tx, tz);
            var before = probe._heat[targetCell];
            probe.TriggerNoiseEvent(tx, tz, 112f, "SmokeTest Siren", stepImmediately: true);
            for (var i = 0; i < 6; i++) probe.StepOutbreak(0.4f);
            var snap = probe.GetHeatmapSnapshot();
            var migrated = probe._heat[targetCell] > before + 0.08f && snap.SurgeCount > 0;
            var crowdPanicOk = probe._crowdPanic.RunSelfTest(new Vector2(_centerX, _centerZ));
            return new OutbreakSelfTestResult(snap.ActiveCells > 0 && snap.PeakHeat > 0.15f && migrated && crowdPanicOk, snap.ActiveCells, snap.PeakHeat, migrated, crowdPanicOk);
        }

        private void SeedFromWorldScene(LoadedWorldSimScene scene)
        {
            if (scene?.Buildings != null)
                for (var i = 0; i < scene.Buildings.Count; i++)
                {
                    var b = scene.Buildings[i];
                    if (b.X < _originX || b.X >= _originX + SectorSpanMeters || b.Z < _originZ || b.Z >= _originZ + SectorSpanMeters) continue;
                    var idx = WorldToCellIndex(b.X, b.Z);
                    _density[idx] = Math.Min(1f, _density[idx] + 0.08f);
                    _heat[idx] = Math.Min(0.72f, _heat[idx] + 0.055f);
                }

            if (scene?.Cities != null)
                for (var i = 0; i < scene.Cities.Count; i++)
                {
                    var s = scene.Cities[i].Settlement;
                    var idx = WorldToCellIndex(s.CenterX, s.CenterZ);
                    _heat[idx] = Math.Max(_heat[idx], 0.42f);
                    _density[idx] = Math.Max(_density[idx], 0.65f);
                }

            var cIdx = WorldToCellIndex(_centerX, _centerZ);
            _heat[cIdx] = Math.Max(_heat[cIdx], 0.48f);
            _density[cIdx] = Math.Max(_density[cIdx], 0.70f);
        }

        private void AbsorbTacticalCells(IReadOnlyList<GameSimTacticalCellDto> cells, float outbreakLevel)
        {
            var scale = 0.25f + Math.Clamp(outbreakLevel, 0f, 1f) * 0.75f;
            for (var i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (c.X < _originX || c.X >= _originX + SectorSpanMeters || c.Z < _originZ || c.Z >= _originZ + SectorSpanMeters) continue;
                var idx = WorldToCellIndex(c.X, c.Z);
                var target = Math.Clamp(c.Density * scale, 0f, 1f);
                if (target > _heat[idx]) _heat[idx] = Mathf.Lerp(_heat[idx], target, 0.15f);
            }
        }

        private void MigrateHeatTowardNoise(OutbreakNoiseEventDto ev, float dt)
        {
            var rSq = ev.RadiusMeters * ev.RadiusMeters;
            var pull = Math.Clamp((ev.Decibels / 110f) * dt * 0.32f, 0.02f, 0.35f);
            var targetGx = Math.Clamp((int)((ev.X - _originX) * InvCellSize), 0, GridDim - 1);
            var targetGz = Math.Clamp((int)((ev.Z - _originZ) * InvCellSize), 0, GridDim - 1);
            for (var gz = 0; gz < GridDim; gz++)
                for (var gx = 0; gx < GridDim; gx++)
                {
                    if (gx == targetGx && gz == targetGz) continue;
                    var idx = gz * GridDim + gx; var h = _heat[idx];
                    if (h < 0.03f) continue;
                    float dx = ev.X - (_originX + (gx + 0.5f) * CellSizeMeters), dz = ev.Z - (_originZ + (gz + 0.5f) * CellSizeMeters);
                    var d2 = dx * dx + dz * dz;
                    if (d2 > rSq || d2 < 1e-3f) continue;
                    var dist = MathF.Sqrt(d2);
                    var transfer = h * pull * (1f - dist / ev.RadiusMeters * 0.55f);
                    float ax = MathF.Abs(dx), az = MathF.Abs(dz), sum = ax + az;
                    _nextHeat[idx] -= transfer * 0.65f;
                    var wxStep = ax / sum;
                    var wzStep = az / sum;
                    if (wxStep > 0.01f) _nextHeat[gz * GridDim + Math.Clamp(gx + Math.Sign(dx), 0, GridDim - 1)] += transfer * wxStep;
                    if (wzStep > 0.01f) _nextHeat[Math.Clamp(gz + Math.Sign(dz), 0, GridDim - 1) * GridDim + gx] += transfer * wzStep;
                }
        }

        private int WorldToCellIndex(float x, float z) =>
            Math.Clamp((int)((z - _originZ) * InvCellSize), 0, GridDim - 1) * GridDim
            + Math.Clamp((int)((x - _originX) * InvCellSize), 0, GridDim - 1);
    }
}
