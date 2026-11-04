// F7 test harness: reflection-only access to the product's CombatSwingAnimator / catalog so the same test file
// compiles on Baseline and Current (where the F7 types do not exist) and fails with a clear message.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.OfflineCombat
{
    public static class F7SwingHarness
    {
        public static Type AnimatorType => typeof(CombatEncounterManager).Assembly
            .GetType("Zombera.Combat.CombatSwingAnimator");

        public static Type CatalogType => typeof(CombatEncounterManager).Assembly
            .GetType("Zombera.Combat.CombatSwingCatalog");

        public static Type ReactionCueType => typeof(CombatEncounterManager).Assembly
            .GetType("Zombera.Combat.CombatReactionCue");

        public static bool Available => AnimatorType != null && CatalogType != null;

        /// <summary>Adds the product component plus a recording Animator, then runs its Unity callbacks.</summary>
        public static bool Attach(GameObject go, Unit unit)
        {
            var type = AnimatorType;
            if (type == null) return false;

            var animator = go.GetComponent<Animator>();
            if (animator == null) animator = go.AddComponent<Animator>();

            foreach (var stateName in CatalogStateNames())
                animator.KnownStates.Add(Animator.StringToHash(stateName));

            var triggerNames = CatalogTriggerNames();
            var parameters = new AnimatorControllerParameter[triggerNames.Count];
            for (var i = 0; i < triggerNames.Count; i++)
            {
                parameters[i] = new AnimatorControllerParameter
                {
                    name = triggerNames[i],
                    type = AnimatorControllerParameterType.Trigger
                };
            }

            animator.parameters = parameters;

            var component = go.AddComponent(type);
            Reflect.Set(component, "unit", unit);
            Reflect.Set(component, "maxWindupDistance", 0f);
            Reflect.Set(component, "subscribeToWindupEvents", true);
            Reflect.Call(component, "Awake");
            Reflect.Call(component, "OnEnable");
            return true;
        }

        public static Component ComponentOf(GameObject go)
        {
            var type = AnimatorType;
            return type == null ? null : go.GetComponent(type);
        }

        /// <summary>
        ///     Drives the product's hidden-runtime-wiring safety net exactly as the zombie/player controllers do,
        ///     including its ref/out once-flag contract.
        /// </summary>
        public static Component EnsureAttached(Component owner, bool autoSubscribe, ref bool logged, out bool created)
        {
            created = false;
            var method = AnimatorType?.GetMethod("EnsureAttached", BindingFlags.Public | BindingFlags.Static);
            if (method == null) return null;

            object[] arguments = { owner, autoSubscribe, logged, false };
            var result = (Component)method.Invoke(null, arguments);
            logged = (bool)arguments[2];
            created = (bool)arguments[3];
            return result;
        }

        public static Animator AnimatorOf(GameObject go)
        {
            return go.GetComponent<Animator>();
        }

        public static string ExpectedState(CombatAttackStyle style)
        {
            var catalog = CatalogType;
            var findRow = catalog?.GetMethod("FindRow", BindingFlags.Public | BindingFlags.Static);
            if (findRow == null) return null;

            var row = findRow.Invoke(null, new object[] { style });
            if (row == null) return null;

            return row.GetType().GetField("StateName")?.GetValue(row) as string;
        }

        public static Array Rows()
        {
            var rowsProperty = CatalogType?.GetProperty("Rows", BindingFlags.Public | BindingFlags.Static);
            return rowsProperty?.GetValue(null) as Array;
        }

        public static List<string> CatalogStateNames()
        {
            var names = new List<string>();
            var rows = Rows();
            if (rows == null) return names;

            foreach (var row in rows)
            {
                var stateName = row?.GetType().GetField("StateName")?.GetValue(row) as string;
                if (!string.IsNullOrEmpty(stateName)) names.Add(stateName);
            }

            return names;
        }

        public static List<CombatAttackStyle> CatalogStyles()
        {
            var styles = new List<CombatAttackStyle>();
            var rows = Rows();
            if (rows == null) return styles;

            foreach (var row in rows)
            {
                var style = row?.GetType().GetField("AttackStyle")?.GetValue(row);
                if (style is CombatAttackStyle value) styles.Add(value);
            }

            return styles;
        }

        public static List<string> CatalogTriggerNames()
        {
            var names = new List<string>();
            var rows = Rows();
            if (rows == null) return names;

            foreach (var row in rows)
            {
                var triggerName = row?.GetType().GetField("TriggerName")?.GetValue(row) as string;
                if (!string.IsNullOrEmpty(triggerName)) names.Add(triggerName);
            }

            return names;
        }

        public static string TriggerFor(CombatAttackStyle style)
        {
            var rows = Rows();
            if (rows == null) return null;

            foreach (var row in rows)
            {
                if (row == null) continue;

                var rowStyle = row.GetType().GetField("AttackStyle")?.GetValue(row);
                if (rowStyle is not CombatAttackStyle value || value != style) continue;

                return row.GetType().GetField("TriggerName")?.GetValue(row) as string;
            }

            return null;
        }

        /// <summary>The product's hit-time reaction resolver (catalog row lookup + ported helper).</summary>
        public static CombatReactionArea ReactionAreaFor(CombatAttackStyle style, float projectedHitTimeSeconds)
        {
            var method = CatalogType?.GetMethod("ReactionAreaFor", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(CombatAttackStyle), typeof(float) }, null);
            if (method == null) return CombatReactionArea.Chest;

            return (CombatReactionArea)method.Invoke(null, new object[] { style, projectedHitTimeSeconds });
        }

        /// <summary>The product's pure resolver, called with synthetic cue arrays for Default-handling cases.</summary>
        public static CombatReactionArea ResolveReactionArea(CombatReactionArea preferred,
            CombatReactionArea fallback, Array cues, float projectedHitTimeSeconds)
        {
            var method = CatalogType?.GetMethod("ResolveReactionAreaForHitTiming",
                BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(CombatReactionArea), typeof(CombatReactionArea), ReactionCueType.MakeArrayType(), typeof(float) },
                null);
            if (method == null) return CombatReactionArea.Chest;

            return (CombatReactionArea)method.Invoke(null,
                new object[] { preferred, fallback, cues, projectedHitTimeSeconds });
        }

        public static Array NewReactionCues(params (float Hit, CombatReactionArea Area)[] cues)
        {
            var type = ReactionCueType;
            var array = Array.CreateInstance(type, cues.Length);
            for (var i = 0; i < cues.Length; i++)
            {
                var cue = Activator.CreateInstance(type);
                type.GetField("HitTimeSeconds").SetValue(cue, cues[i].Hit);
                type.GetField("ReactionArea").SetValue(cue, cues[i].Area);
                array.SetValue(cue, i);
            }

            return array;
        }

        public static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "tools", "offline-combat")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            // P2 combat-lab: the harness lives in the WT worktree, whose asset files are the P1/P2
            // pre-image but whose prefabs/controllers are the read-only LIVE ones. The copied tests
            // read the LIVE repo root for those assets.
            const string liveRoot = "A:\\Zombera";
            if (Directory.Exists(Path.Combine(liveRoot, "tools", "offline-combat"))) return liveRoot;

            throw new InvalidOperationException("Could not locate the repo root from " + AppContext.BaseDirectory);
        }
    }
}
