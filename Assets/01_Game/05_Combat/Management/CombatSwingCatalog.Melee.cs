// Melee P1: the six class rows, their hit fractions, class and stamina cost.
// Kept out of CombatSwingCatalog.cs so that file stays under the 500-line limit.
using System;
using Zombera.Combat.Melee;

namespace Zombera.Combat
{
    public static partial class CombatSwingCatalog
    {
        /// <summary>Clip length of UAL_Converted/Sword_Heavy_A.anim (m_StopTime - m_StartTime).</summary>
        public const float SwordHeavyASeconds = 0.73333335f;

        /// <summary>Clip length of UAL_Converted/Sword_Heavy_B.anim.</summary>
        public const float SwordHeavyBSeconds = 0.5f;

        /// <summary>Clip length of UAL_Converted/Sword_Heavy_D.anim.</summary>
        public const float SwordHeavyDSeconds = 2.3333335f;

        /// <summary>
        ///     Appends the P1 melee rows. Blunt heavy is the only row whose Animator state
        ///     (Attack_Sword_HeavyD) does not exist yet, so it is flagged and kept out of any pool.
        /// </summary>
        private static CombatSwingRow[] AppendMeleeRows(CombatSwingRow[] baseline)
        {
            var rows = new CombatSwingRow[baseline.Length + 7];
            Array.Copy(baseline, rows, baseline.Length);

            rows[baseline.Length] = MeleeRow(CombatAttackStyle.SwordHeavyA, MeleeClass.Blade,
                "Attack_Sword_HeavyA", "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_A.anim",
                SwordHeavyASeconds, false);
            rows[baseline.Length + 1] = MeleeRow(CombatAttackStyle.SwordHeavyB, MeleeClass.Blade,
                "Attack_Sword_HeavyB", "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_B.anim",
                SwordHeavyBSeconds, false);
            rows[baseline.Length + 2] = MeleeRow(CombatAttackStyle.BluntLight, MeleeClass.Blunt,
                "Attack_Sword_HeavyA", "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_A.anim",
                SwordHeavyASeconds, false);
            rows[baseline.Length + 3] = MeleeRow(CombatAttackStyle.BluntHeavy, MeleeClass.Blunt,
                "Attack_Sword_HeavyD", "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_D.anim",
                SwordHeavyDSeconds, true);
            rows[baseline.Length + 4] = MeleeRow(CombatAttackStyle.ImprovisedLight, MeleeClass.Improvised,
                "Attack_SwordSlash", "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_A.anim",
                SwordLightASeconds, false);
            rows[baseline.Length + 5] = MeleeRow(CombatAttackStyle.ImprovisedHeavy, MeleeClass.Improvised,
                "Attack_Sword_LightB", "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_B.anim",
                SwordLightBSeconds, false);

            // R7 lance: no new animation. The on-foot poke reuses the existing Sword_Light_B stab row; only
            // the MeleeClass (and therefore the damage profile) is new. No Polearms skill exists: that id is
            // reserved by Combat Specialities, so the on-foot lance keeps paying Melee XP at the normal call site.
            rows[baseline.Length + 6] = MeleeRow(CombatAttackStyle.SwordLightB, MeleeClass.Lance,
                "Attack_Sword_LightB", "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_B.anim",
                SwordLightBSeconds, false);
            return rows;
        }

        private static CombatSwingRow MeleeRow(CombatAttackStyle style, MeleeClass meleeClass,
            string stateName, string clipPath, float clipSeconds, bool requiresNewState)
        {
            return new CombatSwingRow
            {
                AttackStyle = style,
                StateName = stateName,
                TriggerName = string.Empty,
                ClipPath = clipPath,
                ClipSeconds = clipSeconds,
                HitFraction = DefaultHitFraction,
                PreferredReactionArea = CombatReactionArea.Chest,
                PoolWeight = 0f,
                MeleeClass = meleeClass,
                StaminaCost = 0f,
                PlaybackSpeed = 1f,
                RequiresNewState = requiresNewState
            };
        }

        private static void ApplyRowData(CombatSwingRow[] rows)
        {
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] != null)
                    ConfigureRow(rows[i]);
        }

        private static void ConfigureRow(CombatSwingRow row)
        {
            // The lance row deliberately reuses SwordLightB's clip/state, so its class must be recognized
            // before the style switch would relabel it Blade. It is the only row created with Lance already set.
            if (row.MeleeClass == MeleeClass.Lance)
            {
                RowData(row, MeleeClass.Lance, 4f, 0.6154f);
                return;
            }

            switch (row.AttackStyle)
            {
                case CombatAttackStyle.Jab: RowData(row, MeleeClass.Unarmed, 3f, 0.2692f); break;
                case CombatAttackStyle.Cross: RowData(row, MeleeClass.Unarmed, 3f, 0.4000f); break;
                case CombatAttackStyle.Hook: RowData(row, MeleeClass.Unarmed, 3f, 0.5714f); break;
                case CombatAttackStyle.Uppercut: RowData(row, MeleeClass.Unarmed, 3f, 0.2813f); break;
                case CombatAttackStyle.Knee: RowData(row, MeleeClass.Unarmed, 3f, 0.3462f); break;
                case CombatAttackStyle.LowKick: RowData(row, MeleeClass.Unarmed, 3f, 0.2727f); break;
                case CombatAttackStyle.Combo: RowData(row, MeleeClass.Unarmed, 7f, 0.1324f, 0.3824f, 0.6618f); break;
                case CombatAttackStyle.SwordSlash: RowData(row, MeleeClass.Blade, 6f, 0.7273f); break;
                case CombatAttackStyle.SwordLightB: RowData(row, MeleeClass.Blade, 6f, 0.6154f); break;
                case CombatAttackStyle.SwordLightC: RowData(row, MeleeClass.Blade, 14f, 0.5385f); break;
                case CombatAttackStyle.SwordLightD: RowData(row, MeleeClass.Blade, 14f, 0.4500f); break;
                case CombatAttackStyle.SwordHeavyA: RowData(row, MeleeClass.Blade, 14f, 0.4500f); break;
                case CombatAttackStyle.SwordHeavyB: RowData(row, MeleeClass.Blade, 14f, 0.4500f); break;
                case CombatAttackStyle.BluntLight: RowData(row, MeleeClass.Blunt, 12f, 0.4500f); break;
                case CombatAttackStyle.BluntHeavy: RowData(row, MeleeClass.Blunt, 22f, 0.4500f); break;
                case CombatAttackStyle.ImprovisedLight: RowData(row, MeleeClass.Improvised, 4f, 0.7273f); break;
                case CombatAttackStyle.ImprovisedHeavy: RowData(row, MeleeClass.Improvised, 9f, 0.6154f); break;
                case CombatAttackStyle.ZombieBite: RowData(row, MeleeClass.Unarmed, 0f, 0.4500f); break;
                case CombatAttackStyle.ZombieScratch: RowData(row, MeleeClass.Unarmed, 0f, 0.4500f); break;
            }
        }

        /// <summary>Applies the P1 row data; the caller owns the row and the hit array is built once.</summary>
        private static void RowData(CombatSwingRow row, MeleeClass meleeClass, float staminaCost,
            float hit1, float hit2 = -1f, float hit3 = -1f, float hit4 = -1f)
        {
            row.MeleeClass = meleeClass;
            row.StaminaCost = staminaCost;
            row.PlaybackSpeed = row.PlaybackSpeed <= 0f ? 1f : row.PlaybackSpeed;
            row.HitFractions = Hits(hit1, hit2, hit3, hit4);
            row.HitFraction = row.HitFractions[0];
        }

        private static float[] Hits(float hit1, float hit2, float hit3, float hit4)
        {
            if (hit4 > 0f) return new[] { hit1, hit2, hit3, hit4 };
            if (hit3 > 0f) return new[] { hit1, hit2, hit3 };
            if (hit2 > 0f) return new[] { hit1, hit2 };
            return new[] { hit1 };
        }
    }
}
