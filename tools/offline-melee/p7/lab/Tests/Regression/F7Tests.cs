// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\F7Tests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     F7 proofs, shared by all three variants. They use reflection for the F7-only product types so the same
    ///     file compiles on Baseline (pre-fix) and Current (Stage 1, no swing presenter) and fails there instead of
    ///     being compiled out.
    /// </summary>
    [TestFixture]
    public sealed class F7Tests
    {
        [Test]
        [Category("F7")]
        public void F7_Listener_EveryWindupPlaysOwnersRowOnce()
        {
            Assert.That(F7SwingHarness.Available, Is.True,
                "F7: CombatSwingAnimator / CombatSwingCatalog rows are missing from this variant");

            var run = CombatSim.Run(Scenario.S2, FrameProfile.Fixed(60), 1f, ScenarioMatrix.Seed, 12f, true);

            var swingsByUnit = new Dictionary<Unit, List<RecordedSwing>>();
            foreach (var swing in run.Swings)
            {
                if (!swingsByUnit.TryGetValue(swing.Attacker, out var list))
                {
                    list = new List<RecordedSwing>();
                    swingsByUnit[swing.Attacker] = list;
                }

                list.Add(swing);
            }

            foreach (var unit in run.Units)
            {
                var animator = F7SwingHarness.AnimatorOf(unit.gameObject);
                Assert.That(animator, Is.Not.Null, $"F7: {unit.name} has no Animator");

                if (!swingsByUnit.TryGetValue(unit, out var swings))
                {
                    Assert.That(animator.CrossFades.Count, Is.Zero,
                        $"F7: {unit.name} never attacked but reacted to another unit's windup");
                    continue;
                }

                Assert.That(animator.CrossFades.Count, Is.EqualTo(swings.Count),
                    $"F7: {unit.name} played {animator.CrossFades.Count} state(s) for {swings.Count} windup(s)");

                for (var i = 0; i < swings.Count; i++)
                {
                    var expected = F7SwingHarness.ExpectedState(swings[i].AttackStyle);
                    Assert.That(expected, Is.Not.Null,
                        $"F7: no catalog row for announced style {swings[i].AttackStyle}");
                    Assert.That(animator.CrossFades[i], Is.EqualTo(expected),
                        $"F7: windup {i} of {unit.name} played '{animator.CrossFades[i]}' for " +
                        $"{swings[i].AttackStyle}, row says '{expected}'");
                }
            }

            // The old Wiring report said survivors never play an attack state. This is now a real assertion.
            Assert.That(CombatRecorder.KindOf(run.Survivor), Is.EqualTo(UnitKind.Survivor),
                "F7: S2's under-test unit must be survivor-kind");
            var survivorSwings = swingsByUnit[run.Survivor];
            Assert.That(survivorSwings.Count, Is.GreaterThan(0), "F7: the survivor never announced a windup");
            Assert.That(F7SwingHarness.AnimatorOf(run.Survivor.gameObject).CrossFades.Count,
                Is.EqualTo(survivorSwings.Count), "F7: the survivor must play a state for every windup");
        }

        [Test]
        [Category("F7")]
        public void F7_NoListenerRoll_FromTheWindupHandler()
        {
            var root = F7SwingHarness.RepoRoot();
#if F7_VARIANT
            var playerDir = Path.Combine(root, "tools", "offline-combat", "f7", "src");
            var zombieDir = playerDir;
#else
            var playerDir = Path.Combine(root, "Assets", "01_Game", "03_Characters", "Animation");
            var zombieDir = Path.Combine(root, "Assets", "01_Game", "00_Framework", "AI", "Scripts");
#endif

            var playerWindup = StripNoise(ReadMethod(
                Path.Combine(playerDir, "PlayerAnimationController.CombatFacing.cs"), "OnCombatAttackWindup"));
            var zombieWindup = StripNoise(ReadMethod(
                Path.Combine(zombieDir, "ZombieAnimationController.CombatEvents.cs"), "HandleCombatAttackWindup"));

            Assert.That(playerWindup, Is.Not.Null, "F7: player windup handler not found");
            Assert.That(zombieWindup, Is.Not.Null, "F7: zombie windup handler not found");

            AssertNoForbidden(playerWindup, "player windup", "Random.", "RegisterSelection",
                "TrySelectWeightedAttackOption", "WeightedAttackSelectionHelper", "TriggerAttack(");
            AssertNoForbidden(zombieWindup, "zombie windup", "Random.", "altAttackChance",
                "TrySelectWeightedAttackOption", "SetTrigger(");

            // The player's selection machinery must be gone from both listener files, not just bypassed.
            var playerAll = StripNoise(File.ReadAllText(
                Path.Combine(playerDir, "PlayerAnimationController.CombatTriggers.cs")));
            AssertNoForbidden(playerAll, "player listener", "TrySelectWeightedAttackOption",
                "WeightedAttackSelectionHelper", "IsMeleeWeaponEquipped", "_swordComboIndex",
                "swordComboStateNames", "weightedAttackOptions", "attackReactionTimelines");

            var zombieAll = StripNoise(File.ReadAllText(
                Path.Combine(zombieDir, "ZombieAnimationController.CombatEvents.cs")));
            AssertNoForbidden(zombieAll, "zombie listener", "altAttackChance", "TrySelectWeightedAttackOption");
        }

        [Test]
        [Category("F7")]
        public void F7_DataConsistency_StatesClipsAndReactionAreas()
        {
            var rows = F7SwingHarness.Rows();
            Assert.That(rows, Is.Not.Null, "F7: CombatSwingCatalog.Rows is missing (rows land in F7)");
            Assert.That(rows.Length, Is.EqualTo(19), "F7: one row per announceable style (13 pre-P1 + 6 approved P1 class rows)");

            var root = F7SwingHarness.RepoRoot();
            var playerController = File.ReadAllLines(Path.Combine(root,
                "Assets", "02_Shared", "Animations", "Players", "Player_Default.controller"));
            var zombieController = File.ReadAllLines(Path.Combine(root,
                "Assets", "02_Shared", "Animations", "Zombies", "Zombie_Default.controller"));
            var clipByGuid = BuildClipMap(root);
            var prefab = BuildPrefabReactionData(root);

            foreach (var row in rows)
            {
                var style = (CombatAttackStyle)Field(row, "AttackStyle");
                // P1 defers Attack_Sword_HeavyD to P4; the row is flagged and must not be asserted yet.
                if ((bool)Field(row, "RequiresNewState")) continue;

                var stateName = (string)Field(row, "StateName");
                var clipPath = (string)Field(row, "ClipPath");
                var clipSeconds = (float)Field(row, "ClipSeconds");
                var preferred = (CombatReactionArea)Field(row, "PreferredReactionArea");
                var fallback = (CombatReactionArea)Field(row, "FallbackReactionArea");
                var cues = (Array)Field(row, "TimedReactions");

                var controller = IsZombieStyle(style) ? zombieController : playerController;
                var guid = FindStateMotionGuid(controller, stateName);
                Assert.That(guid, Is.Not.Null, $"F7: state '{stateName}' is missing from the controller");

                Assert.That(clipByGuid.ContainsKey(guid), Is.True,
                    $"F7: motion guid {guid} for '{stateName}' has no .anim.meta");
                var resolved = clipByGuid[guid];
                Assert.That(Normalize(resolved), Is.EqualTo(Normalize(clipPath)),
                    $"F7: '{stateName}' plays {resolved}, row says {clipPath}");

                var stopTime = ReadStopTime(Path.Combine(root, resolved));
                Assert.That(Mathf.Abs(stopTime - clipSeconds), Is.LessThanOrEqualTo(0.001f),
                    $"F7: '{stateName}' clip is {stopTime:0.000}s, row says {clipSeconds:0.000}s");

                prefab.TryGetValue(style, out var timeline);
                var expectedPreferred = timeline != null ? timeline.Preferred : CombatReactionArea.Chest;
                Assert.That(preferred, Is.EqualTo(expectedPreferred),
                    $"F7: '{stateName}' preferred area {preferred}, prefab says {expectedPreferred}");

                if (timeline == null || !timeline.HasTimeline)
                {
                    Assert.That(fallback, Is.EqualTo(CombatReactionArea.Default),
                        $"F7: '{stateName}' has no prefab timeline but row fallback is {fallback}");
                    Assert.That(cues.Length, Is.Zero,
                        $"F7: '{stateName}' has no prefab timeline but row has {cues.Length} cue(s)");
                    continue;
                }

                Assert.That(fallback, Is.EqualTo(timeline.Fallback),
                    $"F7: '{stateName}' fallback {fallback}, prefab says {timeline.Fallback}");
                Assert.That(cues.Length, Is.EqualTo(timeline.Cues.Count),
                    $"F7: '{stateName}' has {cues.Length} cue(s), prefab says {timeline.Cues.Count}");
                for (var i = 0; i < cues.Length; i++)
                {
                    var cue = cues.GetValue(i);
                    var hit = (float)Field(cue, "HitTimeSeconds");
                    var area = (CombatReactionArea)Field(cue, "ReactionArea");
                    Assert.That(hit, Is.EqualTo(timeline.Cues[i].Hit).Within(0.000001f),
                        $"F7: '{stateName}' cue {i} hit {hit:0.000}s, prefab says {timeline.Cues[i].Hit:0.000}s");
                    Assert.That(area, Is.EqualTo(timeline.Cues[i].Area),
                        $"F7: '{stateName}' cue {i} area {area}, prefab says {timeline.Cues[i].Area}");
                }
            }
        }

        [Test]
        [Category("F7")]
        public void F7_Reactions_HitTimeMatchesOriginalHelper()
        {
            var rows = F7SwingHarness.Rows();
            Assert.That(rows, Is.Not.Null, "F7: CombatSwingCatalog.Rows is missing (rows land in F7)");

            var prefab = BuildPrefabReactionData(F7SwingHarness.RepoRoot());
            var cases = 0;
            var mismatches = 0;
            string firstMismatch = null;

            foreach (var row in rows)
            {
                var style = (CombatAttackStyle)Field(row, "AttackStyle");
                var clipSeconds = (float)Field(row, "ClipSeconds");
                prefab.TryGetValue(style, out var timeline);

                var steps = (int)Math.Round(clipSeconds * 1000f);
                for (var milliseconds = 0; milliseconds <= steps; milliseconds++)
                {
                    var hit = milliseconds / 1000f;
                    var oracle = OriginalResolveReactionArea(timeline, hit);
                    var ported = F7SwingHarness.ReactionAreaFor(style, hit);
                    cases++;
                    if (ported == oracle) continue;

                    mismatches++;
                    firstMismatch ??= $"{style}@{hit:0.000}s oracle={oracle} ported={ported}";
                }
            }

            // Default handling, exercised directly because the shipped data contains no Default cue.
            var cueType = F7SwingHarness.ReactionCueType;
            Assert.That(cueType, Is.Not.Null, "F7: CombatReactionCue is missing");
            var defaultCues = F7SwingHarness.NewReactionCues(
                (0.05f, CombatReactionArea.Default), (0.2f, CombatReactionArea.Head));
            var emptyCues = F7SwingHarness.NewReactionCues();

            cases += AssertPorted("preferred Default -> Chest", CombatReactionArea.Default,
                CombatReactionArea.Default, emptyCues, 0.1f, CombatReactionArea.Chest, ref mismatches,
                ref firstMismatch);
            cases += AssertPorted("fallback Default keeps preferred", CombatReactionArea.ShoulderLeft,
                CombatReactionArea.Default, emptyCues, 0.1f, CombatReactionArea.ShoulderLeft, ref mismatches,
                ref firstMismatch);
            cases += AssertPorted("fallback overrides preferred", CombatReactionArea.Default,
                CombatReactionArea.Head, emptyCues, 0.1f, CombatReactionArea.Head, ref mismatches, ref firstMismatch);
            cases += AssertPorted("Default cue does not overwrite", CombatReactionArea.ShoulderLeft,
                CombatReactionArea.Default, defaultCues, 0.1f, CombatReactionArea.ShoulderLeft, ref mismatches,
                ref firstMismatch);
            cases += AssertPorted("later cue wins", CombatReactionArea.ShoulderLeft,
                CombatReactionArea.Default, defaultCues, 0.25f, CombatReactionArea.Head, ref mismatches,
                ref firstMismatch);
            cases += AssertPorted("negative hit clamps to zero", CombatReactionArea.ShoulderLeft,
                CombatReactionArea.Default, defaultCues, -5f, CombatReactionArea.ShoulderLeft, ref mismatches,
                ref firstMismatch);

            TestContext.Progress.WriteLine($"reaction-area equivalence: cases={cases} mismatches={mismatches}");
            Assert.That(cases, Is.GreaterThan(1000), "F7: the sweep must cover every style at 10 ms steps");
            Assert.That(mismatches, Is.Zero,
                $"F7: ported resolver differs from the original helper in {mismatches}/{cases} case(s); " +
                $"first: {firstMismatch}");
        }

        private static int AssertPorted(string label, CombatReactionArea preferred, CombatReactionArea fallback,
            Array cues, float hit, CombatReactionArea expected, ref int mismatches, ref string firstMismatch)
        {
            var ported = F7SwingHarness.ResolveReactionArea(preferred, fallback, cues, hit);
            if (ported == expected) return 1;

            mismatches++;
            firstMismatch ??= $"{label}: expected={expected} ported={ported}";
            return 1;
        }

        [Test]
        [Category("F7")]
        public void F7_Reactions_IsSwingStateActiveForEveryRowState()
        {
            Assert.That(F7SwingHarness.Available, Is.True, "F7: CombatSwingAnimator is missing");

            var go = new GameObject("f7-reactions");
            var unit = go.AddComponent<Unit>();
            unit.IsAlive = true;
            Assert.That(F7SwingHarness.Attach(go, unit), Is.True);

            var component = F7SwingHarness.ComponentOf(go);
            var animator = F7SwingHarness.AnimatorOf(go);
            var states = F7SwingHarness.CatalogStateNames();
            Assert.That(states.Count, Is.EqualTo(19), "F7: every row needs a state (13 pre-P1 + 6 approved P1 class rows)");

            foreach (var stateName in states)
            {
                animator.CurrentShortNameHash = Animator.StringToHash(stateName);
                Assert.That((bool)Reflect.Call(component, "IsSwingStateActive"), Is.True,
                    $"F7: IsSwingStateActive() missed current state '{stateName}'");
            }

            animator.CurrentShortNameHash = Animator.StringToHash("Locomotion");
            animator.InTransition = true;
            animator.NextShortNameHash = Animator.StringToHash(states[0]);
            Assert.That((bool)Reflect.Call(component, "IsSwingStateActive"), Is.True,
                "F7: IsSwingStateActive() missed a swing in the next state of a transition");

            animator.InTransition = false;
            animator.NextShortNameHash = 0;
            Assert.That((bool)Reflect.Call(component, "IsSwingStateActive"), Is.False,
                "F7: IsSwingStateActive() must be false outside every attack state");
        }

        [Test]
        [Category("F7")]
        public void F7_Swing_NoStaleTriggerTenSwingsTenStates()
        {
            Assert.That(F7SwingHarness.Available, Is.True,
                "F7: CombatSwingAnimator / CombatSwingCatalog rows are missing from this variant");

            var go = new GameObject("f7-no-stale-trigger");
            var unit = go.AddComponent<Unit>();
            unit.IsAlive = true;
            Assert.That(F7SwingHarness.Attach(go, unit), Is.True);

            var component = F7SwingHarness.ComponentOf(go);
            var animator = F7SwingHarness.AnimatorOf(go);
            var triggerNames = F7SwingHarness.CatalogTriggerNames();
            Assert.That(triggerNames.Count, Is.EqualTo(10), "F7: ten rows carry a trigger");

            var swingStyles = new List<CombatAttackStyle>();
            foreach (var style in F7SwingHarness.CatalogStyles())
            {
                if (!string.IsNullOrEmpty(F7SwingHarness.TriggerFor(style))) swingStyles.Add(style);
            }

            Assert.That(swingStyles.Count, Is.EqualTo(10), "F7: ten styles must be playable by trigger");

            for (var i = 0; i < 10; i++)
            {
                var style = swingStyles[i];
                var trigger = F7SwingHarness.TriggerFor(style);
                Assert.That(trigger, Is.Not.Null.And.Not.Empty, $"F7: {style} has no row trigger");

                // Simulate a stale trigger left by another playback path. PlaySwing must clear it; if it stays
                // set, the AnyState transition replays the state when the swing exits (a phantom second swing).
                animator.SetTrigger(trigger);
                var setCallsBefore = animator.Triggers.Count;

                Assert.That((bool)Reflect.Call(component, "PlaySwing", style), Is.True,
                    $"F7: PlaySwing({style}) returned false");

                Assert.That(animator.Triggers.Count, Is.EqualTo(setCallsBefore),
                    $"F7: PlaySwing({style}) still calls SetTrigger; it must cross-fade only");
                Assert.That(animator.TriggerResets.Contains(trigger), Is.True,
                    $"F7: PlaySwing({style}) must ResetTrigger('{trigger}')");

                foreach (var triggerName in triggerNames)
                {
                    Assert.That(animator.IsTriggerSet(triggerName), Is.False,
                        $"F7: swing {i} ({style}) left '{triggerName}' set; it will replay as a phantom swing");
                }

                Assert.That(animator.CrossFades.Count, Is.EqualTo(i + 1),
                    $"F7: swing {i} ({style}) produced {animator.CrossFades.Count} state entries, expected {i + 1}");
            }

            Assert.That(animator.CrossFades.Count, Is.EqualTo(10),
                "F7: ten swings must produce exactly ten state entries; a queued trigger adds an extra one");
        }

        [Test]
        [Category("F7")]
        public void F7_Listener_SubscribesWhenBusAppearsAfterEnable()
        {
            Assert.That(F7SwingHarness.Available, Is.True,
                "F7: CombatSwingAnimator / CombatSwingCatalog rows are missing from this variant");

            CoreEventBus.HasInstance = false;
            Component component = null;
            try
            {
                var go = new GameObject("f7-late-bus");
                var unit = go.AddComponent<Unit>();
                unit.IsAlive = true;
                Assert.That(F7SwingHarness.Attach(go, unit), Is.True);
                component = F7SwingHarness.ComponentOf(go);
                var animator = F7SwingHarness.AnimatorOf(go);

                Assert.That((bool)Reflect.Get(component, "_subscribed"), Is.False,
                    "F7: OnEnable must not claim a subscription when the bus does not exist");

                // The bus appears after the unit was enabled; Update is the retry hook the listeners use.
                CoreEventBus.HasInstance = true;
                Reflect.Call(component, "Update");
                Reflect.Call(component, "Update");

                Assert.That((bool)Reflect.Get(component, "_subscribed"), Is.True,
                    "F7: the component must subscribe once the bus exists");

                var defender = new GameObject("f7-late-bus-defender").AddComponent<Unit>();
                CoreEventBus.Instance.Publish(new CombatAttackWindupEvent
                {
                    Attacker = unit,
                    Defender = defender,
                    AttackStyle = CombatAttackStyle.ZombieBite
                });

                Assert.That(animator.CrossFades.Count, Is.EqualTo(1),
                    $"F7: one windup after a late bus played {animator.CrossFades.Count} swing(s)");
                Assert.That(animator.CrossFades[0],
                    Is.EqualTo(F7SwingHarness.ExpectedState(CombatAttackStyle.ZombieBite)),
                    "F7: the late-bus windup must play the announced row");
            }
            finally
            {
                CoreEventBus.HasInstance = true;
                if (component != null) Reflect.Call(component, "OnDisable");
            }
        }

        [Test]
        [Category("F7")]
        public void F7_Listener_ZombieWithoutComponentStillPlaysAndLogsOnce()
        {
            Assert.That(F7SwingHarness.Available, Is.True,
                "F7: CombatSwingAnimator / CombatSwingCatalog rows are missing from this variant");

            // The zombie handler's actual call site must use the safety net, not a null-conditional no-op.
            var zombieSource = File.ReadAllText(Path.Combine(F7SwingHarness.RepoRoot(),
                "tools", "offline-combat", "f7", "src", "ZombieAnimationController.CombatEvents.cs"));
            StringAssert.Contains("ResolveCombatSwingAnimator()", zombieSource,
                "F7: the zombie windup handler must resolve through the safety net");
            Assert.That(zombieSource.Contains("_combatSwingAnimator?.PlayAnnouncedSwing"), Is.False,
                "F7: the zombie handler still silently no-ops when the component is missing");

            var go = new GameObject("f7-zombie-without-component");
            var unit = go.AddComponent<Unit>();
            unit.IsAlive = true;
            var animator = go.AddComponent<Animator>();
            foreach (var stateName in F7SwingHarness.CatalogStateNames())
                animator.KnownStates.Add(Animator.StringToHash(stateName));

            var messagesBefore = Debug.Messages.Count;
            var logged = false;
            var first = F7SwingHarness.EnsureAttached(unit, false, ref logged, out var created);
            Assert.That(created, Is.True, "F7: the missing component must be added");
            Assert.That(first, Is.Not.Null, "F7: EnsureAttached returned no component");
            Assert.That(F7SwingHarness.ComponentOf(go), Is.SameAs(first),
                "F7: the added component must be the one the controller plays through");

            Assert.That((bool)Reflect.Get(first, "subscribeToWindupEvents"), Is.False,
                "F7: zombie wiring must disable the component's own subscription");
            Assert.That((float)Reflect.Get(first, "maxWindupDistance"), Is.EqualTo(1.6f).Within(0.0001f),
                "F7: zombie wiring must serialize the same windup distance as ApplyF7Prefabs");
            Assert.That((float)Reflect.Get(first, "crossFadeSeconds"), Is.EqualTo(0.04f).Within(0.0001f),
                "F7: zombie wiring must serialize the same cross-fade as ApplyF7Prefabs");

            var second = F7SwingHarness.EnsureAttached(unit, false, ref logged, out var createdAgain);
            Assert.That(createdAgain, Is.False, "F7: EnsureAttached must be idempotent");
            Assert.That(second, Is.SameAs(first), "F7: a second call must not add a second component");

            var warnings = 0;
            for (var i = messagesBefore; i < Debug.Messages.Count; i++)
                if (Debug.Messages[i].Contains("no CombatSwingAnimator on this prefab")) warnings++;
            Assert.That(warnings, Is.EqualTo(1),
                $"F7: the missing-component warning must be logged once, got {warnings}");

            // The zombie's one playback path: announced Bite must still cross-fade its catalog state.
            var defender = new GameObject("f7-zombie-defender").AddComponent<Unit>();
            var windup = new CombatAttackWindupEvent
            {
                Attacker = unit,
                Defender = defender,
                AttackStyle = CombatAttackStyle.ZombieBite
            };
            Assert.That((bool)Reflect.Call(first, "PlayAnnouncedSwing", windup), Is.True,
                "F7: the announced swing must play through the runtime-added component");
            Assert.That(animator.CrossFades.Count, Is.EqualTo(1),
                $"F7: one windup played {animator.CrossFades.Count} state(s)");
            Assert.That(animator.CrossFades[0],
                Is.EqualTo(F7SwingHarness.ExpectedState(CombatAttackStyle.ZombieBite)),
                "F7: the announced Bite row must be the state played");
        }

        private static bool IsZombieStyle(CombatAttackStyle style)
        {
            return style is CombatAttackStyle.ZombieBite or CombatAttackStyle.ZombieScratch;
        }

        private static object Field(object row, string name)
        {
            var field = row.GetType().GetField(name);
            Assert.That(field, Is.Not.Null, $"F7: CombatSwingRow.{name} is missing");
            return field.GetValue(row);
        }

        private static string Normalize(string path)
        {
            return path.Replace('\\', '/');
        }

        private static string ReadMethod(string path, string signature)
        {
            Assert.That(File.Exists(path), Is.True, $"F7: missing listener source {path}");
            var source = File.ReadAllText(path);
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return null;

            var brace = source.IndexOf('{', start);
            if (brace < 0) return null;

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0) return source.Substring(start, i - start + 1);
                }
            }

            return null;
        }

        private static string StripNoise(string source)
        {
            source = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline);
            source = Regex.Replace(source, @"//[^\n]*", " ");
            return Regex.Replace(source, @"""(?:\\.|[^""\\])*""", "\"\"");
        }

        private static void AssertNoForbidden(string source, string label, params string[] forbidden)
        {
            foreach (var token in forbidden)
                Assert.That(source.Contains(token), Is.False,
                    $"F7: {label} still reaches '{token}'");
        }

        private static string FindStateMotionGuid(string[] lines, string stateName)
        {
            var wanted = "m_Name: " + stateName;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim() != wanted) continue;

                for (var j = i + 1; j < Math.Min(i + 80, lines.Length); j++)
                {
                    var trimmed = lines[j].Trim();
                    if (trimmed.StartsWith("m_Name:", StringComparison.Ordinal)) break;

                    var match = Regex.Match(trimmed, @"^m_Motion:\s*\{[^}]*guid:\s*([0-9a-f]{32})");
                    if (match.Success) return match.Groups[1].Value;
                }
            }

            return null;
        }

        private static Dictionary<string, string> BuildClipMap(string root)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var assets = Path.Combine(root, "Assets");
            foreach (var meta in Directory.EnumerateFiles(assets, "*.anim.meta", SearchOption.AllDirectories))
            {
                var guid = ReadMetaGuid(meta);
                if (guid == null) continue;

                var clipPath = meta.Substring(0, meta.Length - ".meta".Length);
                map[guid] = clipPath.Substring(root.Length).TrimStart('\\', '/');
            }

            return map;
        }

        private static string ReadMetaGuid(string metaPath)
        {
            foreach (var line in File.ReadLines(metaPath))
            {
                var match = Regex.Match(line, @"^guid:\s*([0-9a-f]{32})");
                if (match.Success) return match.Groups[1].Value;
            }

            return null;
        }

        private static float ReadStopTime(string clipPath)
        {
            foreach (var line in File.ReadLines(clipPath))
            {
                var match = Regex.Match(line, @"^\s*m_StopTime:\s*([0-9.]+)");
                if (!match.Success) continue;
                return float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            }

            return float.NaN;
        }

        /// <summary>
        ///     Reads Player.prefab's weightedAttackOptions (preferredReactionArea) and attackReactionTimelines
        ///     (fallback + ordered cues) with a line scanner, so the oracle is independent of the product rows.
        /// </summary>
        /// <summary>
        ///     The reaction-area oracle is the legacy YAML <c>Player.prefab</c> carried. A later cleanup removed it
        ///     from the working asset, so fall back to the pre-cleanup HEAD blob: the catalog must still be checked
        ///     against the source that produced it, never against itself.
        /// </summary>
        private static string[] ReadReactionOracleLines(string root)
        {
            var lines = File.ReadAllLines(Path.Combine(root, "Assets", "Player.prefab"));
            foreach (var line in lines)
                if (line.Trim() == "weightedAttackOptions:")
                    return lines;

            var info = new System.Diagnostics.ProcessStartInfo("git", "show HEAD:Assets/Player.prefab")
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = System.Diagnostics.Process.Start(info);
            if (process == null) return lines;

            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? text.Split('\n') : lines;
        }

        private static Dictionary<CombatAttackStyle, PrefabReactionData> BuildPrefabReactionData(string root)
        {
            var map = new Dictionary<CombatAttackStyle, PrefabReactionData>();
            var lines = ReadReactionOracleLines(root);
            var section = string.Empty;
            PrefabReactionData current = null;

            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();

                if (trimmed == "weightedAttackOptions:")
                {
                    section = "weighted";
                    current = null;
                    continue;
                }

                if (trimmed == "attackReactionTimelines:")
                {
                    section = "timeline";
                    current = null;
                    continue;
                }

                if (section.Length == 0) continue;

                // A two-space non-list key ends the block (e.g. combatEntryTriggerParameter).
                if (Regex.IsMatch(lines[i], @"^  \S") && !trimmed.StartsWith("-"))
                {
                    section = string.Empty;
                    current = null;
                    continue;
                }

                var styleMatch = Regex.Match(trimmed, @"^-\s*attackStyle:\s*(\d+)");
                if (styleMatch.Success)
                {
                    var style = (CombatAttackStyle)int.Parse(styleMatch.Groups[1].Value,
                        CultureInfo.InvariantCulture);
                    if (!map.TryGetValue(style, out current))
                    {
                        current = new PrefabReactionData();
                        map[style] = current;
                    }

                    if (section == "timeline") current.HasTimeline = true;
                    continue;
                }

                if (current == null) continue;

                if (section == "weighted")
                {
                    var preferred = Regex.Match(trimmed, @"^preferredReactionArea:\s*(\d+)");
                    if (preferred.Success)
                        current.Preferred = (CombatReactionArea)int.Parse(preferred.Groups[1].Value,
                            CultureInfo.InvariantCulture);
                    continue;
                }

                var fallback = Regex.Match(trimmed, @"^fallbackReactionArea:\s*(\d+)");
                if (fallback.Success)
                {
                    current.Fallback = (CombatReactionArea)int.Parse(fallback.Groups[1].Value,
                        CultureInfo.InvariantCulture);
                    continue;
                }

                var cue = Regex.Match(trimmed, @"^-\s*hitTimeSeconds:\s*([0-9.]+)");
                if (cue.Success)
                {
                    current.Cues.Add(new PrefabCue
                    {
                        Hit = float.Parse(cue.Groups[1].Value, CultureInfo.InvariantCulture)
                    });
                    continue;
                }

                var area = Regex.Match(trimmed, @"^reactionArea:\s*(\d+)");
                if (area.Success && current.Cues.Count > 0)
                {
                    var last = current.Cues[current.Cues.Count - 1];
                    last.Area = (CombatReactionArea)int.Parse(area.Groups[1].Value, CultureInfo.InvariantCulture);
                    current.Cues[current.Cues.Count - 1] = last;
                }
            }

            return map;
        }

        /// <summary>Verbatim semantics of PlayerAnimationController.ResolveReactionAreaForHitTiming.</summary>
        private static CombatReactionArea OriginalResolveReactionArea(PrefabReactionData data, float hitTimeSeconds)
        {
            var preferred = data != null ? data.Preferred : CombatReactionArea.Default;
            var resolvedReactionArea = preferred == CombatReactionArea.Default
                ? CombatReactionArea.Chest
                : preferred;

            if (data == null || !data.HasTimeline) return resolvedReactionArea;

            if (data.Fallback != CombatReactionArea.Default) resolvedReactionArea = data.Fallback;
            if (data.Cues.Count == 0) return resolvedReactionArea;

            var sampleTime = Mathf.Max(0f, hitTimeSeconds);
            var bestReactionTime = float.NegativeInfinity;

            foreach (var reactionCue in data.Cues)
            {
                var cueTime = Mathf.Max(0f, reactionCue.Hit);
                if (cueTime > sampleTime + 0.0001f || cueTime < bestReactionTime) continue;

                bestReactionTime = cueTime;
                if (reactionCue.Area != CombatReactionArea.Default) resolvedReactionArea = reactionCue.Area;
            }

            return resolvedReactionArea;
        }

        private sealed class PrefabReactionData
        {
            public CombatReactionArea Preferred = CombatReactionArea.Default;
            public bool HasTimeline;
            public CombatReactionArea Fallback = CombatReactionArea.Default;
            public readonly List<PrefabCue> Cues = new();
        }

        private struct PrefabCue
        {
            public float Hit;
            public CombatReactionArea Area;
        }
    }
}
