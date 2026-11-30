// CombatArenaSim.MountedTick.cs — Mounted carrier stepping, hull separation, couched lancing, window melee, and drive-by fire.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private void StepMountedCarriers()
        {
            for (var i = 0; i < _carriers.Count; i++)
            {
                MountedCombatRules.StepCarrierStadiumLoop(_carriers[i], FixedDt);
            }

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || f.MountKind == MountKind.None) continue;
                var c = FindCarrierById(f.MountId);
                if (c == null) continue;
                MountedCombatRules.SyncMountedFighterTransform(f, c);
            }

            PushDismountedOutOfCarrierHulls();
        }

        private void PushDismountedOutOfCarrierHulls()
        {
            for (var ci = 0; ci < _carriers.Count; ci++)
            {
                var c = _carriers[ci];
                var padW = c.HalfWidth + 0.36f;
                var padL = c.HalfLength + 0.36f;
                for (var fi = 0; fi < _fighters.Count; fi++)
                {
                    var f = _fighters[fi];
                    if (!f.IsAlive || f.MountKind != MountKind.None) continue;

                    var local = c.WorldToLocal(f.Pos);
                    if (SimMath.Abs(local.x) >= padW || SimMath.Abs(local.z) >= padL) continue;
                    var pushX = local.x >= 0f ? padW : -padW;
                    var pushed = c.LocalToWorld(pushX, 0f, local.z);
                    f.Pos = new SimVec3(pushed.x, 0f, pushed.z);
                    ClampToArenaAndWalls(f);
                }
            }
        }

        private void EvaluateMountedCombat()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || f.MountKind == MountKind.None) continue;
                var c = FindCarrierById(f.MountId);
                if (c == null) continue;

                switch (f.MountedAttackMode)
                {
                    case MountedAttackMode.CouchedLance:
                        TickCouchedLanceFighter(f, c);
                        break;
                    case MountedAttackMode.WindowLeanMelee:
                        TickWindowLeanMeleeFighter(f, c);
                        break;
                    case MountedAttackMode.PassengerBow:
                    case MountedAttackMode.PassengerFirearm:
                        TickPassengerRangedFighter(f, c);
                        break;
                    default:
                        f.YawDeg = c.HeadingRad * SimMath.Rad2Deg;
                        f.LeanOutRatio = 0f;
                        f.ActiveClip = "KI_Combat_Idle";
                        f.ClipNormTime = 0f;
                        break;
                }
            }
        }

        private void TickCouchedLanceFighter(ArenaFighterState f, MountedCarrierState c)
        {
            f.YawDeg = c.HeadingRad * SimMath.Rad2Deg;
            var isCarPassenger = f.MountKind == MountKind.CarPassengerRight || f.MountKind == MountKind.CarPassengerLeft;
            var canCouch = MountedCombatRules.CanCouchLance(f, TimeSec);

            var targetLean = (isCarPassenger && canCouch) ? 1.0f : 0.0f;
            f.LeanOutRatio = SimMath.Lerp(f.LeanOutRatio, targetLean, SimMath.Clamp01(FixedDt * 12f));
            MountedCombatRules.SyncMountedFighterTransform(f, c);

            if (!canCouch)
            {
                f.LanceCouched = false;
                f.HasPrevBlade = false;
                f.ActiveClip = "KI_Pole_Idle";
                return;
            }

            if (!f.LanceCouched)
            {
                f.LanceCouched = true;
                f.ClearHitTargets();
                f.SwingSerial++;
                f.SwingsStarted++;
                f.ActiveClip = "KI_Pole_Attack_1";
                f.ClipNormTime = 0.25f;
                _events.Add(new CombatTraceEvent(
                    Tick, TimeSec, CombatEventKind.WindupStart, f.Id, -1,
                    BodyZone.None, SwingDirection.Thrust, 0f, f.Pos, 0f, f.ActiveClip, f.ClipNormTime));
            }

            MountedCombatRules.ComputeCouchedLanceSegment(f, c, out var baseW, out var tipW);
            f.LastBladeBase = baseW;
            f.LastBladeTip = tipW;
            if (MountedCombatRules.TestSegmentIntersectsCarrierCabin(baseW, tipW, c))
            {
                _cabinSelfClipHits++;
            }

            SweepMountedMeleeTargets(f, c, baseW, tipW, isCouchedLance: true);
            f.PrevBladeBase = baseW;
            f.PrevBladeTip = tipW;
            f.HasPrevBlade = f.LanceCouched;
        }

        private void TickWindowLeanMeleeFighter(ArenaFighterState f, MountedCarrierState c)
        {
            var side = MountedCombatRules.GetPassengerSideSign(f.MountKind);
            var sideWorld = c.RightXZ * side;
            f.YawDeg = SimMath.YawDegFromXZ(sideWorld.x, sideWorld.y);

            if (f.Phase == MeleePhase.Ready && HasTargetInWindowSlashLead(f, c))
            {
                var spec = WeaponCombatCatalog.For(f.Weapon);
                MeleeActionRules.StartAttack(f, spec.AttackClips[0], SwingDirection.Right, false, false, _traces, TimeSec, Tick, _events);
            }

            var wantsLean = f.Phase == MeleePhase.Windup || f.Phase == MeleePhase.Release;
            var rampRate = wantsLean ? 7.5f : 5.5f;
            f.LeanOutRatio = SimMath.Clamp01(f.LeanOutRatio + (wantsLean ? rampRate : -rampRate) * FixedDt);
            if (f.Phase == MeleePhase.Release) f.LeanOutRatio = 1.0f;
            MountedCombatRules.SyncMountedFighterTransform(f, c);

            if (f.Phase != MeleePhase.Release)
            {
                if (f.Phase == MeleePhase.Ready)
                {
                    f.ActiveClip = WeaponCombatCatalog.For(f.Weapon).IdleClip;
                }
                f.HasPrevBlade = false;
                return;
            }

            var releaseFrac = f.PhaseDuration > 1e-4f ? SimMath.Clamp01(f.PhaseTimer / f.PhaseDuration) : 0.5f;
            MountedCombatRules.ComputeWindowLeanBladeSegment(f, c, releaseFrac, out var baseW, out var tipW);
            f.LastBladeBase = baseW;
            f.LastBladeTip = tipW;
            if (MountedCombatRules.TestSegmentIntersectsCarrierCabin(baseW, tipW, c))
            {
                _cabinSelfClipHits++;
            }

            SweepMountedMeleeTargets(f, c, baseW, tipW, isCouchedLance: false);
            f.PrevBladeBase = baseW;
            f.PrevBladeTip = tipW;
            f.HasPrevBlade = true;
        }

        private bool HasTargetInWindowSlashLead(ArenaFighterState f, MountedCarrierState c)
        {
            var side = MountedCombatRules.GetPassengerSideSign(f.MountKind);
            for (var i = 0; i < _fighters.Count; i++)
            {
                var other = _fighters[i];
                if (!other.IsAlive || other.Faction == f.Faction) continue;
                var local = c.WorldToLocal(other.Pos);
                var lat = local.x * side;
                if (lat >= c.HalfWidth + 0.15f && lat <= c.HalfWidth + 1.95f &&
                    local.z >= f.SeatLocalZ - 0.35f && local.z <= f.SeatLocalZ + 3.60f)
                {
                    return true;
                }
            }
            return false;
        }

        private void SweepMountedMeleeTargets(
            ArenaFighterState atk,
            MountedCarrierState c,
            SimVec3 baseW,
            SimVec3 tipW,
            bool isCouchedLance)
        {
            var spec = WeaponCombatCatalog.For(atk.Weapon);
            for (var i = 0; i < _fighters.Count; i++)
            {
                var def = _fighters[i];
                if (!def.IsAlive || def.Id == atk.Id || def.Faction == atk.Faction || atk.HasHitTarget(def.Id)) continue;
                if (SimVec3.DistanceXZ(atk.Pos, def.Pos) > 4.2f) continue;

                var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                    atk.PrevBladeBase, atk.PrevBladeTip, baseW, tipW, atk.HasPrevBlade,
                    def.Pos, def.IsDown, def.YawDeg, def.DownProgress01);
                if (!contact.Hit && !contact.Graze) continue;

                ApplyMountedMeleeImpact(atk, def, c, in spec, in contact, isCouchedLance);
                if (isCouchedLance)
                {
                    atk.LanceCouched = false;
                    atk.LanceCooldownUntil = TimeSec + 0.32f;
                    atk.HasPrevBlade = false;
                    return;
                }
            }
        }

        private void ApplyMountedMeleeImpact(
            ArenaFighterState atk,
            ArenaFighterState def,
            MountedCarrierState c,
            in WeaponCombatSpec spec,
            in BodyZoneContactResult contact,
            bool isCouchedLance)
        {
            atk.RecordHitTarget(def.Id);
            var relVel = atk.Vel - def.Vel;
            var closingSpeed = SimMath.Max(c.SpeedMps, new SimVec2(relVel.x, relVel.z).Magnitude);
            if (closingSpeed > _peakMountedImpactSpeedMps) _peakMountedImpactSpeedMps = closingSpeed;

            var dmg = isCouchedLance
                ? MountedCombatRules.ComputeCouchedLanceDamage(spec.Damage, closingSpeed)
                : spec.Damage * MountedCombatRules.ComputeWindowMeleeSpeedMultiplier(c.SpeedMps);
            dmg *= BodyZoneContact.ZoneDamageMultiplier(contact.Zone);

            def.Hp = SimMath.Max(0f, def.Hp - dmg);
            def.DamageTaken += dmg;
            def.LastHitReceivedTick = Tick;
            atk.HitsLanded++;
            atk.DamageDealt += dmg;

            if (isCouchedLance) _couchedLanceHits++;
            else _windowMeleeHits++;

            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.TraceHit, atk.Id, def.Id,
                contact.Zone, isCouchedLance ? SwingDirection.Thrust : SwingDirection.Right,
                dmg, contact.ContactPoint, SimMath.Max(0f, contact.DistanceToSurfaceM),
                atk.ActiveClip ?? "KI_Pole_Attack_1", atk.ClipNormTime));

            if (def.Hp <= 0f)
            {
                MeleeActionRules.MarkDead(def, atk, TimeSec, Tick, _events);
                return;
            }

            var pushDir = (c.ForwardXZ * 0.72f + c.RightXZ * 0.68f).Normalized;
            var knockPhase = isCouchedLance ? MeleePhase.Down : MeleePhase.StaggerHeavy;
            var knockDur = isCouchedLance ? 1.25f : 0.58f;
            var knockImpulse = isCouchedLance ? (4.0f + closingSpeed * 0.25f) : 2.8f;
            MeleeActionRules.ApplyStaggerOrKnockdown(def, knockPhase, knockDur, pushDir * knockImpulse, contact.Zone, TimeSec, Tick, _events, atk.Id);
        }

        private void TickPassengerRangedFighter(ArenaFighterState f, MountedCarrierState c)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            var target = PickPassengerArcTarget(f, c, spec.RangeM);
            var wantsLean = target != null && f.Phase != MeleePhase.Reloading;
            f.LeanOutRatio = SimMath.Clamp01(f.LeanOutRatio + (wantsLean ? 6.0f : -5.0f) * FixedDt);
            MountedCombatRules.SyncMountedFighterTransform(f, c);

            if (f.Phase == MeleePhase.Reloading || f.Phase == MeleePhase.Firing) return;
            if (target == null)
            {
                var sideDir = c.RightXZ * MountedCombatRules.GetPassengerSideSign(f.MountKind);
                f.YawDeg = SimMath.YawDegFromXZ(sideDir.x, sideDir.y);
                f.ActiveClip = spec.IdleClip;
                return;
            }

            var toTarget = target.Pos.XZ - f.Pos.XZ;
            f.YawDeg = SimMath.YawDegFromXZ(toTarget.x, toTarget.y);
            f.ActiveClip = spec.AimClip;
            if (TimeSec < f.NextDecisionTime || f.LeanOutRatio < 0.55f) return;

            if (f.Ammo <= 0)
            {
                f.Phase = MeleePhase.Reloading;
                f.PhaseTimer = 0f;
                f.PhaseDuration = spec.ReloadSec;
                f.ActiveClip = spec.ReloadClip;
                return;
            }

            FireDriveByProjectile(f, c, in spec, target);
        }

        private ArenaFighterState PickPassengerArcTarget(ArenaFighterState f, MountedCarrierState c, float maxRange)
        {
            ArenaFighterState best = null;
            var bestDist = float.MaxValue;
            for (var i = 0; i < _fighters.Count; i++)
            {
                var other = _fighters[i];
                if (!other.IsAlive || other.Faction == f.Faction) continue;
                if (!MountedCombatRules.IsTargetInPassengerFiringArc(f, c, other.Pos)) continue;
                var d = SimVec3.DistanceXZ(f.Pos, other.Pos);
                if (d < 1.5f || d > maxRange || d >= bestDist) continue;
                bestDist = d;
                best = other;
            }
            return best;
        }

        private void FireDriveByProjectile(ArenaFighterState f, MountedCarrierState c, in WeaponCombatSpec spec, ArenaFighterState target)
        {
            var muzzle = MountedCombatRules.ComputePassengerMuzzleWorld(f, c);
            var targetAim = target.Pos + new SimVec3(0f, 1.18f, 0f);
            var isBow = f.Weapon == CombatWeaponKind.Bow;
            MountedCombatRules.SolveDriveByProjectileVelocity(
                muzzle, targetAim, c.Vel, spec.ProjectileSpeed, isBow, out var worldVel, out var aimDir);

            var rayCheckEnd = muzzle + aimDir * 2.2f;
            if (MountedCombatRules.TestSegmentIntersectsCarrierCabin(muzzle, rayCheckEnd, c))
            {
                _cabinSelfClipHits++;
                return;
            }

            f.Ammo--;
            f.SwingsStarted++;
            _projectiles.Add(new ArenaProjectile
            {
                Id = _nextProjectileId++,
                OwnerId = f.Id,
                OwnerFaction = f.Faction,
                WeaponKind = f.Weapon,
                Pos = muzzle,
                PrevPos = muzzle,
                Vel = worldVel,
                Damage = spec.Damage,
                BlastRadius = 0f,
                FuseTimer = 0f,
                LifeRemaining = 1.6f,
                IsGrenade = false,
                ApplyGravity = isBow,
                FromMountedDriveBy = true,
                Alive = true
            });

            f.Phase = MeleePhase.Firing;
            f.PhaseTimer = 0f;
            f.PhaseDuration = SimMath.Min(0.22f, spec.FireIntervalSec * 0.55f);
            f.ActiveClip = spec.AttackClips[0];
            f.ClipDuration = f.PhaseDuration;
            f.ClipNormTime = 0f;
            f.NextDecisionTime = TimeSec + (isBow ? 0.62f : 0.28f);

            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.WindupStart, f.Id, target.Id,
                BodyZone.None, SwingDirection.Thrust, 0f, muzzle, 0f, f.ActiveClip, 0f));
            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.ProjectileFired, f.Id, target.Id,
                BodyZone.None, SwingDirection.Thrust, spec.Damage, muzzle, 0f, f.ActiveClip, 0.25f));
        }

        private MountedCarrierState FindCarrierById(int id)
        {
            for (var i = 0; i < _carriers.Count; i++)
            {
                if (_carriers[i].Id == id) return _carriers[i];
            }
            return null;
        }
    }
}
