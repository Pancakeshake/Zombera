// Scope: applies a rolled PersonSkillBlock to the live stat store.
using Zombera.Core.Population;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        /// <summary>
        ///     Copies a person roll onto this unit at 0 XP. Keys the catalog does not train (a reserved id such as
        ///     Chemistry 46) are skipped, and skill levels are capped at <see cref="PersonSkills.MaxSpecialtyLevel" />.
        /// </summary>
        public void ApplyPersonBlock(PersonSkillBlock block)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                var level = block[spec.Key];
                if (level == 0) continue;

                var key = (UnitStatKey)spec.Key;
                if (!UnitStatCatalog.IsTrainable(key)) continue;

                if (spec.Tier == PersonStatTier.Skill && level > PersonSkills.MaxSpecialtyLevel)
                    level = PersonSkills.MaxSpecialtyLevel;

                SetStatProgress(key, level, 0f);
            }
        }
    }
}
