using UnityEngine;
using Zombera.Characters;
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
            if (_swingClock.IsSwinging(attacker.GetInstanceID(), now))
            {
                if (_swingClock.IsSwinging(defender.GetInstanceID(), now))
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
                attacker.Controller?.Stop();
                defender.Controller?.Stop();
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

            if (alignAttackerToDefenderBeforeAttack)
                AlignAttackerToDefender(attacker, defender, !smoothFacingDuringWindup);

            BeginEncounterSwing(state, attacker, defender);
        }

        private void BeginEncounterSwing(EncounterState state, Unit attacker, Unit defender)
        {
            var profile = ResolveSwingProfile(attacker);
            var now = Time.time;
            if (!_swingClock.TryBeginSwing(attacker.GetInstanceID(), now, profile.SwingSeconds,
                    profile.HitAtSeconds, out var ticket))
            {
                tickScheduler?.Defer(state.EncounterId);
                return;
            }

            var result = ResolveAttack(attacker, defender);
            state.HasPendingAttack = true;
            state.PendingAttacker = attacker;
            state.PendingDefender = defender;
            state.PendingResult = result;
            state.PendingProfile = profile;
            state.PendingHitIndex = 0;
            state.PendingResolveAt = ticket.HitAt;
            state.PendingSwingStartedAt = ticket.StartedAt;
            state.PendingSwingEndsAt = ticket.EndsAt;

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
                HitAtSeconds = hitAtSeconds,
                AttackStyle = profile.Style,
                HitChance01 = hitChance01
            });
        }

        private void AbandonPendingAttack(EncounterState state)
        {
            var attacker = state.PendingAttacker;
            ClearPendingAttack(state);

            if (attacker == null) return;
            state.CurrentAttacker = attacker == state.UnitA ? state.UnitB : state.UnitA;
        }

        private static void ClearPendingAttack(EncounterState state)
        {
            state.HasPendingAttack = false;
            state.PendingAttacker = null;
            state.PendingDefender = null;
            state.PendingResolveAt = 0f;
            state.PendingSwingStartedAt = 0f;
            state.PendingSwingEndsAt = 0f;
            state.PendingHitIndex = 0;
        }

        /// <summary>
        ///     Resolves ONE hit of the pending swing. A multi-hit style keeps the same swing, the same hit-chance
        ///     result and the same roll open until its last contact time; a death or an ended encounter drops the
        ///     rest because the state is cleared / removed here.
        /// </summary>
        private void ResolvePendingAttack(EncounterState state)
        {
            if (state is not { HasPendingAttack: true }) return;

            var attacker = state.PendingAttacker;
            var defender = state.PendingDefender;
            var result = state.PendingResult;
            var profile = state.PendingProfile;
            var hitIndex = state.PendingHitIndex;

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

            ApplyResolvedAttack(state.EncounterId, attacker, defender, result, profile, hitIndex);

            var nextHitIndex = hitIndex + 1;
            if (!defender.IsAlive || nextHitIndex >= profile.HitCount)
            {
                ClearPendingAttack(state);
                if (!defender.IsAlive)
                    EndEncounter(state.EncounterId, "death", attacker, defender);
                else
                    AdvanceInitiative(state, attacker, defender);
                return;
            }

            state.PendingHitIndex = nextHitIndex;
            state.PendingResolveAt = state.PendingSwingStartedAt + profile.HitAtSecondsFor(nextHitIndex);
        }

        /// <summary>Hands the round on exactly as the single-hit path did, after the swing's last hit.</summary>
        private void AdvanceInitiative(EncounterState state, Unit attacker, Unit defender)
        {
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

        /// <summary>
        ///     The one hit path: encounter rounds and direct requests both land here. Positioning, damage,
        ///     reaction hints and the resolved event cannot drift apart between the two routes.
        /// </summary>
        private void ApplyResolvedAttack(int encounterId, Unit attacker, Unit defender, CombatResult result)
        {
            ApplyResolvedAttack(encounterId, attacker, defender, result, default, 0);
        }

        private void ApplyResolvedAttack(int encounterId, Unit attacker, Unit defender, CombatResult result,
            CombatSwingProfile profile, int hitIndex)
        {
            if (alignAttackerToDefenderBeforeAttack)
                AlignAttackerToDefender(attacker, defender, !smoothFacingDuringWindup);

            var blockedByPositioning = (requireFacingToLandHit && !IsAttackerFacingDefender(attacker, defender))
                                       || (requireMeleeRangeToLandHit &&
                                           !IsAttackerWithinMeleeHitRange(attacker, defender))
                                       || (requireLineOfSightToLandHit &&
                                           !IsAttackerLineOfSightClear(attacker, defender));

            if (blockedByPositioning) result = CreateBlockedHitResult();
            result = WithDamage(result, DamagePart(result.Damage, profile.HitCount, hitIndex));

            var attackStyle = CombatAttackStyle.Unknown;
            var preferredReactionArea = CombatReactionArea.Chest;
            if (hitIndex == 0)
            {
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
            }
            else
            {
                // Each follow-up publishes the area the catalog resolves for ITS contact time; the Combo row's
                // timeline cues make that Chest, Chest, Head.
                attackStyle = profile.Style;
                preferredReactionArea =
                    CombatSwingCatalog.ReactionAreaFor(profile.Style, profile.HitAtSecondsFor(hitIndex));
            }

            var attackerStats = attacker.Stats ?? attacker.GetComponent<UnitStats>();
            var attackerInventory = attacker.Inventory ?? attacker.GetComponent<UnitInventory>();
            var attackerStunChance01 = attackerStats != null
                ? Mathf.Clamp01(attackerStats.GetMeleeKnockbackChance() +
                                attackerStats.GetStrengthKnockbackChanceBonus())
                : 0f;

            ApplyResolvedDamage(attacker, defender, result, preferredReactionArea, attackerStats,
                attackerInventory, attackerStunChance01);

            CoreEventBus.PublishGlobal(new CombatTickResolvedEvent
            {
                EncounterId = encounterId,
                Attacker = attacker,
                Defender = defender,
                AttackStyle = attackStyle,
                PreferredReactionArea = preferredReactionArea,
                DidHit = result.DidHit,
                DidDefenderDodge = !result.DidHit && !blockedByPositioning,
                IsCritical = result.IsCritical,
                Damage = result.Damage,
                HitChance01 = result.HitChance01,
                AttackerStunChance01 = attackerStunChance01
            });
        }

        /// <summary>Splits one resolved attack's damage evenly; the last hit carries the remainder.</summary>
        private static float DamagePart(float totalDamage, int hitCount, int hitIndex)
        {
            if (hitCount <= 1) return totalDamage;

            var part = totalDamage / hitCount;
            return hitIndex >= hitCount - 1 ? totalDamage - part * (hitCount - 1) : part;
        }

        private static CombatResult WithDamage(CombatResult result, float damage)
        {
            return new CombatResult(result.DidHit, result.IsCritical, damage, result.HitChance01,
                result.HitRoll01, result.CriticalRoll01);
        }

        private void ApplyResolvedDamage(Unit attacker, Unit defender, CombatResult result,
            CombatReactionArea preferredReactionArea, UnitStats attackerStats, UnitInventory attackerInventory,
            float attackerStunChance01)
        {
            if (!result.DidHit || defender.Health == null) return;

            CombatAttackPresentationRegistry.RegisterIncomingReactionHint(defender, preferredReactionArea,
                result.Damage, attackerStunChance01);
            DamageSystem.ApplyDamage(defender.Health, result.Damage, DamageType.Melee, attacker.gameObject);

            if (attackerStats != null
                && attackerInventory != null
                && attackerStats.IsHeavyCarry(attackerInventory.CarryRatio))
                attackerStats.RecordWeightedCombatHit(false);

            if (attackerStunChance01 <= 0f || Random.value >= attackerStunChance01) return;

            var defenderRb = defender.GetComponent<Rigidbody>();
            if (defenderRb == null || defenderRb.isKinematic) return;

            var dir = defender.transform.position - attacker.transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
                defenderRb.AddForce(dir.normalized * knockbackImpulseForce, ForceMode.Impulse);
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
