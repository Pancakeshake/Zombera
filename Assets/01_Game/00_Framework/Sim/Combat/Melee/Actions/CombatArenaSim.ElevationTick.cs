// CombatArenaSim.ElevationTick.cs — Prone marksman firing, rooftop downward fire/bow/grenades, and downward polearm sweeps.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private void EvaluateElevationCombat()
        {
            var hasRoof = _platforms.Count > 0;
            var roof = hasRoof ? _platforms[0] : default;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || !f.IsElevationManaged) continue;

                if (f.ElevationY > 0.5f && hasRoof)
                {
                    TickRooftopDefender(f, in roof);
                }
                else
                {
                    TickProneMarksman(f);
                }
            }
        }

        private void TickProneMarksman(ArenaFighterState f)
        {
            f.Vel = SimVec3.Zero;
            var target = PickElevationTarget(f, preferGround: false, out var dist);
            if (target == null) return;

            var toTarget = target.Pos.XZ - f.Pos.XZ;
            f.YawDeg = SimMath.YawDegFromXZ(toTarget.x, toTarget.y);

            // Clean prone-to-standing transition if a zombie closes inside 2.8m.
            if (f.Stance == CombatStance.Prone && dist <= ElevationCombatRules.ProneStandUpTriggerDistM)
            {
                f.Stance = CombatStance.Standing;
                f.StandUpUntil = TimeSec + ElevationCombatRules.ProneStandUpDurationSec;
                f.ActiveClip = WeaponCombatCatalog.For(f.Weapon).IdleClip;
                return;
            }

            if (TimeSec < f.StandUpUntil) return;
            if (f.Phase == MeleePhase.Reloading || f.Phase == MeleePhase.Firing) return;

            var spec = WeaponCombatCatalog.For(f.Weapon);
            var muzzle = ElevationCombatRules.ComputeMuzzleWorld(f, false, default, out var clearance);
            f.MuzzleClearanceM = clearance;
            f.AimPitchRad = ElevationCombatRules.ComputeAimPitchRad(muzzle, target.Pos + new SimVec3(0f, 1.20f, 0f));
            f.ActiveClip = spec.AimClip;

            if (dist > spec.RangeM + 6.0f || TimeSec < f.NextDecisionTime) return;
            if (f.Ammo <= 0)
            {
                StartElevationReload(f, in spec);
                return;
            }

            FireElevationProjectile(f, in spec, target, muzzle, false, default);
        }

        private void TickRooftopDefender(ArenaFighterState f, in ArenaPlatform roof)
        {
            f.Vel = SimVec3.Zero;
            f.Pos = new SimVec3(f.Pos.x, f.ElevationY, f.Pos.z);

            if (f.Weapon == CombatWeaponKind.Polearm)
            {
                TickRooftopPolearm(f, in roof);
                return;
            }

            if (f.Phase == MeleePhase.Reloading || f.Phase == MeleePhase.Firing || f.Phase == MeleePhase.Throwing) return;

            // Rifle/Bow/Grenadier prioritize ground zombies below the parapet so Roof_Polearm handles ramp climbers.
            var target = PickElevationTarget(f, preferGround: true, out var dist);
            if (target == null) return;

            var toTarget = target.Pos.XZ - f.Pos.XZ;
            f.YawDeg = SimMath.YawDegFromXZ(toTarget.x, toTarget.y);
            var muzzle = ElevationCombatRules.ComputeMuzzleWorld(f, true, in roof, out var clearance);
            f.MuzzleClearanceM = clearance;
            var aimPt = ElevationCombatRules.ComputeAimTargetPoint(muzzle, target, fromElevated: true);
            f.AimPitchRad = ElevationCombatRules.ComputeAimPitchRad(muzzle, aimPt);
            RecordDownwardPitch(f.AimPitchRad);

            if (f.Weapon == CombatWeaponKind.Grenade)
            {
                TickRooftopGrenadier(f, target, muzzle, aimPt, in roof);
                return;
            }

            var spec = WeaponCombatCatalog.For(f.Weapon);
            f.ActiveClip = spec.AimClip;
            if (dist > spec.RangeM || TimeSec < f.NextDecisionTime) return;
            if (f.Ammo <= 0)
            {
                StartElevationReload(f, in spec);
                return;
            }

            FireElevationProjectile(f, in spec, target, muzzle, true, in roof);
        }

        private void TickRooftopGrenadier(
            ArenaFighterState f,
            ArenaFighterState target,
            SimVec3 muzzle,
            SimVec3 aimPt,
            in ArenaPlatform roof)
        {
            if (TimeSec < f.NextDecisionTime) return;

            if (f.GrenadesLeft > 0)
            {
                var gSpec = WeaponCombatCatalog.For(CombatWeaponKind.Grenade);
                ElevationCombatRules.SolveElevatedBallisticVelocity(
                    muzzle, aimPt, gSpec.ProjectileSpeed, isGrenade: true, out var vel, out var flightT);
                if (ElevationCombatRules.TestShotClipsParapet(muzzle, muzzle + vel.Normalized * 1.2f, in roof))
                {
                    _parapetClipShots++;
                    return;
                }

                f.GrenadesLeft--;
                f.SwingsStarted++;
                _projectiles.Add(new ArenaProjectile
                {
                    Id = _nextProjectileId++,
                    OwnerId = f.Id,
                    OwnerFaction = f.Faction,
                    WeaponKind = CombatWeaponKind.Grenade,
                    Pos = muzzle,
                    PrevPos = muzzle,
                    Vel = vel,
                    Damage = gSpec.Damage,
                    BlastRadius = gSpec.BlastRadius,
                    FuseTimer = flightT + 0.35f,
                    LifeRemaining = flightT + 0.85f,
                    IsGrenade = true,
                    FromRooftopDownward = true,
                    Alive = true
                });

                f.Phase = MeleePhase.Throwing;
                f.PhaseTimer = 0f;
                f.PhaseDuration = 0.65f;
                f.ActiveClip = "KI_Grenade_Throw";
                f.ClipDuration = 0.80f;
                f.ClipNormTime = 0f;
                f.NextDecisionTime = TimeSec + 2.1f;
                _events.Add(new CombatTraceEvent(
                    Tick, TimeSec, CombatEventKind.WindupStart, f.Id, target.Id,
                    BodyZone.None, SwingDirection.Overhead, 0f, muzzle, 0f, "KI_Grenade_Throw", 0f));
                _events.Add(new CombatTraceEvent(
                    Tick, TimeSec, CombatEventKind.ProjectileFired, f.Id, target.Id,
                    BodyZone.None, SwingDirection.Overhead, gSpec.Damage, muzzle, 0f, "KI_Grenade_Throw", 0.45f));
                return;
            }

            var pistol = WeaponCombatCatalog.For(CombatWeaponKind.Pistol);
            FireElevationProjectile(f, in pistol, target, muzzle, true, in roof);
        }

        private void TickRooftopPolearm(ArenaFighterState f, in ArenaPlatform roof)
        {
            var climber = PickRampClimberTarget(f, out var diagDist);
            if (climber == null)
            {
                f.HasPrevBlade = false;
                f.ActiveClip = "KI_Pole_Idle";
                return;
            }

            var toClimber = climber.Pos.XZ - f.Pos.XZ;
            f.YawDeg = SimMath.YawDegFromXZ(toClimber.x, toClimber.y);
            var targetCenter = climber.Pos + new SimVec3(0f, 1.22f, 0f);
            f.MuzzleClearanceM = (f.ElevationY + 1.28f) - roof.ParapetTopY;

            if (f.Phase == MeleePhase.Ready && diagDist <= ElevationCombatRules.RooftopPolearmReachM && TimeSec >= f.NextDecisionTime)
            {
                MeleeActionRules.StartAttack(f, "KI_Pole_Attack_1", SwingDirection.Thrust, false, false, _traces, TimeSec, Tick, _events);
                f.NextDecisionTime = TimeSec + 0.68f;
            }

            if (f.Phase != MeleePhase.Release)
            {
                f.HasPrevBlade = false;
                f.AimPitchRad = ElevationCombatRules.ComputeAimPitchRad(
                    new SimVec3(f.Pos.x, f.ElevationY + 1.28f, roof.ParapetEdgeZ + 0.14f), targetCenter);
                return;
            }

            var releaseFrac = f.PhaseDuration > 1e-4f ? SimMath.Clamp01(f.PhaseTimer / f.PhaseDuration) : 0.5f;
            ElevationCombatRules.ComputeDownwardPolearmSegment(f, in roof, targetCenter, releaseFrac, out var baseW, out var tipW, out var pitchRad);
            f.AimPitchRad = pitchRad;
            RecordDownwardPitch(pitchRad);
            f.LastBladeBase = baseW;
            f.LastBladeTip = tipW;
            if (ElevationCombatRules.TestShotClipsParapet(baseW, tipW, in roof))
            {
                _parapetClipShots++;
            }

            SweepRooftopPolearmTargets(f, baseW, tipW);
            f.PrevBladeBase = baseW;
            f.PrevBladeTip = tipW;
            f.HasPrevBlade = true;
        }

        private void SweepRooftopPolearmTargets(ArenaFighterState atk, SimVec3 baseW, SimVec3 tipW)
        {
            var spec = WeaponCombatCatalog.For(atk.Weapon);
            for (var i = 0; i < _fighters.Count; i++)
            {
                var def = _fighters[i];
                if (!def.IsAlive || def.Faction == atk.Faction || atk.HasHitTarget(def.Id)) continue;
                var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                    atk.PrevBladeBase, atk.PrevBladeTip, baseW, tipW, atk.HasPrevBlade,
                    def.Pos, def.IsDown, def.YawDeg, def.DownProgress01);
                if (!contact.Hit && !contact.Graze) continue;

                atk.RecordHitTarget(def.Id);
                var dmg = spec.Damage * 1.35f * BodyZoneContact.ZoneDamageMultiplier(contact.Zone);
                def.Hp = SimMath.Max(0f, def.Hp - dmg);
                def.DamageTaken += dmg;
                def.LastHitReceivedTick = Tick;
                atk.HitsLanded++;
                atk.DamageDealt += dmg;
                _rooftopDownwardHits++;

                _events.Add(new CombatTraceEvent(
                    Tick, TimeSec, CombatEventKind.TraceHit, atk.Id, def.Id,
                    contact.Zone, SwingDirection.Thrust, dmg, contact.ContactPoint,
                    SimMath.Max(0f, contact.DistanceToSurfaceM), "KI_Pole_Attack_1", atk.ClipNormTime));

                if (def.Hp <= 0f) MeleeActionRules.MarkDead(def, atk, TimeSec, Tick, _events);
                else MeleeActionRules.ApplyStaggerOrKnockdown(def, MeleePhase.StaggerHeavy, 0.55f, new SimVec2(0f, 2.4f), contact.Zone, TimeSec, Tick, _events, atk.Id);
            }
        }

        private void FireElevationProjectile(
            ArenaFighterState f,
            in WeaponCombatSpec spec,
            ArenaFighterState target,
            SimVec3 muzzle,
            bool fromRooftop,
            in ArenaPlatform roof)
        {
            var aimPt = ElevationCombatRules.ComputeAimTargetPoint(muzzle, target, fromRooftop);
            var isBow = spec.Kind == CombatWeaponKind.Bow;
            SimVec3 vel;

            if (fromRooftop && isBow)
            {
                ElevationCombatRules.SolveElevatedBallisticVelocity(muzzle, aimPt, spec.ProjectileSpeed, false, out vel, out _);
            }
            else
            {
                var dir = (aimPt - muzzle).Normalized;
                var spread = ElevationCombatRules.ComputeDispersionRad(f.Stance, f.SkillLevel);
                dir = (dir + new SimVec3(_rng.Range(-spread, spread), _rng.Range(-spread * 0.4f, spread * 0.4f), _rng.Range(-spread, spread))).Normalized;
                vel = dir * spec.ProjectileSpeed;
            }

            if (f.Stance == CombatStance.Prone && ElevationCombatRules.TestShotClipsGround(muzzle, aimPt, f.ElevationY))
            {
                _groundClipShots++;
                return;
            }

            if (fromRooftop && ElevationCombatRules.TestShotClipsParapet(muzzle, muzzle + vel.Normalized * 2.0f, in roof))
            {
                _parapetClipShots++;
                return;
            }

            if (f.Ammo > 0) f.Ammo--;
            f.SwingsStarted++;
            _projectiles.Add(new ArenaProjectile
            {
                Id = _nextProjectileId++,
                OwnerId = f.Id,
                OwnerFaction = f.Faction,
                WeaponKind = spec.Kind,
                Pos = muzzle,
                PrevPos = muzzle,
                Vel = vel,
                Damage = spec.Damage * (f.Stance == CombatStance.Prone ? 1.15f : 1.0f),
                BlastRadius = 0f,
                FuseTimer = 0f,
                LifeRemaining = 1.8f,
                IsGrenade = false,
                ApplyGravity = isBow,
                FromProneMarksman = f.Stance == CombatStance.Prone,
                FromRooftopDownward = fromRooftop,
                Alive = true
            });

            f.Phase = MeleePhase.Firing;
            f.PhaseTimer = 0f;
            f.PhaseDuration = SimMath.Min(0.20f, spec.FireIntervalSec * 0.55f);
            f.ActiveClip = spec.AttackClips[0];
            f.ClipDuration = f.PhaseDuration;
            f.ClipNormTime = 0f;
            f.NextDecisionTime = TimeSec + spec.FireIntervalSec * ElevationCombatRules.ComputeFireIntervalScale(f.Stance);

            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.WindupStart, f.Id, target.Id,
                BodyZone.None, SwingDirection.Thrust, 0f, muzzle, 0f, f.ActiveClip, 0f));
            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.ProjectileFired, f.Id, target.Id,
                BodyZone.None, SwingDirection.Thrust, spec.Damage, muzzle, 0f, f.ActiveClip, 0.25f));
        }

        private static void StartElevationReload(ArenaFighterState f, in WeaponCombatSpec spec)
        {
            f.Phase = MeleePhase.Reloading;
            f.PhaseTimer = 0f;
            f.PhaseDuration = spec.ReloadSec;
            f.ActiveClip = string.IsNullOrEmpty(spec.ReloadClip) ? spec.IdleClip : spec.ReloadClip;
            f.ClipDuration = spec.ReloadSec;
            f.ClipNormTime = 0f;
        }

        private ArenaFighterState PickElevationTarget(ArenaFighterState self, bool preferGround, out float bestDist)
        {
            ArenaFighterState best = null;
            var bestScore = float.MaxValue;
            bestDist = float.MaxValue;
            for (var i = 0; i < _fighters.Count; i++)
            {
                var other = _fighters[i];
                if (!other.IsAlive || other.Faction == self.Faction) continue;
                var d = SimVec3.DistanceXZ(self.Pos, other.Pos);
                var score = d + (preferGround && other.ElevationY > 0.4f ? 14f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDist = d;
                    best = other;
                }
            }
            return best;
        }

        private ArenaFighterState PickRampClimberTarget(ArenaFighterState self, out float bestDiagDist)
        {
            ArenaFighterState best = null;
            bestDiagDist = float.MaxValue;
            var pivot = new SimVec3(self.Pos.x, self.ElevationY + 1.28f, self.Pos.z + 0.35f);
            for (var i = 0; i < _fighters.Count; i++)
            {
                var other = _fighters[i];
                if (!other.IsAlive || other.Faction == self.Faction) continue;
                var d = ((other.Pos + new SimVec3(0f, 1.2f, 0f)) - pivot).Magnitude;
                if (d < bestDiagDist)
                {
                    bestDiagDist = d;
                    best = other;
                }
            }
            return best;
        }

        private void RecordDownwardPitch(float pitchRad)
        {
            var deg = pitchRad * SimMath.Rad2Deg;
            if (deg < _steepestDownwardPitchDeg) _steepestDownwardPitchDeg = deg;
        }
    }
}
