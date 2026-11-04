#region

using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Driving;

#endregion

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Squad Tab Unit Stats Controller")]
    [DisallowMultipleComponent]
    public sealed partial class SquadTabUnitStatsController : MonoBehaviour
    {
        [SerializeField] private SquadPortraitStrip rosterStrip;

        [Header("Summary")] [SerializeField] private TextMeshProUGUI selectedNameText;

        // NOTE: the Role line's serialized field is gone with the node. RoleText was removed from
        // SummaryCard by WorldHudPrefabSquadPanelPatch — the role is already visible on the squad
        // portrait strip, so repeating it here was redundant.
        [SerializeField] private TextMeshProUGUI healthText;
        [SerializeField] private TextMeshProUGUI staminaText;

        // NOTE: the eleven per-stat value-text fields and the eleven per-stat Button fields that used to
        // live here are gone. The rows are AUTHORED into the prefab by WorldHudPrefabSquadPanelPatch —
        // one Stat_<UnitStatKey> node per trainable stat — and discovered here by name, so adding a stat
        // is a prefab change rather than two more fields. See SquadTabUnitStatsController.StatsGrid.cs.
        // Twenty-two hand-written serialized fields collapsed into zero, and the card can no longer
        // silently omit a stat.

        [Header("Skill Info Modal")] [SerializeField]
        private GameObject skillInfoModalRoot;

        [SerializeField] private TextMeshProUGUI skillInfoTitleText;
        [SerializeField] private TextMeshProUGUI skillInfoLevelText;
        [SerializeField] private TextMeshProUGUI skillInfoXpText;
        [SerializeField] private TextMeshProUGUI skillInfoHowToLevelText;
        [SerializeField] private TextMeshProUGUI skillInfoEffectsText;
        private UnitStatKey? _activeSkillInfo;
        private float _refreshTicker;

        private Unit _selectedUnit;

        /// <summary>
        ///     How often the card is allowed to chase a strip that has no valid selection left. The card is a
        ///     readout, so four attempts a second is already more than anyone can see, and the retry exists only so
        ///     the card recovers by itself once a unit appears.
        /// </summary>
        private const float SelectionFallbackRetrySeconds = 0.25f;

        private float _selectionFallbackRetryAt;

        // Shared preview tuning. A per-refresh DrivingTuning would allocate for no reason.
        private static readonly DrivingTuning DrivingTuningDefaults = new DrivingTuning();

        private void Update()
        {
            if (!IsUnitValid(_selectedUnit))
            {
                if (Time.unscaledTime < _selectionFallbackRetryAt) return;

                _selectionFallbackRetryAt = Time.unscaledTime + SelectionFallbackRetrySeconds;
                SyncSelectionToStrip();
                return;
            }

            _refreshTicker += Time.unscaledDeltaTime;
            if (_refreshTicker < 0.15f) return;

            _refreshTicker = 0f;
            ApplyUnitState(_selectedUnit);
        }

        private void OnEnable()
        {
            // No row building here: the rows are authored into the prefab, so they already exist in the
            // Scene View and in play mode alike. See SquadTabUnitStatsController.StatsGrid.cs.

            if (rosterStrip != null)
            {
                rosterStrip.OnPortraitClicked += HandlePortraitClicked;
                rosterStrip.RefreshBindings();
            }

            SyncSelectionToStrip();

            // Open on Strength every time, including a reopen: this component is enabled and disabled with the
            // panel, so OnEnable runs again on each open. It must come AFTER the branch above, because
            // ApplyEmptyState hides the modal.
            ShowSkillInfoModal(DefaultSkillInfoStat);
        }

        private void OnDisable()
        {
            if (rosterStrip != null) rosterStrip.OnPortraitClicked -= HandlePortraitClicked;
        }

        /// <summary>
        ///     Points the card at whatever the strip is showing, asking the strip to pick something when it has no
        ///     usable selection at all.
        /// </summary>
        /// <remarks>
        ///     THE CARD READS THE SELECTION; IT NEVER ASKS THE STRIP TO RE-RAISE IT. The strip's programmatic
        ///     selection is deliberately silent (see <c>SquadPortraitStrip.SelectFirstBoundUnitCore</c>), which is
        ///     what removed the mutual recursion between this class and the strip - the previous revision answered an
        ///     unusable portrait by calling <c>SelectPlayerOrFirstBoundUnit</c> from inside the click handler, the
        ///     strip raised the click again, and the frame ended in a <c>StackOverflowException</c>. Reading
        ///     <c>SelectedUnit</c> after the call gives the same answer with no event in the loop.
        /// </remarks>
        private void SyncSelectionToStrip()
        {
            if (rosterStrip == null)
            {
                ApplyEmptyState();
                return;
            }

            var unit = rosterStrip.SelectedUnit;
            if (!IsUnitValid(unit) && rosterStrip.SelectPlayerOrFirstBoundUnit())
                unit = rosterStrip.SelectedUnit;

            if (!IsUnitValid(unit))
            {
                ApplyEmptyState();
                return;
            }

            SelectUnit(unit);
        }

        private void HandlePortraitClicked(Unit unit)
        {
            if (!IsUnitValid(unit))
            {
                // A clicked card that cannot be shown leaves the previous readout standing rather than blanking the
                // card, and never asks the strip to select again - that call was the recursion.
                if (!IsUnitValid(_selectedUnit)) ApplyEmptyState();

                return;
            }

            SelectUnit(unit);
        }

        private void SelectUnit(Unit unit)
        {
            _selectedUnit = unit;
            _refreshTicker = 0f;
            ApplyUnitState(unit);
        }

        // Row buttons are bound individually as each row is generated — see
        // SquadTabUnitStatsController.StatsGrid.BuildStatRow. The previous BindSkillButtons /
        // BindSkillButton pair existed only to wire the eleven authored rows.

        // NOTE: the modal's close button and its serialized field are gone. It was removed from
        // SkillInfoModal by WorldHudPrefabSquadPanelPatch — the modal is a readout, and selecting another
        // row or clearing the selection already refreshes/hides it.

        private void ShowSkillInfoModal(UnitStatKey stat)
        {
            _activeSkillInfo = stat;
            if (skillInfoModalRoot != null) skillInfoModalRoot.SetActive(true);

            RefreshSkillInfoModal();
        }

        private void HideSkillInfoModal()
        {
            _activeSkillInfo = null;
            if (skillInfoModalRoot != null) skillInfoModalRoot.SetActive(false);
        }

        private void RefreshSkillInfoModal()
        {
            if (!_activeSkillInfo.HasValue) return;

            if (skillInfoModalRoot != null && !skillInfoModalRoot.activeSelf) skillInfoModalRoot.SetActive(true);

            var statKey = _activeSkillInfo.Value;
            SetText(skillInfoTitleText, statKey.ToString().ToUpperInvariant());

            var stats = ResolveUnitStats(_selectedUnit);
            if (stats == null)
            {
                SetText(skillInfoLevelText, "Level: -");
                SetText(skillInfoXpText, "XP: -");
                SetText(skillInfoHowToLevelText, GetHowToLevelText(statKey));
                SetText(skillInfoEffectsText, "Effects: No active unit stats available.");
                return;
            }

            if (!UnitStatCatalog.IsTrainable(statKey))
            {
                // Derived stat — no level, no XP, no progression curve. Reporting "Level: 1 / 100" here
                // would be a lie, which is exactly the confusion the derived/leveled split removes.
                SetText(skillInfoLevelText, "Derived stat");
                SetText(skillInfoXpText, "Not trained directly.");
                SetText(skillInfoHowToLevelText, GetHowToLevelText(statKey));
                SetText(skillInfoEffectsText, GetEffectsText(statKey, stats, _selectedUnit));
                return;
            }

            var level = stats.GetStatLevel(statKey);
            var currentXp = stats.GetStatExperience(statKey);
            var requiredXp = stats.GetStatExperienceRequiredForNextLevel(statKey);
            var totalXp = stats.GetTotalStatExperienceEarned(statKey);

            SetText(skillInfoLevelText, $"Level: {level} / {UnitStats.MaxSkillLevel}");
            SetText(
                skillInfoXpText,
                level >= UnitStats.MaxSkillLevel
                    ? $"XP: MAX   Total XP: {Mathf.RoundToInt(totalXp)}"
                    : $"XP: {currentXp:0.#} / {requiredXp:0.#}   Total XP: {Mathf.RoundToInt(totalXp)}");

            SetText(skillInfoHowToLevelText, GetHowToLevelText(statKey));
            SetText(skillInfoEffectsText, GetEffectsText(statKey, stats, _selectedUnit));
        }

        private static bool IsUnitValid(Unit unit)
        {
            return unit != null && unit.IsAlive;
        }

        private void ApplyUnitState(Unit unit)
        {
            if (unit == null)
            {
                ApplyEmptyState();
                return;
            }

            var stats = ResolveUnitStats(unit);
            var health = ResolveUnitHealth(unit);

            SetText(selectedNameText, unit.gameObject.name);

            SetText(
                healthText,
                health != null
                    ? $"Health: {Mathf.RoundToInt(health.CurrentHealth)} / {Mathf.RoundToInt(health.MaxHealth)}"
                    : "Health: -");

            // Rows are discovered from the prefab by name, so a stat authored into the prefab appears
            // here with no change to this file. Passing null to RefreshStatRows is the empty state, which
            // shows dashes rather than leaving the previous unit's numbers on screen.
            RefreshStatRows(stats);

            SetText(staminaText,
                stats != null
                    ? $"Stamina: {Mathf.RoundToInt(stats.Stamina)} / {Mathf.RoundToInt(stats.MaxStamina)}"
                    : "Stamina: -");

            RefreshSkillInfoModal();
        }

        private void ApplyEmptyState()
        {
            _selectedUnit = null;
            SetText(selectedNameText, "No Unit Selected");
            SetText(healthText, "Health: -");
            SetText(staminaText, "Stamina: -");

            // The authored rows are blanked through the same path the populated state uses, so there is no
            // separate list of stats to keep in step.
            RefreshStatRows(null);

            HideSkillInfoModal();
        }

        private static UnitStats ResolveUnitStats(Unit unit)
        {
            if (unit == null) return null;

            if (unit.Stats != null) return unit.Stats;

            var stats = unit.GetComponent<UnitStats>();
            if (stats == null) stats = unit.GetComponentInChildren<UnitStats>();

            if (stats == null) stats = unit.GetComponentInParent<UnitStats>();

            return stats;
        }

        private static UnitHealth ResolveUnitHealth(Unit unit)
        {
            if (unit == null) return null;

            if (unit.Health != null) return unit.Health;

            var health = unit.GetComponent<UnitHealth>();
            if (health == null) health = unit.GetComponentInChildren<UnitHealth>();

            if (health == null) health = unit.GetComponentInParent<UnitHealth>();

            return health;
        }

        /// <summary>
        ///     Explains how a stat is trained.
        /// </summary>
        /// <remarks>
        ///     The discard arm covers table rows only; a named stat still gets compiler coverage from
        ///     the named arms, and <c>UnitStatDefinitionTests</c> replaces that warning for rows.
        ///     <para>
        ///         PUBLIC so <c>WorldHudPrefabSquadPanelPatch</c> can seed the skill modal's preview text from
        ///         the same source the runtime uses. A copy of these strings in the patch would drift, and a
        ///         preview that lies about the layout is worse than no preview.
        ///     </para>
        /// </remarks>
        public static string GetHowToLevelText(UnitStatKey statKey)
        {
            return statKey switch
            {
                // ── Attributes: trained by living ────────────────────────────────────────────
                UnitStatKey.Strength =>
                    "How to level: Carry heavy loads, land weighted/unarmed hits, and complete weight-training reps.",
                UnitStatKey.Agility => "How to level: Sprint and maintain mobile movement.",
                UnitStatKey.Constitution => "How to level: Consume meals/vitamins and endure damage over time.",
                UnitStatKey.Endurance => "How to level: Stay physically exerted over time (long runs and strain).",
                UnitStatKey.Perception => "How to level: Spend time actively watching and spotting for threats.",

                // ── Skills: trained by doing the job ────────────────────────────────────────
                UnitStatKey.Shooting => "How to level: Land ranged hits on enemies.",
                UnitStatKey.Melee => "How to level: Land melee hits in close combat.",
                UnitStatKey.Medical => "How to level: Heal allies and recover health on units.",
                UnitStatKey.Engineering => "How to level: Place and build construction pieces.",
                UnitStatKey.Scavenging => "How to level: Search and loot containers in the world.",
                UnitStatKey.Stealth =>
                    "How to level: Stay unseen close to zombies or people. Crouching or crawling trains it faster.",
                UnitStatKey.Crafting => "How to level: Complete items at a crafting station.",
                UnitStatKey.Thieving =>
                    "How to level: Pick pockets, steal from containers and burgle houses. A success trains more than a failure.",
                UnitStatKey.Takedown =>
                    "How to level: Knock out or silently kill unaware targets from behind. A success trains more than a failure.",

                // ── Appended skills whose training system does not exist yet ────────────────
                UnitStatKey.Cooking => "Not yet trained: there is no food or cooking system.",
                UnitStatKey.Vigilance => "Not yet trained: guard duty is not an assignable job yet.",
                UnitStatKey.Negotiation => "Not yet trained: there is no trade system yet.",
                UnitStatKey.Mechanics => "How to level: Repair cars with a repair kit.",
                UnitStatKey.Leadership => "Not yet trained: there is no squad-size cap for it to raise.",

                // ── Appended vehicle skills ─────────────────────────────────────────────────
                UnitStatKey.Driving => "How to level: Drive vehicles at speed, keep clean high-speed runs.",
                UnitStatKey.Electrician => "How to level: Hotwire parked cars.",
                UnitStatKey.Smithing =>
                    "How to level: Fit armour plates to cars, or forge them once the Forge is available.",

                // ── Derived ────────────────────────────────────────────────────────────────
                UnitStatKey.Toughness => "Derived from Constitution — not trained directly.",
                _ => UnitStatCatalog.GetHowToLevel(statKey)
            };
        }

        /// <summary>
        ///     Describes what a stat currently does to gameplay.
        /// </summary>
        /// <remarks>
        ///     The discard arm covers table rows only, the same rule as <see cref="GetHowToLevelText" />.
        ///     Where an effect is declared but no system consumes it yet, the text says so rather than
        ///     implying the number does something.
        ///     <para>
        ///         PUBLIC so the prefab patch can seed the modal preview with real computed values by passing a
        ///         throwaway level-1 <see cref="UnitStats" />. <paramref name="unit" /> may be null; only the
        ///         Constitution arm reads it.
        ///     </para>
        /// </remarks>
        public static string GetEffectsText(UnitStatKey statKey, UnitStats stats, Unit unit)
        {
            return statKey switch
            {
                UnitStatKey.Strength =>
                    $"Effects: +{(stats.GetStrengthDamageMultiplier() - 1f) * 100f:0.#}% strength damage, +{stats.GetStrengthKnockbackChanceBonus() * 100f:0.#}% knockback chance.",
                UnitStatKey.Agility =>
                    $"Effects: +{(stats.GetAgilityMoveSpeedMultiplier() - 1f) * 100f:0.#}% move speed, +{stats.GetAgilityDodgeChance() * 100f:0.#}% dodge chance.",
                UnitStatKey.Constitution => unit?.Health != null
                    ? $"Effects: Boosts max-health scaling and resilience. Current max health: {Mathf.RoundToInt(unit.Health.MaxHealth)}."
                    : "Effects: Boosts max-health scaling and resilience.",
                UnitStatKey.Endurance =>
                    $"Effects: +{(stats.GetEnduranceStaminaMultiplier() - 1f) * 100f:0.#}% max stamina, +{(stats.GetEnduranceRegenMultiplier() - 1f) * 100f:0.#}% stamina regen.",
                UnitStatKey.Perception =>
                    $"Effects: +{(stats.GetPerceptionDetectionMultiplier() - 1f) * 100f:0.#}% detection range. No system consumes this yet.",

                UnitStatKey.Shooting =>
                    AppendSpecialityLine(
                        $"Effects: +{stats.ApplyShootingDamageScaling(100f) - 100f:0.#}% ranged damage, +{(stats.GetShootingEffectiveRangeMultiplier() - 1f) * 100f:0.#}% range, +{stats.GetShootingHitChanceBonus() * 100f:0.#}% hit chance.",
                        CombatSpecialityText.ForShooting(stats)),
                UnitStatKey.Melee =>
                    AppendSpecialityLine(
                        $"Effects: +{stats.ApplyMeleeDamageScaling(100f) - 100f:0.#}% melee damage, +{(stats.GetMeleeAttackSpeedMultiplier() - 1f) * 100f:0.#}% attack speed, +{stats.GetMeleeKnockbackChance() * 100f:0.#}% knockback chance.",
                        CombatSpecialityText.ForMelee(stats)),
                UnitStatKey.Medical =>
                    $"Effects: +{(stats.GetMedicalHealMultiplier() - 1f) * 100f:0.#}% healing output.",
                UnitStatKey.Engineering =>
                    $"Effects: +{(stats.GetEngineeringBuildSpeedMultiplier() - 1f) * 100f:0.#}% build speed.",
                UnitStatKey.Scavenging =>
                    $"Effects: +{(stats.GetScavengingLootMultiplier() - 1f) * 100f:0.#}% loot yield.",
                UnitStatKey.Stealth => GetStealthEffectsText(stats.GetStatLevel(UnitStatKey.Stealth)),
                UnitStatKey.Crafting =>
                    $"Effects: +{(stats.GetCraftingSpeedMultiplier() - 1f) * 100f:0.#}% craft speed, +{stats.GetCraftingQualityBonus() * 100f:0.#}% quality chance.",
                UnitStatKey.Thieving => GetThievingEffectsText(stats.GetStatLevel(UnitStatKey.Thieving)),
                UnitStatKey.Takedown => GetTakedownEffectsText(stats.GetStatLevel(UnitStatKey.Takedown)),

                UnitStatKey.Cooking =>
                    $"Effects: +{(stats.GetCookingNutritionMultiplier() - 1f) * 100f:0.#}% food nutrition, {stats.GetCookingPoisonResistance() * 100f:0.#}% food-poisoning resistance. No system consumes these yet.",
                UnitStatKey.Vigilance =>
                    $"Effects: +{(stats.GetVigilanceSpotRangeMultiplier() - 1f) * 100f:0.#}% sentry spot range. No system consumes this yet.",
                UnitStatKey.Negotiation =>
                    $"Effects: +{(stats.GetNegotiationStandingGainMultiplier() - 1f) * 100f:0.#}% faction standing gain, {(1f - stats.GetNegotiationPriceMultiplier()) * 100f:0.#}% better prices. No system consumes these yet.",
                UnitStatKey.Mechanics =>
                    GetMechanicsEffectsText(stats.GetStatLevel(UnitStatKey.Mechanics)),
                UnitStatKey.Leadership =>
                    $"Effects: +{stats.GetLeadershipSquadSizeBonus():0.#} squad capacity, +{(stats.GetLeadershipAuraRadiusMultiplier() - 1f) * 100f:0.#}% aura radius. No system consumes these yet.",
                UnitStatKey.Driving =>
                    GetDrivingEffectsText(stats.GetStatLevel(UnitStatKey.Driving)),
                UnitStatKey.Electrician =>
                    GetElectricianEffectsText(stats.GetStatLevel(UnitStatKey.Electrician)),
                UnitStatKey.Smithing =>
                    GetSmithingEffectsText(stats.GetStatLevel(UnitStatKey.Smithing)),

                UnitStatKey.Toughness =>
                    $"Effects: {stats.GetToughnessDamageReduction() * 100f:0.#}% incoming damage reduction, derived from Constitution.",
                _ => "Effects: " + UnitStatCatalog.GetBlurb(statKey)
            };
        }

        /// <summary>Appends the speciality line to a stat's effects text, keeping one line when there is none.</summary>
        private static string AppendSpecialityLine(string effects, string specialities)
        {
            return string.IsNullOrEmpty(specialities) ? effects : effects + "\n" + specialities;
        }

        private static string GetDrivingEffectsText(int drivingLevel)
        {
            var effects = DrivingSkillEffects.From(drivingLevel, DrivingTuningDefaults);
            return
                $"Effects: Top speed {effects.TopSpeedMultiplier * 100f:0.#}% · Handling {effects.HandlingMultiplier * 100f:0.#}% · " +
                $"Crash damage {effects.CrashDamageMultiplier * 100f:0.#}%";
        }

        private static string GetElectricianEffectsText(int electricianLevel)
        {
            var effects = HotwireSkillEffects.From(electricianLevel, DrivingTuningDefaults);
            return
                $"Effects: Hotwire {effects.HotwireSeconds:0.#} s · Alarm {effects.AlarmChance * 100f:0.#}%. " +
                "Hotwiring only — power stays under Mechanics.";
        }

        private static string GetMechanicsEffectsText(int mechanicsLevel)
        {
            var outcome = CarRepairRules.Resolve(mechanicsLevel, 0f, 100f, DrivingTuningDefaults);
            return
                $"Effects: Repair {outcome.Seconds:0.#} s · Restores {outcome.Restored:0.#}% of max health. " +
                "Power grid and turrets still use Mechanics.";
        }

        private static string GetSmithingEffectsText(int smithingLevel)
        {
            var outcome = CarArmourRules.ResolveFit(smithingLevel, DrivingTuningDefaults);
            return $"Effects: Fit an armour plate in {outcome.Seconds:0.#} s. Car armour only.";
        }

        private static void SetText(TextMeshProUGUI target, string value)
        {
            if (target != null) target.text = value;
        }
    }
}