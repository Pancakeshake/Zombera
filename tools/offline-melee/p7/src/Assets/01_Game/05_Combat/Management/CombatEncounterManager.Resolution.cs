using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        // ──────────────────────────────────────────────
        //  Encounter execution: validate → tick → resolve → end
        // ──────────────────────────────────────────────

        private bool ValidateEncounter(EncounterState state, out string reason)
        {
            reason = string.Empty;

            if (state == null || state.UnitA == null || state.UnitB == null)
            {
                reason = "invalid";
                return false;
            }

            if (!state.UnitA.IsAlive || !state.UnitB.IsAlive)
            {
                reason = "death";
                return false;
            }

            var maxDistanceSqr = DisengageRange * DisengageRange;
            var distanceSqr = (state.UnitA.transform.position - state.UnitB.transform.position).sqrMagnitude;
            if (distanceSqr <= maxDistanceSqr) return true;

            reason = "distance";
            return false;
        }

        private void ExecuteTick(EncounterState state)
        {
            var attacker = state.CurrentAttacker;
            var defender = attacker == state.UnitA ? state.UnitB : state.UnitA;

            if (attacker == null || defender == null)
            {
                EndEncounter(state.EncounterId, "invalid");
                return;
            }

            // A busy attacker does not roll and does not keep the turn. If the opponent is free it attacks now;
            // only when BOTH are swinging does the encounter wait. Without this, six zombies sharing one
            // survivor all queued behind the survivor's swing and attacked far less often than their own swings
            // allow.
            var handedOver = false;
            var now = Time.time;

            // A directly controlled unit never swings on the encounter's clock — the player swings by clicking.
            // A knocked-out or tied unit is suspended too: it must not dodge, block, swing or fire, so it
            // counts as busy and the turn is handed to its opponent in this same tick. Both sides of the
            // busy check are suspended-aware, so a suspended attacker can never begin a swing.
            if (IsManualAttacker(attacker) || IsActingSuspended(attacker) ||
                _swingClock.IsSwinging(attacker.GetInstanceID(), now))
            {
                if (IsManualAttacker(defender) || IsActingSuspended(defender) ||
                    _swingClock.IsSwinging(defender.GetInstanceID(), now))
                {
                    tickScheduler?.Defer(state.EncounterId);
                    return;
                }

                state.CurrentAttacker = defender;
                var previousAttacker = attacker;
                attacker = defender;
                defender = previousAttacker;
                handedOver = true;
            }

            if (pauseNavigationDuringEncounter)
            {
                if (!IsManualAttacker(attacker)) attacker.Controller?.Stop();
                if (!IsManualAttacker(defender)) defender.Controller?.Stop();
            }

            // If a survivor can be in multiple melee encounters, force their outgoing strike
            // to stay on the currently faced opponent instead of alternating by tick order.
            // A handed-over turn skips this: the free unit was explicitly handed the turn, and returning it to
            // the busy attacker would re-introduce the stall R3 removes.
            if (!handedOver && ShouldHoldSurvivorAttackOnCurrentDefender(attacker)
                && !IsPreferredFocusOpponent(attacker, defender))
            {
                state.CurrentAttacker = defender;
                return;
            }

            if (alignAttackerToDefenderBeforeAttack && !IsManualAttacker(attacker))
                AlignAttackerToDefender(attacker, defender, !smoothFacingDuringWindup);

            BeginEncounterSwing(state, attacker, defender);
        }

        private void BeginEncounterSwing(EncounterState state, Unit attacker, Unit defender)
        {
            var profile = ResolveScaledSwingProfile(attacker);
            var meleeProfile = ResolveMeleeProfile(attacker);
            var staminaCost = ResolveSwingStaminaCost(attacker, meleeProfile, IsHeavyMeleeStyle(profile.Style));
            if (!HasSwingStamina(attacker, staminaCost))
            {
                tickScheduler?.Defer(state.EncounterId);
                return;
            }

            var now = Time.time;
            if (!_swingClock.TryBeginSwing(attacker.GetInstanceID(), now, profile.SwingSeconds,
                    profile.HitAtSeconds, out var ticket))
            {
                tickScheduler?.Defer(state.EncounterId);
                return;
            }

            TrySpendSwingStamina(attacker, staminaCost);

            var result = ResolveAttack(attacker, defender, profile);
            state.HasPendingAttack = true;
            state.PendingAttacker = attacker;
            state.PendingDefender = defender;
            state.PendingResult = result;
            state.PendingResolveAt = ticket.HitAt;
            state.PendingSwingEndsAt = ticket.EndsAt;
            state.PendingPartIndex = 0;
            state.PendingPartCount = PartCountOf(profile);
            state.PendingSwingStartedAt = now;
            state.PendingSwingProfile = profile;

            PublishWindup(state.EncounterId, attacker, defender, result.HitChance01, profile);

            if (state.PendingResolveAt <= Time.time) ResolvePendingAttack(state);
        }

        /// <summary>
        ///     Announces the swing the listener must play. The presentation registry is written as well as the
        ///     event, so the resolve side consumes the same style the animation was told to play.
        /// </summary>
        private static void PublishWindup(int encounterId, Unit attacker, Unit defender, float hitChance01,
            CombatSwingProfile profile)
        {
            var hitAtSeconds = profile.HitAtSeconds;
            if (defender != null)
                // F7: the reaction area comes from the announced style's catalog row, resolved at this swing's
                // projected hit time with the same cue algorithm the old listener used.
                CombatAttackPresentationRegistry.RegisterSelection(encounterId, attacker, defender, profile.Style,
                    CombatSwingCatalog.ReactionAreaFor(profile.Style, hitAtSeconds),
                    Mathf.Max(1f, profile.SwingSeconds));

            CoreEventBus.PublishGlobal(new CombatAttackWindupEvent
            {
                EncounterId = encounterId,
                Attacker = attacker,
                Defender = defender,
                WindupSeconds = hitAtSeconds,
                SwingSeconds = profile.SwingSeconds,
                SwingSpeed = profile.Speed,
                HitAtSeconds = hitAtSeconds,
                AttackStyle = profile.Style,
                HitChance01 = hitChance01
            });
        }

        /// <summary>The swing finished before its hit could be resolved (a long frame); drop it, keep initiative moving.</summary>
        private void AbandonPendingAttack(EncounterState state)
        {
            var attacker = state.PendingAttacker;
            state.HasPendingAttack = false;
            state.PendingAttacker = null;
            state.PendingDefender = null;
            state.PendingResolveAt = 0f;
            state.PendingSwingEndsAt = 0f;
            state.PendingPartIndex = 0;
            state.PendingPartCount = 1;

            if (attacker == null) return;
            state.CurrentAttacker = attacker == state.UnitA ? state.UnitB : state.UnitA;
        }

        /// <summary>
        ///     Resolves one contact. P2: a swing with several ordered hit parts (Combo = 3) applies
        ///     one part per contact time from the ONE roll taken at request time; the turn is only
        ///     handed over after the last part.
        /// </summary>
        private void ResolvePendingAttack(EncounterState state)
        {
            if (state is not { HasPendingAttack: true }) return;

            var attacker = state.PendingAttacker;
            var defender = state.PendingDefender;
            var result = state.PendingResult;
            var partIndex = state.PendingPartIndex;
            var partCount = state.PendingPartCount > 0 ? state.PendingPartCount : 1;

            if (attacker == null || defender == null)
            {
                ClearPendingAttack(state);
                EndEncounter(state.EncounterId, "invalid");
                return;
            }

            if (!attacker.IsAlive || !defender.IsAlive)
            {
                ClearPendingAttack(state);
                EndEncounter(state.EncounterId, "death");
                return;
            }

            var partDamage = result.Damage / partCount;
            ApplyResolvedSwing(state.EncounterId, attacker, defender, WithDamage(result, partDamage), 1);

            state.PendingPartIndex = partIndex + 1;
            if (!defender.IsAlive)
            {
                ClearPendingAttack(state);
                EndEncounter(state.EncounterId, "death", attacker, defender);
                return;
            }

            if (state.PendingPartIndex < partCount && result.Damage > 0f)
            {
                state.PendingResolveAt = state.PendingSwingStartedAt
                                         + state.PendingSwingProfile.HitAtSecondsFor(state.PendingPartIndex);
                return;
            }

            ClearPendingAttack(state);

            // Survivors (player/squad) may only be the active attacker in one encounter at
            // a time when unarmed — prevents them from auto-counter-attacking every zombie
            // simultaneously. If they're already swinging in another encounter, the zombie
            // keeps the initiative this round.
            //
            // THIS IS THE MIRROR OF THE ENCOUNTER GATE, and it has to move with it. Lifting the gate alone lets
            // several zombies OPEN encounters on one survivor, but this rule then hands every round to the
            // zombies, so the survivor stands there being hit by a horde and never swings back at more than one.
            // Measured: with 4 zombies engaged, the survivor counter-attacked exactly one of them.
            var defenderWeapons = defender.GetComponent<WeaponSystem>();
            var defenderIsUnarmedSurvivor = defender.Faction == UnitFaction.Survivor
                                            && (defenderWeapons == null || defenderWeapons.EquippedWeapon == null);
            if (defenderIsUnarmedSurvivor &&
                ((!allowMultipleEngagements && IsSurvivorAlreadyAttackingElsewhere(defender, state.EncounterId))
                 || (ShouldHoldSurvivorAttackOnCurrentDefender(defender)
                     && !IsPreferredFocusOpponent(defender, attacker))))
                state.CurrentAttacker = attacker;
            else
                state.CurrentAttacker = defender;
        }

        private static void ClearPendingAttack(EncounterState state)
        {
            state.HasPendingAttack = false;
            state.PendingAttacker = null;
            state.PendingDefender = null;
            state.PendingResolveAt = 0f;
            state.PendingSwingEndsAt = 0f;
            state.PendingPartIndex = 0;
            state.PendingPartCount = 1;
        }

        /// <summary>True when the KO owner currently suspends this attacker's acting.</summary>
        private static bool IsActingSuspended(Unit unit)
        {
            return unit != null && unit.Combat != null && unit.Combat.IsKnockedOut;
        }

        private static CombatResult WithDamage(in CombatResult result, float damage)
        {
            return new CombatResult(result.DidHit, result.IsCritical, damage, result.HitChance01,
                result.HitRoll01, result.CriticalRoll01, result.IsGraze);
        }

        /// <summary>
        ///     The one hit path: encounter rounds and direct requests both land here. Positioning,
        ///     damage, XP, reaction hints and the resolved event cannot drift apart between routes.
        ///     <paramref name="partCount"/> splits one roll's damage into ordered Combo parts.
        /// </summary>
        private void ApplyResolvedSwing(int encounterId, Unit attacker, Unit defender, CombatResult result,
            int partCount)
        {
            // The swing was accepted before the attacker was knocked out. Its hit frame must not land
            // after the attacker went out; UnitCombat carries the pushed KO state (no lookup here).
            if (IsActingSuspended(attacker)) return;

            // The mouse owns a directly controlled attacker's facing; its opponent is still aligned.
            if (alignAttackerToDefenderBeforeAttack && !IsManualAttacker(attacker))
                AlignAttackerToDefender(attacker, defender, !smoothFacingDuringWindup);

            var blockedByPositioning = (requireFacingToLandHit && !IsAttackerFacingDefender(attacker, defender))
                                       || (requireMeleeRangeToLandHit &&
                                           !IsAttackerWithinMeleeHitRange(attacker, defender))
                                       || (requireLineOfSightToLandHit &&
                                           !IsAttackerLineOfSightClear(attacker, defender));

            if (blockedByPositioning)
            {
                result = CreateBlockedHitResult();
                partCount = 1;
            }

            var attackStyle = CombatAttackStyle.Unknown;
            var preferredReactionArea = CombatReactionArea.Chest;
            if (CombatAttackPresentationRegistry.TryConsumeSelection(
                    encounterId,
                    attacker,
                    defender,
                    out var selectedAttackStyle,
                    out var selectedReactionArea))
            {
                attackStyle = selectedAttackStyle;
                preferredReactionArea = selectedReactionArea;
            }

            var meleeProfile = ResolveMeleeProfile(attacker);
            var strengthLevel = ResolveStrengthLevel(attacker);
            var attackerStunChance01 = MeleeStrengthModel.StaggerChance(meleeProfile.BaseStaggerChance,
                strengthLevel);
            var outcome = OutcomeOf(result);
            var safeParts = Mathf.Max(1, partCount);

            for (var part = 0; part < safeParts; part++)
            {
                var partDamage = result.Damage / safeParts;
                if (partDamage > 0f)
                {
                    var heavy = IsHeavyMeleeStyle(attackStyle);
                    partDamage = ResolveBlockedPart(attacker, defender, partDamage, heavy, Time.time,
                        out var parried, out var attackerStunSeconds);
                    if (parried) TryStunAttacker(attacker, attackerStunSeconds);
                }

                ApplyResolvedDamage(attacker, defender, result, outcome, partDamage, preferredReactionArea,
                    attackerStunChance01);

                CoreEventBus.PublishGlobal(new CombatTickResolvedEvent
                {
                    EncounterId = encounterId,
                    Attacker = attacker,
                    Defender = defender,
                    AttackStyle = attackStyle,
                    PreferredReactionArea = preferredReactionArea,
                    DidHit = result.DidHit,
                    DidDefenderDodge = !result.DidHit && !result.IsGraze && !blockedByPositioning,
                    IsCritical = result.IsCritical,
                    IsGraze = result.IsGraze,
                    Damage = partDamage,
                    HitChance01 = result.HitChance01,
                    AttackerStunChance01 = attackerStunChance01
                });
            }
        }

        private void ApplyResolvedDamage(Unit attacker, Unit defender, CombatResult result, MeleeOutcome outcome,
            float damage, CombatReactionArea preferredReactionArea, float attackerStunChance01)
        {
            if (damage <= 0f || defender.Health == null) return;

            // Eligibility is read BEFORE damage: the killing application still pays the hit that
            // caused it, and a body hit again after death pays nothing.
            var eligible = IsXpTargetEligible(attacker, defender);
            if (defender.Health.IsDead) return;

            CombatAttackPresentationRegistry.RegisterIncomingReactionHint(defender, preferredReactionArea);
            DamageSystem.ApplyDamage(defender.Health, damage, DamageType.Melee, attacker.gameObject);

            // One confirmed-hit award per applied part: the falloff ring turns Combo's three parts
            // into 3 / 1.8 / 0.9 XP on one target rather than three full awards.
            AwardMeleeXp(attacker, defender, outcome, eligible, Time.time);

            if (attackerStunChance01 <= 0f || RandomSource.NextFloat01() >= attackerStunChance01) return;

            var defenderRb = defender.GetComponent<Rigidbody>();
            if (defenderRb == null || defenderRb.isKinematic) return;

            var dir = defender.transform.position - attacker.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
            {
                var impulse = knockbackImpulseForce * MeleeStrengthModel.KnockbackMultiplier(
                    ResolveStrengthLevel(attacker));
                defenderRb.AddForce(dir.normalized * impulse, ForceMode.Impulse);
            }
        }

        private void EndEncounter(int encounterId, string reason, Unit winner = null, Unit loser = null)
        {
            if (!_encountersById.Remove(encounterId, out var state)) return;

            if (state.UnitA != null && _encounterIdByUnit.TryGetValue(state.UnitA, out var idA) && idA == encounterId)
                _encounterIdByUnit.Remove(state.UnitA);

            if (state.UnitB != null && _encounterIdByUnit.TryGetValue(state.UnitB, out var idB) && idB == encounterId)
                _encounterIdByUnit.Remove(state.UnitB);

            if (state.UnitA != null && state.UnitB != null)
                _encounterIdByPair.Remove(PairKey(state.UnitA, state.UnitB));

            tickScheduler?.UnregisterEncounter(encounterId);
            CombatAttackPresentationRegistry.ClearEncounter(encounterId);

            var resolvedWinner = winner;
            var resolvedLoser = loser;

            if (resolvedWinner == null || resolvedLoser == null)
            {
                var aAlive = state.UnitA != null && state.UnitA.IsAlive;
                var bAlive = state.UnitB != null && state.UnitB.IsAlive;

                if (aAlive && !bAlive)
                {
                    resolvedWinner = state.UnitA;
                    resolvedLoser = state.UnitB;
                }
                else if (bAlive && !aAlive)
                {
                    resolvedWinner = state.UnitB;
                    resolvedLoser = state.UnitA;
                }
            }

            CoreEventBus.PublishGlobal(new CombatEncounterEndedEvent
            {
                EncounterId = encounterId,
                Winner = resolvedWinner,
                Loser = resolvedLoser,
                Reason = reason
            });
        }
    }
}
