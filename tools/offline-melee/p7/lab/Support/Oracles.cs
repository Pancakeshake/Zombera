// The oracle: "one attack per swing, landing in the swing".
//
//   O1 swing rate      consecutive resolved attacks by a unit are >= swing(unit) - dt apart
//   O2 swing presence  every resolved attack lies inside a swing that started at most swing(unit) earlier
//   O3 one swing       no unit has two swings open at once
//   O4 hitch           after a hitch frame no unit resolves more than one attack per swing
//   O5 pair dedupe     TryStartEncounter(a,b) then (b,a) leaves ONE encounter
//   O6 time scale      attack counts at timeScale 0.5/1/2 agree within ±1 in scaled time

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.OfflineCombat
{
    public sealed class OracleCheck
    {
        public string Oracle;
        public bool Pass = true;
        public string FirstFailure;
        public string Summary = string.Empty;

        public void Fail(string message)
        {
            if (!Pass) return;
            Pass = false;
            FirstFailure = message;
        }
    }

    public static class Oracles
    {
        public static OracleCheck O1(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O1" };
            var tightestMargin = double.MaxValue;
            var tightestText = "no consecutive attacks";

            foreach (var run in runs)
            {
                foreach (var unit in run.Units)
                {
                    var attacks = AttacksOf(run, unit);
                    if (attacks.Count < 2) continue;

                    var kind = CombatRecorder.KindOf(unit);
                    var fallbackSwing = SwingTable.For(kind);
                    if (fallbackSwing <= 0f) continue; // no swing exists; O2 owns that failure
                    var swings = SwingsOf(run, unit);

                    for (var i = 1; i < attacks.Count; i++)
                    {
                        var previous = attacks[i - 1];
                        var current = attacks[i];
                        var previousWindup = FindWindup(previous, swings);
                        var currentWindup = FindWindup(current, swings);

                        // Two resolved hits of the SAME announced swing are not a swing-rate violation: the
                        // per-swing hit-count check (O4) owns that, and the swing clock still prevents a second
                        // swing from opening before this one ends.
                        if (SameSwing(previousWindup, currentWindup)) continue;

#if HITS_VARIANT
                        // Combo publishes three resolves per swing; O4 owns that count. A Combo pair is not a
                        // swing-rate comparison because its two contacts can straddle two swing starts.
                        if (StyleOf(previousWindup) == nameof(CombatAttackStyle.Combo)
                            || StyleOf(currentWindup) == nameof(CombatAttackStyle.Combo)) continue;
#endif

                        var allowed = AllowedGap(previousWindup, currentWindup, kind, fallbackSwing,
                            current.ScaledDelta);
                        var gap = current.Time - previous.Time;
                        var margin = gap - allowed;

                        if (margin < tightestMargin)
                        {
                            tightestMargin = margin;
                            tightestText =
                                $"min gap {gap:0.000}s vs allowed {allowed:0.000}s ({unit.name}, t={current.Time:0.000}s)";
                        }

                        if (margin >= -1e-4) continue;

                        check.Fail(
                            $"O1 swing rate VIOLATED: {run.Label} unit={unit.name} kind={SwingTable.Name(kind)} " +
                            $"route={current.Route} encounter={current.EncounterId} firstViolatingFrame={current.Frame} " +
                            $"firstViolatingTime={current.Time:0.000}s previousAttack={previous.Time:0.000}s " +
                            $"observedGap={gap:0.000}s allowedGap={allowed:0.000}s " +
                            $"(prevStyle={StyleOf(previousWindup)} currStyle={StyleOf(currentWindup)} dt={current.ScaledDelta:0.000}s) " +
                            $"seed={run.Seed}");
                    }
                }
            }

            check.Summary = tightestText;
            return check;
        }

        public static OracleCheck O2(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O2" };
            var total = 0;
            var inside = 0;
            var worstRate = string.Empty;
            var worstRateValue = double.MinValue;

            foreach (var run in runs)
            {
                foreach (var unit in run.Units)
                {
                    var attacks = AttacksOf(run, unit);
                    if (attacks.Count == 0) continue;

                    var swing = SwingTable.For(CombatRecorder.KindOf(unit));
                    var swings = SwingsOf(run, unit);
                    total += attacks.Count;

                    for (var i = 0; i < attacks.Count; i++)
                    {
                        var attack = attacks[i];
                        var windup = FindWindup(attack, swings);
                        if (windup.HasValue && IsInsideAnnouncedSwing(attack.Time, windup.Value))
                        {
                            inside++;
                            continue;
                        }

                        var observed = NearestSwingGap(attack.Time, swings);
                        var perSecond = attacks.Count / run.DurationSeconds;
                        if (perSecond > worstRateValue)
                        {
                            worstRateValue = perSecond;
                            worstRate = $"worst {perSecond:0.00} attacks/s vs {AllowedRate(swing):0.00}/s allowed";
                        }

                        check.Fail(
                            $"O2 swing presence VIOLATED: {run.Label} unit={unit.name} kind={SwingTable.Name(CombatRecorder.KindOf(unit))} " +
                            $"route={attack.Route} encounter={attack.EncounterId} firstViolatingFrame={attack.Frame} " +
                            $"firstViolatingTime={attack.Time:0.000}s previousAttack={(i > 0 ? attacks[i - 1].Time.ToString("0.000") + "s" : "none")} " +
                            $"observedGap={(observed.HasValue ? observed.Value.ToString("0.000") + "s" : "no swing at all")} " +
                            $"allowedGap={(windup.HasValue ? AnnouncedSwing(windup.Value, CombatRecorder.KindOf(unit)) : swing):0.000}s " +
                            $"seed={run.Seed}");
                    }
                }
            }

            check.Summary = total == 0
                ? "no attacks recorded"
                : $"{inside}/{total} attacks inside a swing" + (worstRate.Length > 0 ? $"; {worstRate}" : string.Empty);
            return check;
        }

        public static OracleCheck O3(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O3" };
            var tightest = double.MaxValue;
            var tightestText = "fewer than two swings on every unit";

            foreach (var run in runs)
            {
                foreach (var unit in run.Units)
                {
                    var kind = CombatRecorder.KindOf(unit);
                    var fallbackSwing = SwingTable.For(kind);
                    if (fallbackSwing <= 0f) continue;

                    var swings = SwingsOf(run, unit);
                    for (var i = 1; i < swings.Count; i++)
                    {
                        // The next swing may not start until the PREVIOUS announced clip has finished.
                        var swing = AnnouncedSwing(swings[i - 1], kind);
                        var gap = swings[i].Time - swings[i - 1].Time;
                        if (gap < tightest)
                        {
                            tightest = gap;
                            tightestText = $"min swing gap {gap:0.000}s vs swing {swing:0.000}s ({unit.name})";
                        }

                        if (gap >= swing - 1e-4) continue;

                        check.Fail(
                            $"O3 one swing at a time VIOLATED: {run.Label} unit={unit.name} kind={SwingTable.Name(kind)} " +
                            $"route=Encounter encounter={swings[i].EncounterId} firstViolatingFrame={swings[i].Frame} " +
                            $"firstViolatingTime={swings[i].Time:0.000}s previousSwing={swings[i - 1].Time:0.000}s " +
                            $"observedGap={gap:0.000}s allowedGap={swing:0.000}s " +
                            $"previousStyle={swings[i - 1].AttackStyle} seed={run.Seed}");
                    }
                }
            }

            check.Summary = tightestText;
            return check;
        }

        public static OracleCheck O4(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O4" };
            var hitchFrames = 0;

            foreach (var run in runs)
            {
                if (run.ProfileName != "hitch") continue;

                foreach (var unit in run.Units)
                {
                    var swing = SwingTable.For(CombatRecorder.KindOf(unit));
                    if (swing <= 0f) continue;

                    var attacks = AttacksOf(run, unit);
                    var swings = SwingsOf(run, unit);
                    for (var i = 0; i < attacks.Count; i++)
                    {
                        if (attacks[i].ScaledDelta <= 0.25f) continue;
                        hitchFrames++;

                        var windowStart = attacks[i].Time;
                        var inWindow = 0;
                        var firstInWindow = default(RecordedAttack);
                        var secondInWindow = default(RecordedAttack);
                        for (var j = 0; j < attacks.Count; j++)
                        {
                            if (attacks[j].Time < windowStart || attacks[j].Time > windowStart + swing) continue;
                            if (inWindow == 0) firstInWindow = attacks[j];
                            if (inWindow == 1) secondInWindow = attacks[j];
                            inWindow++;
                        }

                        // Per-swing resolve count: one for a normal style, three for Combo's 9/26/45 frames.
                        // Fewer is allowed (a hitch may drop a follow-up), more is not.
                        var allowedHits = 1;
#if HITS_VARIANT
                        var windup = FindWindup(attacks[i], swings);
                        if (windup.HasValue && windup.Value.AttackStyle == CombatAttackStyle.Combo) allowedHits = 3;
#endif
                        if (inWindow <= allowedHits) continue;

                        check.Fail(
                            $"O4 hitch VIOLATED: {run.Label} unit={unit.name} kind={SwingTable.Name(CombatRecorder.KindOf(unit))} " +
                            $"route={secondInWindow.Route} encounter={secondInWindow.EncounterId} firstViolatingFrame={secondInWindow.Frame} " +
                            $"firstViolatingTime={secondInWindow.Time:0.000}s previousAttack={firstInWindow.Time:0.000}s " +
                            $"observedGap={(secondInWindow.Time - firstInWindow.Time):0.000}s allowedGap={swing:0.000}s seed={run.Seed}");
                    }
                }
            }

            check.Summary = hitchFrames == 0
                ? "no hitch frame with a swung attacker"
                : $"{hitchFrames} hitch frames, resolves per swing <= the style's hit count";
            return check;
        }

        /// <summary>O7: every resolved attack lands at or after its own windup and within that windup's swing.</summary>
        public static OracleCheck O7(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O7" };
            var total = 0;
            var inside = 0;

            foreach (var run in runs)
            {
                foreach (var unit in run.Units)
                {
                    var attacks = AttacksOf(run, unit);
                    if (attacks.Count == 0) continue;

                    var swings = SwingsOf(run, unit);
                    total += attacks.Count;
                    for (var i = 0; i < attacks.Count; i++)
                    {
                        var attack = attacks[i];
                        var windup = FindWindup(attack, swings);
                        if (windup.HasValue && IsInsideAnnouncedSwing(attack.Time, windup.Value))
                        {
                            inside++;
                            continue;
                        }

                        var announced = windup.HasValue
                            ? AnnouncedSwing(windup.Value, CombatRecorder.KindOf(unit))
                            : 0f;
                        check.Fail(
                            $"O7 hit inside swing VIOLATED: {run.Label} unit={unit.name} " +
                            $"kind={SwingTable.Name(CombatRecorder.KindOf(unit))} route={attack.Route} " +
                            $"encounter={attack.EncounterId} firstViolatingFrame={attack.Frame} " +
                            $"firstViolatingTime={attack.Time:0.000}s " +
                            $"windup={(windup.HasValue ? windup.Value.Time.ToString("0.000") + "s" : "none")} " +
                            $"swing={announced:0.000}s hitAt={(windup.HasValue ? windup.Value.HitAtSeconds.ToString("0.000") + "s" : "none")} " +
                            $"seed={run.Seed}");
                    }
                }
            }

            check.Summary = total == 0
                ? "no attacks recorded"
                : $"{inside}/{total} attacks landed inside their own windup's swing";
            return check;
        }

        /// <summary>
        ///     O8: the windup must name the ACTUAL clip and announce that clip's measured length, and over a long
        ///     run the announced styles must follow the weights. Current publishes no style at all, so it reports
        ///     "no announcement".
        /// </summary>
        public static OracleCheck O8(IReadOnlyList<SimResult> runs)
        {
            var check = new OracleCheck { Oracle = "O8" };
            var total = 0;
            var announced = 0;
            var counts = new Dictionary<(UnitKind Kind, CombatAttackStyle Style), int>();
            var kindTotals = new Dictionary<UnitKind, int>();

            foreach (var run in runs)
            {
                foreach (var swing in run.Swings)
                {
                    total++;
                    var kind = CombatRecorder.KindOf(swing.Attacker);
                    var style = swing.AttackStyle;

                    if (style == CombatAttackStyle.Unknown || swing.SwingSeconds <= 0f)
                    {
                        check.Fail(
                            $"O8 no announcement: {run.Label} unit={(swing.Attacker != null ? swing.Attacker.name : "null")} " +
                            $"kind={SwingTable.Name(kind)} t={swing.Time:0.000}s style={style} " +
                            $"announcedSwing={swing.SwingSeconds:0.000}s — the manager must choose the clip, not the listener " +
                            $"seed={run.Seed}");
                        continue;
                    }

                    if (!SwingTable.IsStyleForKind(kind, style))
                    {
                        check.Fail(
                            $"O8 style mismatch: {run.Label} kind={SwingTable.Name(kind)} style={style} t={swing.Time:0.000}s " +
                            $"seed={run.Seed}");
                        continue;
                    }

                    var measured = SwingTable.ForStyle(kind, style);
                    if (measured <= 0f)
                    {
                        check.Fail($"O8 unknown style: {run.Label} style={style}");
                        continue;
                    }

                    announced++;
                    if (Mathf.Abs(swing.SwingSeconds - measured) > 0.001f)
                    {
                        check.Fail(
                            $"O8 swing length VIOLATED: {run.Label} kind={SwingTable.Name(kind)} style={style} " +
                            $"announced={swing.SwingSeconds:0.000}s measured={measured:0.000}s delta=" +
                            $"{Mathf.Abs(swing.SwingSeconds - measured) * 1000f:0.00}ms (allowed 1ms) seed={run.Seed}");
                    }

                    var key = (kind, style);
                    counts.TryGetValue(key, out var count);
                    counts[key] = count + 1;
                    kindTotals.TryGetValue(kind, out var kindCount);
                    kindTotals[kind] = kindCount + 1;
                }
            }

            if (total < 2000)
                check.Fail($"O8 sample too small: {total} swings (need >= 2000)");

            var worstDelta = 0f;
            var worstText = "no weighted pool";
            foreach (var pair in kindTotals)
            {
                var weights = SwingTable.WeightsFor(pair.Key);
                if (weights == null || weights.Length == 0) continue;

                var totalWeight = 0f;
                foreach (var weight in weights) totalWeight += weight.Weight;
                if (totalWeight <= 0f) continue;

                foreach (var weight in weights)
                {
                    counts.TryGetValue((pair.Key, weight.Style), out var count);
                    var observed = count / (float)pair.Value;
                    var expected = weight.Weight / totalWeight;
                    var deltaPp = Mathf.Abs(observed - expected) * 100f;
                    if (deltaPp > worstDelta)
                    {
                        worstDelta = deltaPp;
                        worstText = $"{pair.Key}/{weight.Style} observed {observed * 100f:0.0}% vs " +
                                    $"expected {expected * 100f:0.0}%";
                    }

                    if (deltaPp <= 3f + 1e-4f) continue;

                    check.Fail(
                        $"O8 style frequency VIOLATED: {pair.Key}/{weight.Style} observed {observed * 100f:0.0}% " +
                        $"({count}/{pair.Value}) vs expected {expected * 100f:0.0}% delta={deltaPp:0.0}pp " +
                        $"(allowed 3pp)");
                }
            }

            check.Summary = total == 0
                ? "no windups recorded"
                : $"{announced}/{total} windups announced a style; worst frequency delta {worstDelta:0.0}pp ({worstText})";
            return check;
        }

        /// <summary>O5: the same pair opened from either end must leave exactly one encounter.</summary>
        public static OracleCheck O5(int seed)
        {
            var check = new OracleCheck { Oracle = "O5" };
            SimRandom.Reseed(seed);
            SimClockHost.Current = new SimClock();

            var manager = new CombatEncounterManager();
            var a = MakeUnit("pair-a", UnitFaction.Zombie);
            var b = MakeUnit("pair-b", UnitFaction.Survivor);

            var first = manager.TryStartEncounter(a, b, out var firstId);
            var second = manager.TryStartEncounter(b, a, out var secondId);
            var encounters = (System.Collections.ICollection)Reflect.Get(manager, "_encountersById");
            var count = encounters.Count;

            if (count != 1 || !first || !second)
            {
                check.Fail(
                    $"O5 pair dedupe VIOLATED: TryStartEncounter(a,b)={first}/id={firstId} then TryStartEncounter(b,a)={second}/id={secondId} " +
                    $"left {count} encounter(s) for the pair (expected 1) seed={seed}");
            }

            check.Summary = $"pair encounters after both directions = {count}";
            return check;
        }

        private static Unit MakeUnit(string unitName, UnitFaction faction)
        {
            var go = new GameObject(unitName);
            var unit = go.AddComponent<Unit>();
            unit.Faction = faction;
            unit.Role = UnitRole.Zombie;
            unit.IsAlive = true;
            var stats = go.AddComponent<UnitStats>();
            var health = go.AddComponent<UnitHealth>();
            health.Owner = unit;
            unit.Stats = stats;
            unit.Health = health;
            unit.Controller = go.AddComponent<UnitController>();
            go.transform.position = Vector3.zero;
            go.transform.forward = Vector3.forward;
            CombatRecorder.RegisterKind(unit, UnitKind.Zombie);
            return unit;
        }

        public static List<RecordedAttack> AttacksOf(SimResult run, Unit unit)
        {
            var result = new List<RecordedAttack>();
            foreach (var attack in run.Attacks)
                if (ReferenceEquals(attack.Attacker, unit))
                    result.Add(attack);

            return result;
        }

        public static List<RecordedSwing> SwingsOf(SimResult run, Unit unit)
        {
            var result = new List<RecordedSwing>();
            foreach (var swing in run.Swings)
                if (ReferenceEquals(swing.Attacker, unit))
                    result.Add(swing);

            return result;
        }

        /// <summary>
        ///     The latest windup for this exact encounter (direct swings use encounter id 0). A windup from a
        ///     different exchange must not validate an attack.
        /// </summary>
        private static RecordedSwing? FindWindup(RecordedAttack attack, List<RecordedSwing> swings)
        {
            RecordedSwing? best = null;
            foreach (var swing in swings)
            {
                if (swing.EncounterId != attack.EncounterId) continue;
                if (swing.Time > attack.Time + 1e-4f) continue;
                if (!best.HasValue || swing.Time > best.Value.Time) best = swing;
            }

            return best;
        }

        private static bool SameSwing(RecordedSwing? a, RecordedSwing? b)
        {
            if (!a.HasValue || !b.HasValue) return false;
            return a.Value.EncounterId == b.Value.EncounterId
                   && Mathf.Abs(a.Value.Time - b.Value.Time) <= 1e-4f
                   && a.Value.AttackStyle == b.Value.AttackStyle;
        }

        private static bool IsInsideAnnouncedSwing(float attackTime, RecordedSwing swing)
        {
            var age = attackTime - swing.Time;
            var announced = swing.SwingSeconds > 0f ? swing.SwingSeconds : float.MaxValue;
            return age >= -1e-4f && age <= announced + 1e-4f;
        }

        /// <summary>
        ///     The measured length of the clip the announced style plays. This is deliberately NOT the kind's
        ///     minimum: a Scratch windup may only be validated against 1.80 s, never 1.50 s. A variant that
        ///     announces nothing falls back to its event value and then to the kind minimum.
        /// </summary>
        private static float AnnouncedSwing(RecordedSwing swing, UnitKind kind)
        {
            var measured = SwingTable.ForStyle(kind, swing.AttackStyle);
            if (measured > 0f) return measured;
            if (swing.SwingSeconds > 0f) return swing.SwingSeconds;
            return SwingTable.For(kind);
        }

        /// <summary>
        ///     Lower bound between two resolved attacks. A new swing cannot start until the previous announced
        ///     clip ends, and each hit sits at its own contact offset inside its swing, so the bound is
        ///     prevSwing - prevHit + currHit. dt is the frame slack.
        /// </summary>
        private static float AllowedGap(RecordedSwing? previous, RecordedSwing? current, UnitKind kind,
            float fallbackSwing, float deltaTime)
        {
            if (!previous.HasValue || !current.HasValue) return fallbackSwing - deltaTime;

            var previousSwing = AnnouncedSwing(previous.Value, kind);
            var currentSwing = AnnouncedSwing(current.Value, kind);
            if (previousSwing <= 0f || currentSwing <= 0f) return fallbackSwing - deltaTime;

            var previousHit = Mathf.Clamp(previous.Value.HitAtSeconds, 0f, previousSwing);
            var currentHit = Mathf.Clamp(current.Value.HitAtSeconds, 0f, currentSwing);
            return previousSwing - previousHit + currentHit - deltaTime;
        }

        private static string StyleOf(RecordedSwing? swing)
        {
            return swing.HasValue ? swing.Value.AttackStyle.ToString() : "none";
        }

        private static float? NearestSwingGap(float attackTime, List<RecordedSwing> swings)
        {
            float? best = null;
            foreach (var swing in swings)
            {
                var gap = attackTime - swing.Time;
                if (gap < 0f) continue;
                if (!best.HasValue || gap < best.Value) best = gap;
            }

            return best;
        }

        private static double AllowedRate(float swing)
        {
            return swing > 0f ? 1.0 / swing : 0.0;
        }
    }
}
