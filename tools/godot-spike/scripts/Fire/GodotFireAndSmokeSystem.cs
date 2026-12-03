// GodotFireAndSmokeSystem.cs — Milestone G33: 3D Fire, Smoke Plumes, Wind/Weather Burn
// Propagation, Molotov Projectile, Extinguisher Suppression, Actor Burn DoT & G24 Building
// Fire Damage — wired directly to Tier-1 Zombera.Fire (FireRules, FireHazardSet, BurnTable).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Fire;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Fire
{
    public sealed partial class GodotFireAndSmokeSystem
    {
        public const int MaxActiveCells = 192;
        private const int MaxMolotovs = 6;
        private const float StormDampenMultiplier = 3.5f;
        private const float MolotovGravity = -14.5f;
        private const float BuildingDamageTickInterval = 0.50f;
        private const float BaseSpreadIntervalSec = 1.85f;

        private readonly struct SpreadCandidate
        {
            public readonly float X, Y, Z, Fuel01;
            public readonly Vector3 Source;
            public readonly FireSurfaceType Surface;
            public SpreadCandidate(Vector3 source, float x, float y, float z, FireSurfaceType surface, float fuel01)
            { Source = source; X = x; Y = y; Z = z; Surface = surface; Fuel01 = fuel01; }
        }

        private static readonly (int Dx, int Dz)[] NeighborOffsets =
            { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

        private readonly Dictionary<long, FireCell> _cellsByKey = new(MaxActiveCells);
        private readonly List<FireCell> _activeCells = new(MaxActiveCells);
        private readonly Stack<FireCell> _cellPool = new(MaxActiveCells);
        private readonly List<SpreadCandidate> _spreadQueue = new(16);
        private readonly CharDecalRecord[] _charRing = new CharDecalRecord[GodotFireVfxPool.MaxCharDecals];
        private readonly ActiveMolotov[] _molotovs = new ActiveMolotov[MaxMolotovs];

        private readonly FireHazardSet _hazardSet = new(256);
        private readonly BurnTable _burnTable = new(128);
        private readonly BurnDamage[] _burnScratch = new BurnDamage[128];
        private readonly FireSpreadTuning _spreadTuning = FireSpreadTuning.Default;
        private readonly GodotFireVfxPool _vfxPool = new();
        private readonly Func<float, float, float> _contactGround;

        private ZomberaMain _host;
        private GodotWalkableSurfaceSampler _walkable;
        private Vector2 _windDir = new Vector2(0.82f, 0.57f).Normalized();
        private SuppressionStreamState _suppression;

        private double _simHours = 10.5;
        private float _clockSec;
        private int _nextHazardId, _nextMolotovId, _charWriteCursor, _charCount;
        private int _totalIgnited, _totalSpreadIgnitions, _totalBuildingFireHits, _totalActorBurnTicks, _totalExtinguished, _totalRainDoused;

        public int ActiveFireCount => _activeCells.Count;
        public int CharDecalCount => _charCount;
        public int TotalIgnited => _totalIgnited;
        public int TotalSpreadIgnitions => _totalSpreadIgnitions;
        public int TotalBuildingFireHits => _totalBuildingFireHits;
        public int TotalActorBurnTicks => _totalActorBurnTicks;
        public int TotalExtinguished => _totalExtinguished;
        public int TotalRainDoused => _totalRainDoused;
        public FireHazardSet HazardSet => _hazardSet;
        public BurnTable ActiveBurns => _burnTable;
        public GodotFireVfxPool VfxPool => _vfxPool;

        public GodotFireAndSmokeSystem()
        {
            _contactGround = SampleGroundY;
            for (var i = 0; i < MaxMolotovs; i++) _molotovs[i] = new ActiveMolotov();
            for (var i = 0; i < MaxActiveCells; i++) _cellPool.Push(new FireCell());
        }

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _walkable = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            _vfxPool.Initialize(host);
            if (host?.ShadersVfx != null) _vfxPool.BindShaderVfxSuite(host.ShadersVfx);
        }

        public void Update(float dt, GameSimFrame frame, WeatherPreset weather, Vector2 cameraXZ)
        {
            if (dt <= 0f) return;
            if (!_vfxPool.VefectsFlipbookBound && _host?.ShadersVfx != null) _vfxPool.BindShaderVfxSuite(_host.ShadersVfx);
            var stepDt = Math.Min(dt, 0.35f);
            _clockSec += stepDt;
            var gameHoursDelta = stepDt / 300.0;
            _simHours = frame != null ? Math.Max(_simHours + gameHoursDelta, frame.SimHours) : _simHours + gameHoursDelta;

            var rain01 = weather == WeatherPreset.Storm ? 1.0f : (weather == WeatherPreset.Overcast ? 0.18f : 0f);
            var windStrength = (weather == WeatherPreset.Storm ? 1.65f : (weather == WeatherPreset.Overcast ? 1.15f : 0.90f))
                * (0.88f + 0.18f * MathF.Sin(_clockSec * 0.45f));
            var gustRad = 0.14f * MathF.Sin(_clockSec * 0.31f);
            var cGust = MathF.Cos(gustRad); var sGust = MathF.Sin(gustRad);
            var liveWind = new Vector2(_windDir.X * cGust - _windDir.Y * sGust, _windDir.X * sGust + _windDir.Y * cGust);

            TickMolotovs(stepDt);
            TickSuppression(stepDt);
            TickFireCells(stepDt, gameHoursDelta, weather);
            TickCharSmolder(stepDt, rain01);
            TickActorBurns(frame, stepDt);
            _vfxPool.Sync(_clockSec, _activeCells, _charRing, _charCount, _molotovs, in _suppression, liveWind, cameraXZ, rain01, windStrength);
        }

        public FireCell IgniteCell(Vector3 worldPos, float fuel01 = 0.85f, FireSurfaceType? surfaceOverride = null, bool isSpread = false)
        {
            var gx = FireSurfaceRules.WorldToGrid(worldPos.X);
            var gz = FireSurfaceRules.WorldToGrid(worldPos.Z);
            var key = FireSurfaceRules.PackCellKey(gx, gz);
            var cx = FireSurfaceRules.GridToWorldCenter(gx);
            var cz = FireSurfaceRules.GridToWorldCenter(gz);

            if (_cellsByKey.TryGetValue(key, out var existing))
            {
                if (!isSpread) existing.SpreadVisualStart = float.NegativeInfinity;
                existing.Fuel01 = Math.Clamp(Math.Max(existing.Fuel01, fuel01), 0.1f, 1f);
                existing.Heat01 = Math.Clamp(existing.Heat01 + 0.35f, 0f, 1f);
                FireRules.Ignite(ref existing.State, existing.Tuning, _simHours, existing.Fuel01);
                return existing;
            }

            if (_activeCells.Count >= MaxActiveCells) EvictOldestOrDyingCell();

            var surface = surfaceOverride ?? DetectSurface(cx, cz);
            var tuning = FireSurfaceRules.GetTuning(surface);
            var cy = SampleGroundY(cx, cz);
            var cell = RentCell();
            cell.CellKey = key; cell.Gx = gx; cell.Gz = gz; cell.WorldX = cx; cell.WorldY = cy; cell.WorldZ = cz;
            cell.Surface = surface; cell.State = default; cell.Tuning = tuning;
            cell.Fuel01 = Math.Clamp(Math.Max(fuel01, FireSurfaceRules.GetInitialFuel(surface)), 0.15f, 1f);
            cell.Heat01 = 0.45f; cell.SpreadTimer = 0f; cell.BuildingDamageAccum = 0f; cell.SuppressAccum = 0f;
            cell.SeedPhase = MathF.Abs((gx * 73856093 ^ gz * 19349663) % 628) * 0.01f;
            cell.HazardId = ++_nextHazardId; cell.CharRecorded = false; cell.IsSpreadChild = isSpread;
            cell.SpreadVisualStart = float.NegativeInfinity;
            FireRules.Ignite(ref cell.State, tuning, _simHours, cell.Fuel01);

            _cellsByKey[key] = cell;
            _activeCells.Add(cell);
            _hazardSet.Set(cell.HazardId, cx, cz, tuning.ZoneRadius > 0f ? tuning.ZoneRadius : 2.2f);
            _totalIgnited++;
            if (isSpread) _totalSpreadIgnitions++;
            return cell;
        }

        public int IgniteRadius(Vector3 center, float radiusMeters, float fuel01 = 0.90f, FireSurfaceType? surfaceOverride = null)
        {
            var r = Math.Clamp(radiusMeters, 1.0f, 10.0f);
            var rSq = r * r;
            var minGx = FireSurfaceRules.WorldToGrid(center.X - r);
            var maxGx = FireSurfaceRules.WorldToGrid(center.X + r);
            var minGz = FireSurfaceRules.WorldToGrid(center.Z - r);
            var maxGz = FireSurfaceRules.WorldToGrid(center.Z + r);

            var lit = 0;
            for (var gz = minGz; gz <= maxGz; gz++)
                for (var gx = minGx; gx <= maxGx; gx++)
                {
                    var wx = FireSurfaceRules.GridToWorldCenter(gx);
                    var wz = FireSurfaceRules.GridToWorldCenter(gz);
                    var dx = wx - center.X; var dz = wz - center.Z;
                    if (dx * dx + dz * dz > rSq) continue;
                    IgniteCell(new Vector3(wx, center.Y, wz), fuel01, surfaceOverride, isSpread: false);
                    lit++;
                }

            RecordCharDecal(center.X, SampleGroundY(center.X, center.Z), center.Z, Math.Clamp(r * 0.55f, 1.0f, 2.6f), 0.78f, FireSurfaceType.Wood, 0.72f, 3.6f);
            return lit;
        }

        public int ThrowMolotov(Vector3 origin, Vector3 target, float impactRadius = 4.0f)
        {
            ActiveMolotov slot = null;
            for (var i = 0; i < MaxMolotovs; i++)
                if (!_molotovs[i].Active) { slot = _molotovs[i]; break; }
            slot ??= _molotovs[0];

            var dist = origin.DistanceTo(target);
            var dur = Math.Clamp(dist / 15.0f, 0.35f, 1.35f);
            var disp = target - origin;
            var vx = disp.X / dur;
            var vz = disp.Z / dur;
            var vy = (disp.Y - 0.5f * MolotovGravity * dur * dur) / dur;

            slot.Id = ++_nextMolotovId;
            slot.Origin = origin;
            slot.Target = target;
            slot.Position = origin;
            slot.Velocity = new Vector3(vx, vy, vz);
            slot.FlightTime = 0f;
            slot.TotalDuration = dur;
            slot.ImpactRadius = Math.Clamp(impactRadius, 2.0f, 6.0f);
            slot.Active = true;
            return slot.Id;
        }

        public int SprayExtinguisher(Vector3 origin, Vector3 forward, float rangeMeters = 6.0f, float coneHalfAngleDeg = 34f, float dt = 0.25f)
        {
            var dir = forward.LengthSquared() > 1e-4f ? forward.Normalized() : Vector3.Forward;
            var coneCos = MathF.Cos(Mathf.DegToRad(Math.Clamp(coneHalfAngleDeg, 10f, 70f)));
            _suppression = new SuppressionStreamState
            {
                Origin = origin, Forward = dir, RangeMeters = Math.Clamp(rangeMeters, 2f, 12f),
                ConeCos = coneCos, RemainingSec = Math.Max(0.28f, dt), Active = true
            };
            return ApplySuppressionCone(origin, dir, _suppression.RangeMeters, coneCos, dt);
        }

        public void ClearAll()
        {
            for (var i = 0; i < _activeCells.Count; i++)
            {
                _hazardSet.Remove(_activeCells[i].HazardId);
                ReturnCell(_activeCells[i]);
            }
            _activeCells.Clear();
            _cellsByKey.Clear();
            _spreadQueue.Clear();
            _burnTable.Clear();
            for (var i = 0; i < MaxMolotovs; i++) _molotovs[i].Active = false;
            _suppression.Active = false;
            for (var i = 0; i < _charRing.Length; i++) _charRing[i].Active = false;
            _charWriteCursor = 0; _charCount = 0;
            _vfxPool.Clear();
        }

        public void Dispose()
        {
            ClearAll();
            _vfxPool.Dispose();
        }

        private void TickMolotovs(float dt)
        {
            for (var i = 0; i < MaxMolotovs; i++)
            {
                var m = _molotovs[i];
                if (!m.Active) continue;
                m.FlightTime += dt;
                m.Velocity = new Vector3(m.Velocity.X, m.Velocity.Y + MolotovGravity * dt, m.Velocity.Z);
                m.Position += m.Velocity * dt;
                var groundY = SampleGroundY(m.Position.X, m.Position.Z);
                if (m.FlightTime >= m.TotalDuration || m.Position.Y <= groundY + 0.1f)
                {
                    m.Active = false;
                    var impact = new Vector3(m.Target.X, groundY, m.Target.Z);
                    _vfxPool.NotifyMolotovImpact(impact, m.ImpactRadius);
                    IgniteRadius(impact, m.ImpactRadius, 0.92f);
                    var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
                    pt?.AudioBridge?.PlayCue("melee_hit");
                }
            }
        }

        private void TickSuppression(float dt)
        {
            if (!_suppression.Active) return;
            _suppression.RemainingSec -= dt;
            if (_suppression.RemainingSec <= 0f) { _suppression.Active = false; return; }
            ApplySuppressionCone(_suppression.Origin, _suppression.Forward, _suppression.RangeMeters, _suppression.ConeCos, dt);
        }

        private int ApplySuppressionCone(Vector3 origin, Vector3 dir, float rangeMeters, float coneCos, float dt)
        {
            var rSq = rangeMeters * rangeMeters;
            var suppressed = 0;
            for (var i = 0; i < _activeCells.Count; i++)
            {
                var c = _activeCells[i];
                if (!c.IsAlive) continue;
                var toCell = new Vector3(c.WorldX - origin.X, 0f, c.WorldZ - origin.Z);
                var dSq = toCell.LengthSquared();
                if (dSq > rSq || dSq < 1e-4f) continue;
                var horizDir = new Vector3(dir.X, 0f, dir.Z);
                if (horizDir.LengthSquared() > 1e-4f && toCell.Normalized().Dot(horizDir.Normalized()) < coneCos) continue;

                c.SuppressAccum += dt * 2.4f;
                c.Fuel01 = Math.Max(0f, c.Fuel01 - dt * 1.65f);
                c.Heat01 = Math.Max(0f, c.Heat01 - dt * 2.0f);
                if (c.SuppressAccum >= 0.45f || c.Fuel01 <= 0.10f)
                {
                    if (c.State.Phase != FirePhase.Dying && c.State.Phase != FirePhase.Out)
                    {
                        FireRules.Extinguish(ref c.State, FireOutReason.Extinguished);
                        _vfxPool.ContactEvents?.Deposit(c, dir, _contactGround);
                        _totalExtinguished++;
                        suppressed++;
                    }
                }
            }
            return suppressed;
        }

        private void TickFireCells(float dt, double gameHoursDelta, WeatherPreset weather)
        {
            var isStorm = weather == WeatherPreset.Storm;
            var rain01 = isStorm ? 1.0f : (weather == WeatherPreset.Overcast ? 0.15f : 0f);
            var tickInput = new FireTickInput(_simHours, dt, gameHoursDelta * (isStorm ? StormDampenMultiplier : 1.0), rain01);
            _spreadQueue.Clear();

            for (var i = _activeCells.Count - 1; i >= 0; i--)
            {
                var c = _activeCells[i];
                StepSingleCell(c, dt, in tickInput, isStorm);
                if (!c.CharRecorded && (c.EffectiveIntensity * c.VisibleGrowth(_clockSec) >= 0.50f || c.State.Phase == FirePhase.Dying || !c.IsAlive))
                {
                    c.CharRecorded = true;
                    var rad = c.Surface == FireSurfaceType.Structure ? 1.65f : (c.Surface == FireSurfaceType.Wood ? 1.45f : 1.25f);
                    RecordCharDecal(c.WorldX, c.WorldY, c.WorldZ, rad, 0.76f, c.Surface, isStorm ? 0.28f : 0.65f, isStorm ? 4.2f : 3.0f);
                }
                if (c.State.Phase == FirePhase.Burning && c.EffectiveIntensity > 0.30f)
                {
                    TickBuildingFireDamage(c, dt);
                    EvaluateSpreadFromCell(c, dt, rain01);
                }
                if (!c.IsAlive)
                {
                    if (c.State.OutReason == FireOutReason.Rain)
                    {
                        _totalRainDoused++;
                        RecordCharDecal(c.WorldX, c.WorldY, c.WorldZ, 1.35f, 0.74f, c.Surface, 0.18f, 4.4f);
                    }
                    _hazardSet.Remove(c.HazardId);
                    _cellsByKey.Remove(c.CellKey);
                    _activeCells.RemoveAt(i);
                    ReturnCell(c);
                }
            }

            for (var s = 0; s < _spreadQueue.Count; s++)
            {
                var n = _spreadQueue[s];
                int before = _totalSpreadIgnitions;
                var child = IgniteCell(new Vector3(n.X, n.Y, n.Z), n.Fuel01, n.Surface, isSpread: true);
                if (_totalSpreadIgnitions > before) _vfxPool.ContactEvents?.Spread(n.Source, child, _clockSec, _contactGround);
            }
        }

        private static void StepSingleCell(FireCell c, float dt, in FireTickInput input, bool isStorm)
        {
            var drainRate = 0.028f * (isStorm && !c.Tuning.Sheltered ? StormDampenMultiplier : 1.0f);
            c.Fuel01 = Math.Max(0f, c.Fuel01 - drainRate * dt);
            FireRules.Tick(ref c.State, c.Tuning, in input);
            if (isStorm && !c.Tuning.Sheltered && c.State.Phase != FirePhase.Dying && c.State.Phase != FirePhase.Out)
            {
                c.State.RainExposure01 = Math.Clamp(c.State.RainExposure01 + dt * 0.42f, 0f, 1f);
                if (c.State.RainExposure01 >= 1f && c.Tuning.RainCanDouse)
                    FireRules.Extinguish(ref c.State, FireOutReason.Rain);
            }
            if (c.Fuel01 <= 0.01f && c.State.Phase != FirePhase.Dying && c.State.Phase != FirePhase.Out)
                FireRules.Extinguish(ref c.State, FireOutReason.FuelSpent);
            c.Heat01 = c.EffectiveIntensity;
        }

        private void EvaluateSpreadFromCell(FireCell c, float dt, float rain01)
        {
            if (_activeCells.Count + _spreadQueue.Count >= MaxActiveCells) return;
            var wetFactor = 1f - rain01 * _spreadTuning.WetnessDamping;
            if (wetFactor <= 0.12f) return;

            c.SpreadTimer += dt * wetFactor * (0.6f + 0.6f * c.EffectiveIntensity);
            if (c.SpreadTimer < BaseSpreadIntervalSec) return;
            c.SpreadTimer = 0f;

            var bestScore = 0f;
            int bestGx = c.Gx, bestGz = c.Gz;
            var bestSurf = FireSurfaceType.Grass;

            for (var i = 0; i < NeighborOffsets.Length; i++)
            {
                var ngx = c.Gx + NeighborOffsets[i].Dx;
                var ngz = c.Gz + NeighborOffsets[i].Dz;
                if (_cellsByKey.ContainsKey(FireSurfaceRules.PackCellKey(ngx, ngz))) continue;

                var nx = FireSurfaceRules.GridToWorldCenter(ngx);
                var nz = FireSurfaceRules.GridToWorldCenter(ngz);
                var surf = DetectSurface(nx, nz);
                var dir = new Vector2(NeighborOffsets[i].Dx, NeighborOffsets[i].Dz).Normalized();
                var windBias = 1.0f + 0.65f * Math.Max(0f, dir.Dot(_windDir));
                var score = FireSurfaceRules.GetFlammability(surf) * windBias * wetFactor;
                if (score > bestScore) { bestScore = score; bestGx = ngx; bestGz = ngz; bestSurf = surf; }
            }

            if (bestScore >= 0.35f)
            {
                var wx = FireSurfaceRules.GridToWorldCenter(bestGx);
                var wz = FireSurfaceRules.GridToWorldCenter(bestGz);
                _spreadQueue.Add(new SpreadCandidate(new Vector3(c.WorldX, c.WorldY, c.WorldZ), wx, SampleGroundY(wx, wz), wz, bestSurf, Math.Max(0.45f, c.Fuel01 * 0.85f)));
            }
        }

        private void TickBuildingFireDamage(FireCell c, float dt)
        {
            if (_host?.DestructibleBuildings == null) return;
            c.BuildingDamageAccum += dt;
            if (c.BuildingDamageAccum < BuildingDamageTickInterval) return;
            c.BuildingDamageAccum = 0f;

            var dps = (c.Tuning.DamagePerSecond > 0f ? c.Tuning.DamagePerSecond : 10f) * c.EffectiveIntensity;
            var hit = _host.DestructibleBuildings.DamageBuildingAtPoint(
                new Vector3(c.WorldX, c.WorldY + 1.0f, c.WorldZ), dps * BuildingDamageTickInterval, BuildingDamageSource.Fire, blastRadius: 1.5f);
            if (hit.HasValue) _totalBuildingFireHits++;
        }

        private void TickActorBurns(GameSimFrame frame, float dt)
        {
            var zombies = frame?.Zombies;
            if (zombies != null && _hazardSet.Count > 0)
            {
                for (var i = 0; i < zombies.Count; i++)
                {
                    var z = zombies[i];
                    if (_hazardSet.IsInside(z.X, z.Z, out var hazardId))
                        _burnTable.Apply(z.Id, 4.5f, 10f, hazardId);
                }
            }
            if (_burnTable.Count > 0)
            {
                var written = _burnTable.Tick(dt, _burnScratch);
                _totalActorBurnTicks += written;
            }
        }

        private void TickCharSmolder(float dt, float rain01)
        {
            if (_charCount <= 0) return;
            var glowCool = dt * (0.24f + 0.58f * rain01);
            var smolderDecay = dt * (1.0f + 0.35f * rain01);
            for (var i = 0; i < _charCount; i++)
            {
                if (!_charRing[i].Active) continue;
                if (_charRing[i].CoreGlow01 > 0f) _charRing[i].CoreGlow01 = MathF.Max(0f, _charRing[i].CoreGlow01 - glowCool);
                if (_charRing[i].SmolderSec > 0f) _charRing[i].SmolderSec = MathF.Max(0f, _charRing[i].SmolderSec - smolderDecay);
            }
        }

        private void RecordCharDecal(
            float x, float y, float z, float radius, float alpha,
            FireSurfaceType surface = FireSurfaceType.Grass, float coreGlow = 0.55f, float smolderSec = 2.8f)
        {
            _charRing[_charWriteCursor] = new CharDecalRecord
            {
                X = x, Y = y, Z = z, Radius = radius,
                YawRad = (_charWriteCursor * 1.618f) % Mathf.Tau,
                Alpha01 = Math.Clamp(alpha, 0.25f, 0.88f),
                CoreGlow01 = Math.Clamp(coreGlow, 0f, 1f),
                SmolderSec = MathF.Max(0f, smolderSec),
                Surface = surface, Active = true
            };
            _charWriteCursor = (_charWriteCursor + 1) % _charRing.Length;
            if (_charCount < _charRing.Length) _charCount++;
        }

        private FireCell RentCell() => _cellPool.Count > 0 ? _cellPool.Pop() : new FireCell();
        private void ReturnCell(FireCell cell) { if (cell != null && _cellPool.Count < MaxActiveCells) _cellPool.Push(cell); }

        private void EvictOldestOrDyingCell()
        {
            if (_activeCells.Count == 0) return;
            var evictIdx = 0;
            for (var i = 0; i < _activeCells.Count; i++)
                if (_activeCells[i].State.Phase == FirePhase.Dying) { evictIdx = i; break; }
            var old = _activeCells[evictIdx];
            _hazardSet.Remove(old.HazardId);
            _cellsByKey.Remove(old.CellKey);
            _activeCells.RemoveAt(evictIdx);
            ReturnCell(old);
        }

        private FireSurfaceType DetectSurface(float x, float z)
        {
            var buildings = _host?.WorldScene?.Buildings;
            if (buildings != null)
            {
                for (var i = 0; i < buildings.Count; i++)
                {
                    var b = buildings[i];
                    var hw = b.Width * 0.5f + 2.5f; var hd = b.Depth * 0.5f + 2.5f;
                    if (MathF.Abs(b.X - x) <= hw && MathF.Abs(b.Z - z) <= hd) return FireSurfaceType.Structure;
                }
            }
            return ((FireSurfaceRules.WorldToGrid(x) + FireSurfaceRules.WorldToGrid(z)) & 1) == 0
                ? FireSurfaceType.Grass : FireSurfaceType.Wood;
        }

        private float SampleGroundY(float x, float z) =>
            _walkable != null
                ? _walkable.SampleGroundY(_host?.WorldScene?.Terrain, x, z)
                : (_host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f);
    }
}
