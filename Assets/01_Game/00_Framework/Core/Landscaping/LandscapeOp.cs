// Landscape operation kind and its per-pass parameters.
namespace Zombera.Landscaping
{
    public enum LandscapeOp
    {
        Raise,
        Lower,
        Flatten,
        Smooth,
    }

    /// <summary>
    /// One op pass. TargetHeight NaN means "auto" (flatten only); Strength is clamped to 0..1.
    /// </summary>
    public readonly struct OpParams
    {
        public readonly float Amount;
        public readonly float TargetHeight;
        public readonly float Strength;

        public OpParams(float amount, float targetHeight, float strength)
        {
            Amount = amount;
            TargetHeight = targetHeight;
            Strength = strength < 0f ? 0f : (strength > 1f ? 1f : strength);
        }

        public bool HasTarget => !float.IsNaN(TargetHeight);

        public static OpParams Raise(float amountMeters)
        {
            return new OpParams(amountMeters, float.NaN, 1f);
        }

        public static OpParams Lower(float amountMeters)
        {
            return new OpParams(amountMeters, float.NaN, 1f);
        }

        public static OpParams Flatten(float targetHeight)
        {
            return new OpParams(0f, targetHeight, 1f);
        }

        public static OpParams FlattenAuto()
        {
            return new OpParams(0f, float.NaN, 1f);
        }

        public static OpParams Smooth(float strength)
        {
            return new OpParams(0f, float.NaN, strength);
        }
    }
}
