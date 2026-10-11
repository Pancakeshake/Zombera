#if UNITY_EDITOR
// BuildSceneShaper.cs
// Censuses every scene as it is built, and optionally drops content families from the BUILD alone.
//
// WHY THIS EXISTS. A development build reaches 'playing' in 17.5 s, and only 0.48 s of that is Zombera
// code - the loading stages total 0.48 s against 16.5 s of Unity deserializing and activating the scene.
// Reading the 1.78 GB scene file is 0.45 s of that at most (measured: 1,782 MB in 0.45 s, ~4 GB/s), so the
// cost is per-OBJECT, not per-byte. It is ~200k GameObjects, 73k colliders and 74k LODGroups being
// constructed. The only way to attribute that is to build the same scene with one family removed and
// measure the difference - which is what this class makes possible without editing a .cs between runs.
//
// WHY STRIP AT BUILD TIME RATHER THAN EDIT THE SCENE. World.unity is a 1.78 GB BINARY scene, and a scene
// save is the operation this project has repeatedly been burned by. IProcessSceneWithReport runs on the
// copy Unity is serializing into the player, so the asset on disk is never opened for write. The same
// mechanism already removes editor-only components (EditorOnlySceneStripper), and that one is load-bearing:
// without it the player logs two serialization-layout errors and raises the on-screen dev console.
//
// HOW TO USE IT
//   Write artifacts/build/scene-shape.txt (see SceneShapePlan for the grammar), build, run the player.
//   Delete the file to go back to an unstripped build. Every build writes artifacts/build/scene-shape-*.txt
//   with the before/after census, so a stripped build always says what it removed.
//
// THE CENSUS RUNS ON EVERY BUILD, stripped or not. It is one extra walk of a scene that is about to be
// serialized anyway (well under a second against a 110 s build) and it is the only durable record of what
// a shipped scene actually contained.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor.Build
{
    /// <summary>Censuses built scenes and applies the optional build-time scene-shaping plan.</summary>
    public sealed class BuildSceneShaper : IProcessSceneWithReport
    {
        /// <summary>After <see cref="EditorOnlySceneStripper" />, so the census counts what actually ships.</summary>
        public int callbackOrder => 10;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // Build-only. The same callback is raised on entering play mode, where stripping would silently
            // change what the editor measures - and every number this project compares is an editor number.
            if (!BuildPipeline.isBuildingPlayer) return;
            if (!scene.IsValid() || scene.rootCount == 0) return;

            var plan = SceneShapePlan.Load();
            var roots = scene.GetRootGameObjects();

            var before = SceneShapeCensus.Take(roots);

            // "Must the rules run?" and "will the scene change?" are different questions, and a report-only
            // merge is the case that separates them: it must run (or the dry run reports nothing at all)
            // while changing nothing (so a second census walk would be wasted).
            var ruleLog = plan.ShouldRunRules ? Apply(roots, plan) : string.Empty;
            var after = plan.ChangesAnything ? SceneShapeCensus.Take(roots) : before;

            var path = WriteReport(scene.name, plan, before, after, ruleLog);
            Debug.Log("[BuildSceneShaper] " + before.Describe("scene '" + scene.name + "' before:") +
                      (plan.ChangesAnything ? " || after: " + after.Describe(string.Empty) : string.Empty) +
                      " || report=" + path);
        }

        /// <summary>
        ///     Applies every rule and returns a human-readable account of what each one removed. A rule that
        ///     matched nothing prints a 0 rather than disappearing, because "0" and "the rule was a typo" are
        ///     different answers and only one of them means the content is not there.
        /// </summary>
        private static string Apply(GameObject[] roots, SceneShapePlan plan)
        {
            var log = new StringBuilder();

            try
            {
                ApplyRules(roots, plan, log);
            }
            catch (Exception exception)
            {
                // A measurement that takes the build down with it costs a full rebuild to diagnose. Report
                // it into the same file instead; the census after this point is still valid.
                log.AppendLine("  STRIP FAILED: " + exception.GetType().Name + ": " + exception.Message);
                Debug.LogWarning("[BuildSceneShaper] strip failed: " + exception);
            }

            return log.ToString();
        }

        private static void ApplyRules(GameObject[] roots, SceneShapePlan plan, StringBuilder log)
        {
            if (plan.StripColliders)
            {
                var removed = DestroyColliders(roots, out var keptTerrains);
                log.Append("  strip-colliders removed=").Append(removed)
                    .Append(" keptTerrainColliders=").Append(keptTerrains).AppendLine();
            }

            if (plan.StripLodGroups)
                log.Append("  strip-lodgroups removed=").Append(DestroyComponents<LODGroup>(roots)).AppendLine();

            if (plan.FamilyPrefixes.Count > 0 || plan.TypeNames.Count > 0)
            {
                var nodes = CollectNodes(roots);

                for (var i = 0; i < plan.FamilyPrefixes.Count; i++)
                {
                    var prefix = plan.FamilyPrefixes[i];
                    log.Append("  strip-family '").Append(prefix).Append("' removedGameObjects=")
                        .Append(DestroyFamilies(nodes, prefix)).AppendLine();
                }

                for (var i = 0; i < plan.TypeNames.Count; i++)
                {
                    var typeName = plan.TypeNames[i];
                    var resolved = ResolveComponentType(typeName);

                    log.Append("  strip-type '").Append(typeName)
                        .Append("' resolved=").Append(resolved != null ? resolved.FullName : "NO")
                        .Append(" removedComponents=")
                        .Append(resolved == null ? 0 : DestroyByType(roots, resolved)).AppendLine();
                }
            }

            // Last, so the merge never absorbs something a strip rule was about to remove.
            if (plan.MergeRequested)
            {
                log.Append(StaticMeshMerger.Merge(roots, new StaticMeshMerger.Settings
                {
                    CellMetres = plan.MergeCellMetres,
                    ReportOnly = !plan.MergeApply
                }));
            }
        }

        /// <summary>Flat snapshot of the scene's transforms, taken once for all family rules.</summary>
        private static List<Transform> CollectNodes(GameObject[] roots)
        {
            var nodes = new List<Transform>();

            for (var r = 0; r < roots.Length; r++)
            {
                var stack = new Stack<Transform>();
                stack.Push(roots[r].transform);

                while (stack.Count > 0)
                {
                    var node = stack.Pop();
                    nodes.Add(node);

                    for (var i = 0; i < node.childCount; i++) stack.Push(node.GetChild(i));
                }
            }

            return nodes;
        }

        /// <summary>
        ///     Destroys every GameObject whose name starts with <paramref name="prefix" />, except those
        ///     already inside a destroyed ancestor. Destroying a parent invalidates its children's transforms,
        ///     so a match nested under another match would otherwise be destroyed twice, and the second
        ///     DestroyImmediate is the one that throws.
        /// </summary>
        private static int DestroyFamilies(List<Transform> nodes, string prefix)
        {
            var matched = new HashSet<Transform>();
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node != null && node.name.StartsWith(prefix, StringComparison.Ordinal)) matched.Add(node);
            }

            var destroyed = 0;
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node == null || !matched.Contains(node)) continue;
                if (HasMatchingAncestor(node, matched)) continue;

                Object.DestroyImmediate(node.gameObject);
                destroyed++;
            }

            return destroyed;
        }

        private static bool HasMatchingAncestor(Transform node, HashSet<Transform> matched)
        {
            for (var parent = node.parent; parent != null; parent = parent.parent)
                if (matched.Contains(parent))
                    return true;

            return false;
        }

        private static int DestroyComponents<T>(GameObject[] roots) where T : Component
        {
            var destroyed = 0;

            for (var r = 0; r < roots.Length; r++)
            {
                var components = roots[r].GetComponentsInChildren<T>(true);
                for (var c = 0; c < components.Length; c++)
                {
                    if (components[c] == null) continue;
                    Object.DestroyImmediate(components[c]);
                    destroyed++;
                }
            }

            return destroyed;
        }

        /// <summary>
        ///     Every Collider except <see cref="TerrainCollider" />, which Unity requires a Terrain to keep -
        ///     destroying one makes Unity log a warning and add it straight back, which would read as the rule
        ///     having worked while the count barely moved.
        /// </summary>
        private static int DestroyColliders(GameObject[] roots, out int keptTerrainColliders)
        {
            var destroyed = 0;
            keptTerrainColliders = 0;

            for (var r = 0; r < roots.Length; r++)
            {
                var colliders = roots[r].GetComponentsInChildren<Collider>(true);
                for (var c = 0; c < colliders.Length; c++)
                {
                    var collider = colliders[c];
                    if (collider == null) continue;

                    if (collider is TerrainCollider)
                    {
                        keptTerrainColliders++;
                        continue;
                    }

                    Object.DestroyImmediate(collider);
                    destroyed++;
                }
            }

            return destroyed;
        }

        /// <summary>
        ///     Destroys every component of the resolved <paramref name="type" /> on any object under the roots.
        /// </summary>
        /// <remarks>
        ///     THE GENERIC METHOD IS BOUND AT RUNTIME, and that is not showing off. The obvious
        ///     implementation - <c>GetComponentsInChildren&lt;Component&gt;(true)</c> and a name comparison -
        ///     was measured returning ZERO for <c>UnityEngine.TerrainCollider</c> in a scene that provably
        ///     contains 144 of them, because the base <c>Component</c> filter does not surface native
        ///     components the way a concrete filter does. That failure is silent and reads exactly like
        ///     "there was nothing there", which is the worst shape a measurement tool can fail in: it
        ///     would have retired the terrain hypothesis on no evidence at all. Binding the type properly
        ///     is what makes the answer mean something.
        /// </remarks>
        private static int DestroyByType(GameObject[] roots, System.Type type)
        {
            var lookup = typeof(GameObject).GetMethod(
                nameof(GameObject.GetComponentsInChildren),
                new[] { typeof(bool) });

            if (lookup == null) return 0;

            var bound = lookup.MakeGenericMethod(type);
            var arguments = new object[] { true };
            var destroyed = 0;

            for (var r = 0; r < roots.Length; r++)
            {
                if (bound.Invoke(roots[r], arguments) is not Array found) continue;

                for (var i = 0; i < found.Length; i++)
                {
                    // A GameObject cannot exist without its Transform, so a rule matching one is refused
                    // rather than obeyed: DestroyImmediate on it takes the whole object with it.
                    if (found.GetValue(i) is not Component component || component is Transform) continue;

                    Object.DestroyImmediate(component);
                    destroyed++;
                }
            }

            return destroyed;
        }

        /// <summary>
        ///     Resolves a component type by full name across loaded assemblies, or null when the name does
        ///     not name a Component. Returning null matters: it is reported, so a typo shows up as
        ///     <c>resolved=NO</c> instead of as an honest-looking <c>removedComponents=0</c>.
        /// </summary>
        private static System.Type ResolveComponentType(string typeName)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();

            for (var i = 0; i < assemblies.Length; i++)
            {
                System.Type candidate;
                try
                {
                    candidate = assemblies[i].GetType(typeName, false);
                }
                catch (Exception)
                {
                    continue;
                }

                if (candidate != null && typeof(Component).IsAssignableFrom(candidate) &&
                    candidate != typeof(Transform))
                    return candidate;
            }

            return null;
        }

        private static string WriteReport(
            string sceneName,
            SceneShapePlan plan,
            SceneShapeCensus before,
            SceneShapeCensus after,
            string ruleLog)
        {
            var builder = new StringBuilder();
            builder.AppendLine("scene=" + sceneName);
            builder.AppendLine("plan=" + plan.Describe());
            builder.AppendLine(before.Describe("before:"));

            // Keyed off ShouldRunRules, not ChangesAnything: a report-only merge changes nothing but its
            // output is the entire point of running it, and dropping it here is how the first dry run
            // produced a report that said nothing at all about merging.
            if (plan.ShouldRunRules)
            {
                if (plan.ChangesAnything) builder.AppendLine(after.Describe("after: "));
                builder.AppendLine("rule log:");
                builder.Append(ruleLog);
            }

            builder.AppendLine();
            builder.AppendLine("name prefix histogram (as authored), top 40:");
            before.AppendPrefixTable(builder);

            if (plan.UnrecognisedLines.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("UNRECOGNISED plan lines (a typo here reads exactly like 'nothing to strip'):");
                for (var i = 0; i < plan.UnrecognisedLines.Count; i++)
                    builder.Append("  ").AppendLine(plan.UnrecognisedLines[i]);
            }

            var path = BuildPaths.InBuildDirectory("scene-shape-" + Sanitize(sceneName) + ".txt");
            File.WriteAllText(path, builder.ToString());
            return path;
        }

        private static string Sanitize(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return "unnamed";

            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(sceneName.Length);
            for (var i = 0; i < sceneName.Length; i++)
            {
                var character = sceneName[i];
                builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
            }

            return builder.ToString();
        }
    }
}
#endif
