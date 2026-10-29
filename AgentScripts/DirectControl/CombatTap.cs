// Play-test helper for the direct-control live check: appends every combat windup / resolve / blocked-hit / dodge
// event to artifacts/direct-control/play/combat-tap.txt. Start subscribes for the rest of this play session (the
// handlers live in this run_script assembly); Stop unsubscribes. Outside Assets on purpose (AGENTS.md 8).

using System;
using System.IO;
using UnityEngine;
using Zombera.Characters.DirectControl;
using Zombera.Core;

public static class CombatTap
{
    private const string Path = "artifacts/direct-control/play/combat-tap.txt";

    public static string Start()
    {
        var bus = CoreEventBus.Instance;
        if (bus == null) return "no CoreEventBus.Instance";

        bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
        bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        bus.Subscribe<UnitBlockedHitEvent>(OnBlocked);
        bus.Subscribe<UnitDodgedEvent>(OnDodged);
        Write("--- tap started frame=" + Time.frameCount);
        return "subscribed -> " + Path;
    }

    private static void OnWindup(CombatAttackWindupEvent e) =>
        Write("windup  attacker=" + Name(e.Attacker) + " defender=" + Name(e.Defender) + " style=" + e.AttackStyle +
              " enc=" + e.EncounterId);

    private static void OnResolved(CombatTickResolvedEvent e) =>
        Write("resolve attacker=" + Name(e.Attacker) + " defender=" + Name(e.Defender) + " hit=" + e.DidHit +
              " dodge=" + e.DidDefenderDodge + " dmg=" + e.Damage.ToString("0.0") + " p=" + e.HitChance01.ToString("0.00") +
              " enc=" + e.EncounterId);

    private static void OnBlocked(UnitBlockedHitEvent e) =>
        Write("BLOCKED defender=" + Name(e.Defender) + " attacker=" + Name(e.Attacker) + " dmgAfterBlock=" +
              e.DamageAfterBlock.ToString("0.0"));

    private static void OnDodged(UnitDodgedEvent e) =>
        Write("DODGED unit=" + Name(e.Unit) + " dir=" + e.Direction);

    private static string Name(Component c) => c != null ? c.name : "<null>";

    private static void Write(string line)
    {
        try { File.AppendAllText(Path, DateTime.Now.ToString("HH:mm:ss.fff") + " f" + Time.frameCount + " " + line + "\n"); }
        catch (Exception) { /* best effort */ }
    }
}
