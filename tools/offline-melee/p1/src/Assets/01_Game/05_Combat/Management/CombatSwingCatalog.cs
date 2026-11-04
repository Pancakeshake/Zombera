using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat.Melee;

namespace Zombera.Combat
{
    /// <summary>Attacker class as far as swing timing is concerned.</summary>
    public enum CombatSwingAttackerKind
    {
        ZombieBite,
        ZombieScratch,
        SurvivorUnarmed,
        PlayerUnarmed,
        PlayerSword
    }

    /// <summary>
    ///     The one place that decides which clip a swing plays and how long it lasts. Every number is a measured
    ///     clip length in artifacts/offline-combat/animation-timing.md §1A/§1C; the hit fraction is a tunable
    ///     placeholder because no measured clip carries a contact-frame event. F7 moves the presentation facts
    ///     (state, trigger, clip, reaction area, pool weight) into <see cref="CombatSwingRow" /> so the listener can
    ///     play exactly what the manager announced; <see cref="CombatSwingCatalogAsset" /> is the optional
    ///     Resources-backed override, and the constants below remain the shipped defaults.
    /// </summary>
    public static partial class CombatSwingCatalog
    {
        /// <summary>animation-timing.md §1A — Zombie_Bite.anim, 1.50 s.</summary>
        public const float ZombieBiteSeconds = 1.50f;

        /// <summary>animation-timing.md §1A — Zombie_Scratch.anim, 1.80 s.</summary>
        public const float ZombieScratchSeconds = 1.80f;

        /// <summary>Zombie_Hazmat.prefab:636 — Scratch 80% / Bite 20%.</summary>
        public const float ZombieAltAttackChance = 0.80f;

        /// <summary>animation-timing.md §1C — Armature_Melee_Hook.anim, 0.467 s (the unarmed minimum).</summary>
        public const float UnarmedMinimumSeconds = 0.467f;

        /// <summary>animation-timing.md §1C — Sword_Light_A.anim, 0.367 s (the only reachable link at 1.65 s).</summary>
        public const float SwordLightASeconds = 0.367f;

        /// <summary>animation-timing.md §1C — Sword_Light_B.anim, 0.433 s.</summary>
        public const float SwordLightBSeconds = 0.433f;

        /// <summary>animation-timing.md §1C — Sword_Light_C.anim, 0.867 s.</summary>
        public const float SwordLightCSeconds = 0.867f;

        /// <summary>animation-timing.md §1C — Sword_Light_D.anim, 1.667 s.</summary>
        public const float SwordLightDSeconds = 1.667f;

        /// <summary>Player.prefab:1139 — the sword chain only advances inside this window.</summary>
        public const float SwordComboWindowSeconds = 0.65f;

        /// <summary>Tunable until contact frames are measured from the clips (F7).</summary>
        public const float DefaultHitFraction = 0.45f;

        /// <summary>Player.prefab:1145-1202 — unarmed pool weights, total 11.20.</summary>
        public const float UnarmedWeightTotal = 11.20f;

        /// <summary>Controller this row's state lives on (data-consistency check only).</summary>
        public const string PlayerControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";

        /// <summary>Controller this row's state lives on (data-consistency check only).</summary>
        public const string ZombieControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";

        private static CombatSwingRow[] s_rows;
        private static CombatSwingCatalogAsset s_asset;
        private static HashSet<int> s_swingStateHashes;

        /// <summary>The serialized catalog rows, or the code defaults when no asset is present.</summary>
        public static CombatSwingRow[] Rows
        {
            get
            {
                if (s_rows != null) return s_rows;

                var asset = CombatSwingCatalogAsset.LoadFromResources();
                if (asset != null && asset.Rows.Length > 0)
                {
                    s_asset = asset;
                    s_rows = asset.Rows;
                }
                else
                {
                    s_rows = CreateDefaultRows();
                }

                return s_rows;
            }
        }

        /// <summary>Asset override for the zombie roll; falls back to the prefab constant.</summary>
        public static float AltAttackChance
        {
            get
            {
                _ = Rows;
                return s_asset != null ? s_asset.ZombieAltAttackChance : ZombieAltAttackChance;
            }
        }

        /// <summary>The row for an announced style, or null when the style has no row.</summary>
        public static CombatSwingRow FindRow(CombatAttackStyle style)
        {
            var rows = Rows;
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] != null && rows[i].AttackStyle == style)
                    return rows[i];

            return null;
        }

        /// <summary>
        ///     The reaction area for <paramref name="style" /> at the swing's projected hit time. This is the
        ///     removed listener helper's algorithm, moved into the catalog so the manager can resolve it from the
        ///     announced <c>HitAtSeconds</c> instead of registering one fixed area per style.
        /// </summary>
        public static CombatReactionArea ReactionAreaFor(CombatAttackStyle style, float projectedHitTimeSeconds)
        {
            var row = FindRow(style);
            if (row == null) return CombatReactionArea.Chest;

            return ResolveReactionAreaForHitTiming(row.PreferredReactionArea, row.FallbackReactionArea,
                row.TimedReactions, projectedHitTimeSeconds);
        }

        /// <summary>
        ///     Pure port of PlayerAnimationController's <c>ResolveReactionAreaForHitTiming</c>: start at the weighted
        ///     option's preferred area (<c>Default</c> means <c>Chest</c>), let the timeline's fallback override it,
        ///     then use the latest cue whose hit time is at or before the sample (0.1 ms tolerance). A cue whose area
        ///     is <c>Default</c> only advances the matched time; it does not overwrite the area.
        /// </summary>
        public static CombatReactionArea ResolveReactionAreaForHitTiming(
            CombatReactionArea preferredReactionArea, CombatReactionArea fallbackReactionArea,
            CombatReactionCue[] timedReactions, float projectedHitTimeSeconds)
        {
            var resolvedReactionArea = preferredReactionArea == CombatReactionArea.Default
                ? CombatReactionArea.Chest
                : preferredReactionArea;

            if (fallbackReactionArea != CombatReactionArea.Default)
                resolvedReactionArea = fallbackReactionArea;

            if (timedReactions == null || timedReactions.Length == 0) return resolvedReactionArea;

            var sampleTime = Mathf.Max(0f, projectedHitTimeSeconds);
            var bestReactionTime = float.NegativeInfinity;

            for (var i = 0; i < timedReactions.Length; i++)
            {
                var reactionCue = timedReactions[i];
                if (reactionCue == null) continue;

                var cueTime = Mathf.Max(0f, reactionCue.HitTimeSeconds);
                if (cueTime > sampleTime + 0.0001f || cueTime < bestReactionTime) continue;

                bestReactionTime = cueTime;
                if (reactionCue.ReactionArea != CombatReactionArea.Default)
                    resolvedReactionArea = reactionCue.ReactionArea;
            }

            return resolvedReactionArea;
        }

        /// <summary>The animator state for an announced style, or null when the style has no row.</summary>
        public static string StateNameFor(CombatAttackStyle style)
        {
            return FindRow(style)?.StateName;
        }

        /// <summary>True when <paramref name="stateHash" /> is one of the catalog's attack states.</summary>
        public static bool IsSwingStateHash(int stateHash)
        {
            if (s_swingStateHashes == null)
            {
                s_swingStateHashes = new HashSet<int>();
                var rows = Rows;
                for (var i = 0; i < rows.Length; i++)
                    if (rows[i] != null && !string.IsNullOrEmpty(rows[i].StateName))
                        s_swingStateHashes.Add(Animator.StringToHash(rows[i].StateName));
            }

            return s_swingStateHashes.Contains(stateHash);
        }

        /// <summary>Zombie_Hazmat.prefab:636 — one seeded roll per windup, Scratch at 80%.</summary>
        public static CombatAttackStyle SelectZombieStyle(float roll01)
        {
            return roll01 < AltAttackChance
                ? CombatAttackStyle.ZombieScratch
                : CombatAttackStyle.ZombieBite;
        }

        /// <summary>Player.prefab:1145-1202 — weighted unarmed pool, one seeded roll per windup.</summary>
        public static CombatAttackStyle SelectUnarmedStyle(float roll01)
        {
            var rows = Rows;
            var total = 0f;
            for (var i = 0; i < rows.Length; i++)
                if (IsUnarmed(rows[i])) total += rows[i].PoolWeight;

            if (total <= 0f) return CombatAttackStyle.Combo;

            var target = Mathf.Clamp01(roll01) * total;
            var cumulative = 0f;
            for (var i = 0; i < rows.Length; i++)
            {
                if (!IsUnarmed(rows[i])) continue;
                cumulative += rows[i].PoolWeight;
                if (target < cumulative) return rows[i].AttackStyle;
            }

            return CombatAttackStyle.Combo;
        }

        /// <summary>Link 0 at the shipped 1.65 s cadence; the listener advances only inside the 0.65 s window.</summary>
        public static CombatAttackStyle SwordStyleForLink(int linkIndex)
        {
            return linkIndex switch
            {
                1 => CombatAttackStyle.SwordLightB,
                2 => CombatAttackStyle.SwordLightC,
                3 => CombatAttackStyle.SwordLightD,
                _ => CombatAttackStyle.SwordSlash
            };
        }

        public static CombatSwingAttackerKind ZombieKindFor(CombatAttackStyle style)
        {
            return style == CombatAttackStyle.ZombieScratch
                ? CombatSwingAttackerKind.ZombieScratch
                : CombatSwingAttackerKind.ZombieBite;
        }

        /// <summary>
        ///     The P1 entry point: the row's ordered hit list when it has one, otherwise the default
        ///     fraction. PlaybackSpeed scales the clip length.
        /// </summary>
        public static CombatSwingProfile For(CombatSwingAttackerKind kind, CombatAttackStyle style)
        {
            var row = FindRow(style);
            var seconds = SecondsFor(kind, style);
            if (row == null) return new CombatSwingProfile(seconds, DefaultHitFraction, style);

            if (row.PlaybackSpeed > 0.01f) seconds /= row.PlaybackSpeed;
            if (row.HitFractions != null && row.HitFractions.Length > 0)
                return new CombatSwingProfile(seconds, style, row.HitFractions);

            return new CombatSwingProfile(seconds, DefaultHitFraction, style);
        }

        /// <summary>
        ///     Legacy single-hit overload: the manager's serialized tunable still wins, so every
        ///     pre-P1 caller is unchanged. P2 moves the callers onto the row-driven overload above.
        /// </summary>
        public static CombatSwingProfile For(CombatSwingAttackerKind kind, CombatAttackStyle style,
            float hitFraction)
        {
            var row = FindRow(style);
            var seconds = SecondsFor(kind, style);
            if (row != null && row.PlaybackSpeed > 0.01f) seconds /= row.PlaybackSpeed;
            return new CombatSwingProfile(seconds, hitFraction, style);
        }

        /// <summary>The measured clip length for this attacker kind and announced style.</summary>
        public static float SecondsFor(CombatSwingAttackerKind kind, CombatAttackStyle style)
        {
            var row = FindRow(style);
            if (row != null && row.ClipSeconds > 0f) return row.ClipSeconds;

            return kind switch
            {
                CombatSwingAttackerKind.ZombieBite => ZombieBiteSeconds,
                CombatSwingAttackerKind.ZombieScratch => ZombieScratchSeconds,
                CombatSwingAttackerKind.PlayerSword => SwordSeconds(style),
                _ => UnarmedSeconds(style)
            };
        }

        /// <summary>
        ///     Builds the shipped defaults: the 13 pre-P1 rows plus the six melee class rows. The baseline
        ///     values are migrated unchanged; the P1 row data (class, stamina, hit fractions) is applied in
        ///     <c>CombatSwingCatalog.Melee.cs</c> so this file stays under the 500-line limit.
        /// </summary>
        public static CombatSwingRow[] CreateDefaultRows()
        {
            var rows = AppendMeleeRows(CreateBaselineRows());
            ApplyRowData(rows);
            return rows;
        }

        private static CombatSwingRow[] CreateBaselineRows()
        {
            return new[]
            {
                Row(CombatAttackStyle.Jab, "Attack_Jab", "AttackJabTrigger",
                    "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Jab.anim", 0.867f,
                    CombatReactionArea.Chest, 3.00f),
                Row(CombatAttackStyle.Cross, "Attack_Cross", "AttackCrossTrigger",
                    "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Cross.anim", 1.000f,
                    CombatReactionArea.Head, 2.25f),
                WithTimeline(Row(CombatAttackStyle.Hook, "Attack_Hook", "AttackHookTrigger",
                        "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Hook.anim", 0.467f,
                        CombatReactionArea.ShoulderRight, 1.75f),
                    CombatReactionArea.Chest, Cue(0.08f, CombatReactionArea.Chest)),
                WithTimeline(Row(CombatAttackStyle.Uppercut, "Attack_Uppercut", "AttackUppercutTrigger",
                        "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Uppercut.anim", 1.067f,
                        CombatReactionArea.Head, 1.35f),
                    CombatReactionArea.Head, Cue(0.10f, CombatReactionArea.Head)),
                Row(CombatAttackStyle.Knee, "Attack_Knee", "AttackKneeTrigger",
                    "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Knee.anim", 0.867f,
                    CombatReactionArea.Stomach, 1.10f),
                WithTimeline(Row(CombatAttackStyle.LowKick, "Attack_LowKick", "AttackLowKickTrigger",
                        "Assets/02_Shared/Animations/Players/Combat/Armature_Kick.anim", 1.100f,
                        CombatReactionArea.Head, 0.80f),
                    CombatReactionArea.Head, Cue(0.11f, CombatReactionArea.Head)),
                WithTimeline(Row(CombatAttackStyle.Combo, "Attack_Combo", "AttackComboTrigger",
                        "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Combo.anim", 2.267f,
                        CombatReactionArea.Chest, 0.95f),
                    CombatReactionArea.Chest,
                    Cue(0.14f, CombatReactionArea.Chest),
                    Cue(1.04f, CombatReactionArea.Chest),
                    Cue(1.17f, CombatReactionArea.Head)),
                Row(CombatAttackStyle.SwordSlash, "Attack_SwordSlash", "AttackSwordSlashTrigger",
                    "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_A.anim", 0.367f,
                    CombatReactionArea.Chest, 1.00f),
                Row(CombatAttackStyle.SwordLightB, "Attack_Sword_LightB", string.Empty,
                    "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_B.anim", 0.433f,
                    CombatReactionArea.Chest, 0f),
                Row(CombatAttackStyle.SwordLightC, "Attack_Sword_LightC", string.Empty,
                    "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_C.anim", 0.867f,
                    CombatReactionArea.Chest, 0f),
                Row(CombatAttackStyle.SwordLightD, "Attack_Sword_LightD", string.Empty,
                    "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_D.anim", 1.667f,
                    CombatReactionArea.Chest, 0f),
                Row(CombatAttackStyle.ZombieBite, "Attack", "AttackTrigger",
                    "Assets/02_Shared/Animations/UAL_Converted/Zombie_Bite.anim", 1.500f,
                    CombatReactionArea.Chest, 0.20f),
                Row(CombatAttackStyle.ZombieScratch, "AttackAlt", "AltAttackTrigger",
                    "Assets/02_Shared/Animations/UAL_Converted/Zombie_Scratch.anim", 1.800f,
                    CombatReactionArea.Chest, 0.80f)
            };
        }

        private static CombatSwingRow Row(CombatAttackStyle style, string stateName, string triggerName,
            string clipPath, float clipSeconds, CombatReactionArea preferredReactionArea, float poolWeight)
        {
            return new CombatSwingRow
            {
                AttackStyle = style,
                StateName = stateName,
                TriggerName = triggerName,
                ClipPath = clipPath,
                ClipSeconds = clipSeconds,
                HitFraction = DefaultHitFraction,
                PreferredReactionArea = preferredReactionArea,
                PoolWeight = poolWeight
            };
        }

        private static CombatSwingRow WithTimeline(CombatSwingRow row, CombatReactionArea fallbackReactionArea,
            params CombatReactionCue[] timedReactions)
        {
            row.FallbackReactionArea = fallbackReactionArea;
            row.TimedReactions = timedReactions ?? Array.Empty<CombatReactionCue>();
            return row;
        }

        private static CombatReactionCue Cue(float hitTimeSeconds, CombatReactionArea reactionArea)
        {
            return new CombatReactionCue
            {
                HitTimeSeconds = hitTimeSeconds,
                ReactionArea = reactionArea
            };
        }

        private static bool IsUnarmed(CombatSwingRow row)
        {
            if (row == null || row.PoolWeight <= 0f) return false;

            return row.AttackStyle is CombatAttackStyle.Jab or CombatAttackStyle.Cross
                or CombatAttackStyle.Hook or CombatAttackStyle.Uppercut or CombatAttackStyle.Knee
                or CombatAttackStyle.LowKick or CombatAttackStyle.Combo;
        }

        /// <summary>Per-style lengths from the unarmed pool; Unknown falls back to its minimum (Hook).</summary>
        private static float UnarmedSeconds(CombatAttackStyle style)
        {
            return style switch
            {
                CombatAttackStyle.Jab => 0.867f,
                CombatAttackStyle.Cross => 1.000f,
                CombatAttackStyle.Hook => 0.467f,
                CombatAttackStyle.Uppercut => 1.067f,
                CombatAttackStyle.Knee => 0.867f,
                CombatAttackStyle.LowKick => 1.100f,
                CombatAttackStyle.Combo => 2.267f,
                _ => UnarmedMinimumSeconds
            };
        }

        private static float SwordSeconds(CombatAttackStyle style)
        {
            return style switch
            {
                CombatAttackStyle.SwordLightB => SwordLightBSeconds,
                CombatAttackStyle.SwordLightC => SwordLightCSeconds,
                CombatAttackStyle.SwordLightD => SwordLightDSeconds,
                _ => SwordLightASeconds
            };
        }
    }

    /// <summary>
    ///     One attack style's presentation facts. Combines the timing the manager announces with the state,
    ///     trigger, clip, reaction-area timeline and pool weight the listener previously kept in its own prefab
    ///     table. The preferred area and cue values are copied from Player.prefab's weighted options and
    ///     attackReactionTimelines.
    /// </summary>
    [Serializable]
    public sealed class CombatSwingRow
    {
        public CombatAttackStyle AttackStyle = CombatAttackStyle.Unknown;
        public string StateName = string.Empty;
        public string TriggerName = string.Empty;
        public string ClipPath = string.Empty;
        public float ClipSeconds;
        public float HitFraction = CombatSwingCatalog.DefaultHitFraction;

        /// <summary>Ordered contact fractions, strictly increasing and in (0,1); hit 1 mirrors HitFraction.</summary>
        public float[] HitFractions = Array.Empty<float>();

        /// <summary>PLAN §1 class row this style belongs to; Unarmed for the pre-P1 unarmed/zombie rows.</summary>
        public MeleeClass MeleeClass = MeleeClass.Unarmed;

        /// <summary>Stamina drained by one swing before the Strength multiplier (PLAN §1).</summary>
        public float StaminaCost;

        /// <summary>Reserved retiming factor (PLAN §2: default 1, no m_SpeedParameter edit in v1).</summary>
        public float PlaybackSpeed = 1f;

        /// <summary>True when the state does not exist in Player_Default.controller yet (P4 authors it).</summary>
        public bool RequiresNewState;

        /// <summary>weightedAttackOptions' preferredReactionArea: the helper's starting value.</summary>
        public CombatReactionArea PreferredReactionArea = CombatReactionArea.Chest;

        /// <summary>attackReactionTimelines' fallbackReactionArea; Default means the preferred area stands.</summary>
        public CombatReactionArea FallbackReactionArea = CombatReactionArea.Default;

        /// <summary>attackReactionTimelines' ordered timedReactions.</summary>
        public CombatReactionCue[] TimedReactions = Array.Empty<CombatReactionCue>();

        public float PoolWeight;
    }

    /// <summary>One hit-time reaction cue: at or after this time, use this defender reaction area.</summary>
    [Serializable]
    public sealed class CombatReactionCue
    {
        public float HitTimeSeconds;
        public CombatReactionArea ReactionArea = CombatReactionArea.Chest;
    }

    /// <summary>One entry of a serialized weighted attack pool.</summary>
    public readonly struct CombatSwingWeight
    {
        public readonly CombatAttackStyle Style;
        public readonly float Weight;

        public CombatSwingWeight(CombatAttackStyle style, float weight)
        {
            Style = style;
            Weight = weight;
        }
    }

}
