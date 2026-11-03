// Scope: whether a body may be carried and how fast the carrier moves.
namespace Zombera.Prison
{
    /// <summary>Pure carry checks and speed math.</summary>
    public static class CarryRules
    {
        /// <summary>Only a live human who is knocked out or tied may be carried.</summary>
        public static bool CanCarry(bool targetAlive, bool targetHuman, bool targetKnockedOut, bool targetTied)
        {
            return targetAlive && targetHuman && (targetKnockedOut || targetTied);
        }

        /// <summary>Carry speed multiplier, scaled down and floored when the body puts the carrier over their limit.</summary>
        public static float CarrySpeedFactor(float carriedKg, float limitKg, PrisonTuning t)
        {
            if (limitKg <= 0f)
            {
                return t.CarryMinSpeedFactor;
            }

            var total = carriedKg + t.BodyKg;
            if (total <= limitKg)
            {
                return t.CarrySpeedFactor;
            }

            var scaled = t.CarrySpeedFactor * limitKg / total;
            return scaled < t.CarryMinSpeedFactor ? t.CarryMinSpeedFactor : scaled;
        }
    }
}
