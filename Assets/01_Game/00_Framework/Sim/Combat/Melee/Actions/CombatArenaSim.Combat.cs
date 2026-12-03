// CombatArenaSim.Combat.cs — Swept weapon trace evaluation, wall bounce, ghost audit, projectiles, and grenades.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private void EvaluateActiveSwingTraces()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var atk = _fighters[i];
                if (!atk.IsAlive || atk.Phase != MeleePhase.Release) continue;
                if (_hasMountedFighters && atk.MountKind != MountKind.None) continue;
                if (_hasElevationFighters && atk.IsElevationManaged) continue;
                EvaluateFighterSwingTrace(atk);
            }
        }

        private void EvaluateFighterSwingTrace(ArenaFighterState atk)
        {
            _traces.EvaluateWorldForSex(
                atk.ActiveClip, atk.Sex, atk.ClipNormTime, atk.Pos, atk.YawDeg,
                out var baseW, out var tipW, out var handSpeed, out var rootVelXZ);
            AdjustSharedClipWeaponLength(atk.Weapon, atk.ActiveClip, baseW, ref tipW);

            if (rootVelXZ.SqrMagnitude > 1e-4f)
            {
                var lunge = rootVelXZ * (FixedDt * 0.28f);
                atk.Pos = new SimVec3(atk.Pos.x + lunge.x, 0f, atk.Pos.z + lunge.y);
                ClampToArenaAndWalls(atk);
            }

            atk.LastBladeBase = baseW;
            atk.LastBladeTip = tipW;

            if (CheckWallBounce(atk, baseW, tipW))
            {
                atk.PrevBladeBase = baseW;
                atk.PrevBladeTip = tipW;
                atk.HasPrevBlade = false;
                return;
            }

            var spec = WeaponCombatCatalog.For(atk.Weapon);
            var maxCleave = ComputeMaxCleave(atk, in spec);
            SweepAgainstCandidates(atk, in spec, baseW, tipW, handSpeed, maxCleave);

            atk.PrevBladeBase = baseW;
            atk.PrevBladeTip = tipW;
            atk.HasPrevBlade = true;
        }

        private static void AdjustSharedClipWeaponLength(
            CombatWeaponKind weapon,
            string clipName,
            SimVec3 baseW,
            ref SimVec3 tipW)
        {
            var targetLen = 0f;
            if (weapon == CombatWeaponKind.ZombieLunge && clipName == "ZF_Attack_Fwd_1")
            {
                targetLen = 0.40f;
            }
            else if (weapon == CombatWeaponKind.FireAxe2H && clipName == "KI_2H_Swing_2")
            {
                targetLen = 0.77f;
            }
            else
            {
                return;
            }

            var seg = tipW - baseW;
            var curLen = seg.Magnitude;
            if (curLen < 0.15f) return;
            tipW = baseW + seg * (targetLen / curLen);
        }

        private bool CheckWallBounce(ArenaFighterState atk, SimVec3 baseW, SimVec3 tipW)
        {
            if (atk.Faction == CombatFaction.Zombie || atk.IsShove) return false;
            if (atk.SwingDir == SwingDirection.Thrust || atk.SwingDir == SwingDirection.Overhead) return false;

            for (var i = 0; i < _walls.Count; i++)
            {
                if (!BodyZoneContact.TestSegmentAgainstWall(baseW, tipW, _walls[i], out var hitPt)) continue;

                _events.Add(new CombatTraceEvent(
                    Tick, TimeSec, CombatEventKind.WallBounce, atk.Id, -1,
                    BodyZone.None, atk.SwingDir, 0f, hitPt, 0f, atk.ActiveClip, atk.ClipNormTime));
                MeleeActionRules.EnterRecovery(atk, TimeSec, true);
                return true;
            }
            return false;
        }

        private void SweepAgainstCandidates(
            ArenaFighterState atk,
            in WeaponCombatSpec spec,
            SimVec3 baseW,
            SimVec3 tipW,
            float handSpeed,
            int maxCleave)
        {
            var searchR = spec.ReachM + 1.4f;
            // Hafted heavy weapons (sledgehammer, fire axe) strike with the distal steel head [0.90..1.00],
            // preventing the wooden handle from registering hits or knockdowns.
            var strikeMinT = (atk.Weapon == CombatWeaponKind.Sledgehammer2H || atk.Weapon == CombatWeaponKind.FireAxe2H)
                ? 0.90f
                : 0.0f;
            var curStrikeBase = strikeMinT > 0f ? SimVec3.Lerp(baseW, tipW, strikeMinT) : baseW;
            var prevStrikeBase = strikeMinT > 0f ? SimVec3.Lerp(atk.PrevBladeBase, atk.PrevBladeTip, strikeMinT) : atk.PrevBladeBase;

            for (var j = 0; j < _fighters.Count; j++)
            {
                var def = _fighters[j];
                if (!def.IsAlive || def.Id == atk.Id || atk.HasHitTarget(def.Id)) continue;
                if (SimVec3.DistanceXZ(atk.Pos, def.Pos) > searchR) continue;
                // Enforce zero friendly-fire / ally cleave across all melee strikes and shoves.
                if (atk.Faction == def.Faction) continue;

                var defSpec = WeaponCombatCatalog.For(def.Weapon);
                var contact = (def.IsBlocking && defSpec.HasShield && MeleeActionRules.IsFacingAttackerInBlockArc(atk, def))
                    ? BodyZoneContact.TestSweptWeaponAgainstShieldGuard(
                        prevStrikeBase, atk.PrevBladeTip, curStrikeBase, tipW, atk.HasPrevBlade,
                        def.Pos, def.YawDeg)
                    : BodyZoneContactResult.Miss;
                if (!contact.Hit)
                {
                    contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                        prevStrikeBase, atk.PrevBladeTip, curStrikeBase, tipW, atk.HasPrevBlade,
                        def.Pos, def.IsDown, def.YawDeg, def.DownProgress01);
                }
                if (!contact.Hit && !contact.Graze) continue;

                var eventsBefore = _events.Count;
                var cleaveIdx = atk.HitTargetsCount;
                atk.RecordHitTarget(def.Id);

                if (def.Phase == MeleePhase.Grabbing && def.Faction != atk.Faction)
                {
                    MeleeActionRules.TryRescueGrabbed(atk, def, _fighters, TimeSec, Tick, _events);
                }

                var hpBefore = def.Hp;
                var wasBlocked = def.IsBlocking;
                var wasDodging = def.Phase == MeleePhase.Dodge;
                var wasFlank = !def.IsDown && !MeleeActionRules.IsFacingAttackerInBlockArc(atk, def);
                MeleeActionRules.ResolveMeleeHit(atk, def, in contact, handSpeed, cleaveIdx, TimeSec, Tick, _rng, _events);

                AuditVisualGhost(atk, def, in contact, wasBlocked, wasDodging, eventsBefore);

                if (def.Hp < hpBefore)
                {
                    if (atk.Faction == def.Faction) _friendlyBladeHits++;
                    else
                    {
                        if (atk.FormationRole == FormationRole.SecondRank && atk.Weapon == CombatWeaponKind.Polearm)
                        {
                            _secondRankPolearmHits++;
                        }
                        if (wasFlank) _flankHits++;
                    }
                }

                if (!wasBlocked && def.IsAlive && def.Hp < hpBefore && atk.Faction == CombatFaction.Zombie)
                {
                    TryRollZombieGrab(atk, def);
                }

                // Shield blocks arrest the strike cleanly on the contact frame (next tick enters Recovery recoil).
                if (wasBlocked && defSpec.HasShield && def.Phase == MeleePhase.Guard)
                {
                    return;
                }

                if (atk.Phase != MeleePhase.Release || atk.HitTargetsCount >= maxCleave)
                {
                    if (atk.Phase == MeleePhase.Release) MeleeActionRules.EnterRecovery(atk, TimeSec, false);
                    return;
                }
            }
        }

        private void AuditVisualGhost(
            ArenaFighterState atk,
            ArenaFighterState def,
            in BodyZoneContactResult contact,
            bool wasBlocked,
            bool wasDodging,
            int eventsBefore)
        {
            if (wasBlocked || wasDodging || contact.DistanceToSurfaceM >= 0f) return;
            if (contact.Zone != BodyZone.Torso && contact.Zone != BodyZone.Head) return;
            if (atk.Faction == def.Faction) return;

            for (var i = eventsBefore; i < _events.Count; i++)
            {
                var k = _events[i].Kind;
                if (k == CombatEventKind.TraceHit || k == CombatEventKind.TraceGraze ||
                    k == CombatEventKind.Blocked || k == CombatEventKind.Parried ||
                    k == CombatEventKind.GuardBroken)
                {
                    return;
                }
            }

            _visualGhosts++;
        }

        private void TryRollZombieGrab(ArenaFighterState zombie, ArenaFighterState victim)
        {
            var baseChance = zombie.Weapon == CombatWeaponKind.ZombieLunge ? 0.22f : 0.08f;
            var late = MeleeActionRules.LateMastery01(victim.SkillLevel);
            var chance = SimMath.Clamp01((baseChance + zombie.GrabPropensityBonus) * (1f - 0.85f * late));
            if (_rng.Chance(chance))
            {
                MeleeActionRules.TryStartGrab(zombie, victim, _fighters, TimeSec, Tick, _events);
            }
        }

        private static int ComputeMaxCleave(ArenaFighterState atk, in WeaponCombatSpec spec)
        {
            if (atk.IsShove) return 3;
            var horiz = atk.SwingDir == SwingDirection.Left || atk.SwingDir == SwingDirection.Right || atk.SwingDir == SwingDirection.Sweep;
            if (!horiz) return 1;
            if (atk.SkillLevel < 35f) return 1;
            if (atk.SkillLevel < 75f) return SimMath.Min(2, spec.CleaveCount);
            return spec.CleaveCount;
        }

        private void StepProjectiles()
        {
            for (var i = _projectiles.Count - 1; i >= 0; i--)
            {
                var p = _projectiles[i];
                if (!p.Alive)
                {
                    _projectiles.RemoveAt(i);
                    continue;
                }

                p.PrevPos = p.Pos;
                if (p.IsGrenade)
                {
                    StepGrenade(p);
                    continue;
                }

                if (p.ApplyGravity)
                {
                    p.Vel = new SimVec3(p.Vel.x, p.Vel.y - 9.81f * FixedDt, p.Vel.z);
                }

                p.Pos = p.Pos + p.Vel * FixedDt;
                p.LifeRemaining -= FixedDt;
                if (p.LifeRemaining <= 0f || (p.ApplyGravity && p.Pos.y <= 0.02f) || ResolveProjectileContact(p))
                {
                    p.Alive = false;
                }
            }
        }

        private void StepGrenade(ArenaProjectile p)
        {
            p.Vel = new SimVec3(p.Vel.x, p.Vel.y - 9.81f * FixedDt, p.Vel.z);
            p.Pos = p.Pos + p.Vel * FixedDt;
            if (p.Pos.y < 0.08f)
            {
                p.Pos = new SimVec3(p.Pos.x, 0.08f, p.Pos.z);
                p.Vel = new SimVec3(p.Vel.x * 0.45f, 0f, p.Vel.z * 0.45f);
            }

            p.FuseTimer -= FixedDt;
            if (p.FuseTimer <= 0f)
            {
                DetonateGrenade(p);
                p.Alive = false;
            }
        }

        private bool HitWall(SimVec3 a, SimVec3 b)
        {
            for (var i = 0; i < _walls.Count; i++)
            {
                if (BodyZoneContact.TestSegmentAgainstWall(a, b, _walls[i], out _)) return true;
            }
            return false;
        }

        private bool TryHitFighterProjectile(ArenaProjectile p)
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var def = _fighters[i];
                if (!def.IsAlive || def.Id == p.OwnerId || def.Faction == p.OwnerFaction) continue;

                var defProneOrDown = def.IsDown || def.Stance == CombatStance.Prone;
                var hit = BodyZoneContact.TestProjectileSegment(p.PrevPos, p.Pos, def.Pos, defProneOrDown, def.YawDeg, 0.06f);
                if (!hit.Hit) continue;

                ApplyProjectileContact(p, def, hit);
                return true;
            }
            return false;
        }

        private void ApplyProjectileContact(ArenaProjectile p, ArenaFighterState def, BodyZoneContactResult hit)
        {
            var owner = FindFighterById(p.OwnerId);
            var friendly = def.Faction == p.OwnerFaction;
            if (friendly) FriendlyProjectileHits++;
            var dmg = p.Damage * BodyZoneContact.ZoneDamageMultiplier(hit.Zone) * (friendly ? MeleeActionRules.FriendlyFireScale : 1f);
            def.Hp = SimMath.Max(0f, def.Hp - dmg);
            def.DamageTaken += dmg;
            def.LastHitReceivedTick = Tick;
            if (owner != null)
            {
                owner.HitsLanded++;
                owner.DamageDealt += dmg;
            }
            if (p.FromMountedDriveBy)
            {
                _driveByProjectileHits++;
                if (owner != null && owner.MountSpeedMps > _peakMountedImpactSpeedMps)
                {
                    _peakMountedImpactSpeedMps = owner.MountSpeedMps;
                }
            }
            if (p.FromProneMarksman) _proneHits++;
            if (p.FromRooftopDownward) _rooftopDownwardHits++;

            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.ProjectileHit, p.OwnerId, def.Id,
                hit.Zone, SwingDirection.Thrust, dmg, hit.ContactPoint, 0f, "Projectile", 0f));

            if (!friendly && def.Phase == MeleePhase.Grabbing && owner != null)
            {
                MeleeActionRules.TryRescueGrabbed(owner, def, _fighters, TimeSec, Tick, _events);
            }

            if (def.Hp <= 0f)
            {
                MeleeActionRules.MarkDead(def, owner, TimeSec, Tick, _events);
            }
            else
            {
                var push = new SimVec2(p.Vel.x, p.Vel.z).Normalized * 1.4f;
                MeleeActionRules.ApplyStaggerOrKnockdown(def, MeleePhase.StaggerLight, 0.30f, push, hit.Zone, TimeSec, Tick, _events, p.OwnerId);
            }
        }

        private void DetonateGrenade(ArenaProjectile p)
        {
            var owner = FindFighterById(p.OwnerId);
            _events.Add(new CombatTraceEvent(
                Tick, TimeSec, CombatEventKind.GrenadeBlast, p.OwnerId, -1,
                BodyZone.Torso, SwingDirection.None, p.Damage, p.Pos, 0f, "KI_Grenade_Throw", 1f));

            for (var i = 0; i < _fighters.Count; i++)
            {
                var def = _fighters[i];
                if (!def.IsAlive) continue;
                if (p.FromRooftopDownward && SimMath.Abs(def.Pos.y - p.Pos.y) > 2.6f) continue;
                var d = SimVec3.DistanceXZ(p.Pos, def.Pos);
                if (d > p.BlastRadius) continue;

                var falloff = 1f - 0.65f * (d / SimMath.Max(0.5f, p.BlastRadius));
                var dmg = p.Damage * falloff * (def.Faction == p.OwnerFaction ? MeleeActionRules.FriendlyFireScale : 1f);
                def.Hp = SimMath.Max(0f, def.Hp - dmg);
                def.DamageTaken += dmg;
                def.LastHitReceivedTick = Tick;
                if (owner != null) owner.DamageDealt += dmg;
                if (p.FromRooftopDownward && def.Faction != p.OwnerFaction)
                {
                    if (owner != null) owner.HitsLanded++;
                    _rooftopDownwardHits++;
                }

                if (def.Phase == MeleePhase.Grabbing && owner != null)
                {
                    MeleeActionRules.TryRescueGrabbed(owner, def, _fighters, TimeSec, Tick, _events);
                }

                if (def.Hp <= 0f)
                {
                    MeleeActionRules.MarkDead(def, owner, TimeSec, Tick, _events);
                }
                else
                {
                    var push = (def.Pos.XZ - p.Pos.XZ).Normalized * 3.8f;
                    MeleeActionRules.ApplyStaggerOrKnockdown(def, MeleePhase.Down, 1.15f, push, BodyZone.Torso, TimeSec, Tick, _events, p.OwnerId);
                }
            }
        }
    }
}
