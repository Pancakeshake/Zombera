// P9SwingGate.cs - the P9 probe's pure ownership and damage-match rules. No UnityEngine, so the same
// decisions are exercised offline without Unity. The probe's own request is the manager's DIRECT route:
// TryRequestSwing publishes its windup and its tick with EncounterId == 0. An encounter's tick carries a
// real encounter id (> 0), so it can never be mistaken for the probe's swing even when the pair matches.
public static class P9SwingGate
{
    /// <summary>
    ///     A tick is this swing's own only when the request was accepted, the swing is still open, the
    ///     tick names the same attacker and defender, AND it belongs to the same route (windup encounter
    ///     id == tick encounter id). The last clause is what makes a foreign encounter tick foreign.
    /// </summary>
    public static bool IsOwnTick(bool accepted, bool finalised, int swingEncounterId, int tickEncounterId,
        int swingAttackerId, int tickAttackerId, int swingDefenderId, int tickDefenderId)
    {
        if (!accepted || finalised) return false;
        if (tickAttackerId != swingAttackerId || tickDefenderId != swingDefenderId) return false;
        return tickEncounterId == swingEncounterId;
    }

    /// <summary>The health read at the counted tick must equal the swing's own counted damage.</summary>
    public static bool HealthMatchesTick(float healthDelta, float countedDamage, float tolerance = 0.0001f)
    {
        var diff = healthDelta - countedDamage;
        return diff <= tolerance && diff >= -tolerance;
    }
}
