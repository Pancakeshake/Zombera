namespace Zombera.ContactFrames
{
    /// <summary>
    /// The hand-authored comparison values. Source: <c>Assets/Player.prefab</c> lines 1203-1227,
    /// <c>attackReactionTimelines</c>. Unity serialises <c>CombatAttackStyle</c> by integer, so the YAML rows
    /// map as 7 = Combo, 3 = Hook, 4 = Uppercut, 6 = LowKick. The other nine styles have no authored entry.
    /// Combo has three reactions (0.14 / 1.04 / 1.17); the last is used because the analysis rule for Combo is
    /// the last strike. These are reaction timings, not measured contact frames - they are the values under test.
    /// </summary>
    public static class AuthoredHitTimes
    {
        public static bool TryGet(string style, out double seconds)
        {
            switch (style)
            {
                case "Combo":
                    seconds = 1.17;
                    return true;
                case "Hook":
                    seconds = 0.08;
                    return true;
                case "Uppercut":
                    seconds = 0.10;
                    return true;
                case "LowKick":
                    seconds = 0.11;
                    return true;
                default:
                    seconds = 0;
                    return false;
            }
        }
    }
}
