// Body effects: the weight / hunger / thirst multipliers the body service pushes onto the readers.
using Zombera.Needs;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        // All-ones until a body service calls SetBodyEffects, so a unit with no body keeps every
        // number it had before the needs system existed.
        private BodyEffects _bodyEffects = BodyEffects.For(null);

        /// <summary>The multipliers currently applied to this unit's readers.</summary>
        public BodyEffects CurrentBodyEffects => _bodyEffects;

        /// <summary>False when the body is starving or close to it; checked by sprint and recovery.</summary>
        public bool BodyAllowsSprint => _bodyEffects.AllowSprint;

        /// <summary>False when the body cannot recover naturally. Medical and item healing ignore it.</summary>
        public bool BodyAllowsHealing => _bodyEffects.AllowHealing;

        public float GetBodyStrengthMultiplier()
        {
            return _bodyEffects.StrengthMul;
        }

        public float GetBodyWorkSpeedMultiplier()
        {
            return _bodyEffects.WorkMul;
        }

        public float GetBodyMaxHealthMultiplier()
        {
            return _bodyEffects.MaxHealthMul;
        }

        /// <summary>
        ///     Stores the effects and re-derives max health from <c>MaxHealthMul</c>. Every other reader
        ///     picks the stored copy up at the point of read, so no cached value has to be invalidated.
        /// </summary>
        public void SetBodyEffects(in BodyEffects effects)
        {
            _bodyEffects = effects;
            ApplyAllHealthBonuses(false);
        }
    }
}
