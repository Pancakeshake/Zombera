// RoundGate.cs - the P6 round state machine as pure decisions, shared by the probe and the offline test.
// No UnityEngine, no UnityEditor: the probe calls it for every request/foreign-tick/timeout decision, and
// tools/offline-melee/p6 links this same file so the rules are exercised without Unity.
public static class RoundGate
{
    // Deadline = the requested swing's own length + this margin. The zombie's real swings are 1.50 s (Bite)
    // and 1.80 s (Scratch) per CombatSwingCatalog, contact at 0.45 s; 0.50 s is five tenths, > one 60 Hz
    // frame and > the 0.10 s post-tick settle. See limits.md row 14.
    public const float TimeoutMarginSeconds = 0.50f;
    public const float WaitForClearMaxSeconds = 2.0f;

    /// <summary>The swing under test may only be requested while the attacker owns no swing.</summary>
    public static bool CanRequest(bool swinging) => !swinging;

    /// <summary>The per-round deadline, derived from the windup's own SwingSeconds.</summary>
    public static float Deadline(float requestedAt, float swingSeconds)
    {
        var length = swingSeconds > 0.05f ? swingSeconds : 0.05f;
        return requestedAt + length + TimeoutMarginSeconds;
    }

    /// <summary>Only an accepted, unfinished round can time out.</summary>
    public static bool TimedOut(float now, float deadline, bool accepted, bool finalised)
    {
        return accepted && !finalised && now > deadline;
    }

    /// <summary>
    ///     A tick counts only when a round is open AND its own request was accepted AND it is not already
    ///     finalised. Anything else is foreign: the first run counted exactly these as evidence.
    /// </summary>
    public static bool IsForeignTick(bool roundOpen, bool requestAccepted, bool finalised)
    {
        return !roundOpen || !requestAccepted || finalised;
    }

    /// <summary>
    ///     p9 ownership rule: a tick is this round's swing only on the same route. The probe's own
    ///     TryRequestSwing publishes EncounterId 0; an encounter route publishes a real id (> 0), so a foreign
    ///     encounter tick on the same pair is still foreign. int.MinValue means the windup was not captured
    ///     (the probe cannot prove the route), and then this clause does not add a foreign verdict.
    /// </summary>
    public static bool IsForeignEncounter(int windupEncounterId, int tickEncounterId)
    {
        return windupEncounterId != int.MinValue && tickEncounterId != windupEncounterId;
    }

    /// <summary>Names the refusal gate from the public signals the probe can read.</summary>
    public static string Refusal(bool swinging, bool permitted, float zombieStamina)
    {
        if (swinging) return "swing-clock";
        if (!permitted) return "permission";
        return "stamina-or-other(zombieStamina=" + zombieStamina.ToString("0.000",
            System.Globalization.CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>
    ///     A refusal for a missing/dead attacker is not a scenario attempt: the attacker was unavailable, so
    ///     the round proves nothing and must not spend one of the bounded attempts. Every other refusal does.
    /// </summary>
    public static bool SpendsAttempt(string refusalReason)
    {
        return !string.Equals(refusalReason, "attacker-dead", System.StringComparison.Ordinal);
    }
}
