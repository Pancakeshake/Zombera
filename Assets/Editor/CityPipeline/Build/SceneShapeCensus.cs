#if UNITY_EDITOR
// SceneShapeCensus.cs
// What a scene actually CONTAINS, counted at build time, before and after the shaper touches it.
//
// WHY THIS IS NOT THE EDITOR PROBE. world-content-census counts the content families the city pipeline
// creates, inside the OPEN scene, by container name. This counts what the BUILD is about to serialize, for
// every scene, and it is the only place that can put two numbers side by side: the scene as authored, and
// the scene after the build dropped families from it. Without the second number a strip experiment reports
// a load-time delta and nothing at all about what caused it.
//
// WHY IT COUNTS ACTIVE SEPARATELY. The player's own census uses FindObjectsByType<Renderer>, which excludes
// inactive objects by default, while a census that folds GetComponentsInChildren(true) includes them. The
// two numbers disagreed by 68,500 on this project before that was understood - and inactive objects are
// still deserialized and still constructed, so they are load cost that the player-side number cannot see.
// Counting both here is what makes the two reports comparable.
//
// WHY THE NAME-PREFIX HISTOGRAM. Component totals say how much there is; they cannot say what it is. The
// content families in this world are named '<Family>_<detail>', so the prefix before the first underscore
// recovers the family without a per-object GetComponent, which is the scan this project forbids.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor.Build
{
    /// <summary>Component and name-prefix totals for one scene.</summary>
    internal sealed class SceneShapeCensus
    {
        private const int PrefixTableRows = 40;

        private readonly SortedDictionary<string, int> _prefixes = new(StringComparer.Ordinal);

        public int GameObjects { get; private set; }
        public int InactiveGameObjects { get; private set; }
        public int Renderers { get; private set; }
        public int ActiveRenderers { get; private set; }
        public int SkinnedRenderers { get; private set; }
        public int MeshFilters { get; private set; }
        public int Colliders { get; private set; }
        public int MeshColliders { get; private set; }
        public int BoxColliders { get; private set; }
        public int TerrainColliders { get; private set; }
        public int LodGroups { get; private set; }
        public int Terrains { get; private set; }
        public int Lights { get; private set; }
        public int Behaviours { get; private set; }

        public static SceneShapeCensus Take(GameObject[] roots)
        {
            var census = new SceneShapeCensus();
            if (roots == null) return census;

            for (var i = 0; i < roots.Length; i++) census.Fold(roots[i]);

            return census;
        }

        /// <summary>One line, in the shape the build log and the report file both use.</summary>
        public string Describe(string label) =>
            label + " gameObjects=" + GameObjects + " (inactive=" + InactiveGameObjects + ")" +
            " renderers=" + Renderers + " (activeInHierarchy=" + ActiveRenderers + " skinned=" + SkinnedRenderers + ")" +
            " meshFilters=" + MeshFilters +
            " colliders=" + Colliders + " (mesh=" + MeshColliders + " box=" + BoxColliders + " terrain=" + TerrainColliders + ")" +
            " lodGroups=" + LodGroups + " terrains=" + Terrains + " lights=" + Lights + " behaviours=" + Behaviours;

        public void AppendPrefixTable(StringBuilder builder)
        {
            var entries = new List<KeyValuePair<string, int>>(_prefixes);
            entries.Sort(CompareByCountDescending);

            var limit = Mathf.Min(PrefixTableRows, entries.Count);
            for (var i = 0; i < limit; i++)
                builder.Append("  ").Append(entries[i].Key).Append(" = ").Append(entries[i].Value).AppendLine();
        }

        private static int CompareByCountDescending(KeyValuePair<string, int> a, KeyValuePair<string, int> b)
        {
            var byCount = b.Value.CompareTo(a.Value);
            return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
        }

        private void Fold(GameObject root)
        {
            WalkTransforms(root.transform);
            FoldComponents(root);
        }

        /// <summary>
        ///     Iterative walk, because a 200k-object scene is deeper than a recursive helper should be asked
        ///     to go and the exception it would raise is a stack overflow, which takes the build down with it.
        /// </summary>
        private void WalkTransforms(Transform root)
        {
            var stack = new Stack<Transform>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                GameObjects++;
                if (!node.gameObject.activeInHierarchy) InactiveGameObjects++;
                CountPrefix(node.name);

                for (var i = 0; i < node.childCount; i++) stack.Push(node.GetChild(i));
            }
        }

        private void CountPrefix(string name)
        {
            if (string.IsNullOrEmpty(name)) return;

            var cut = name.IndexOf('_');
            var prefix = cut > 0 ? name.Substring(0, cut) : name;

            _prefixes.TryGetValue(prefix, out var current);
            _prefixes[prefix] = current + 1;
        }

        /// <summary>
        ///     Bulk native calls, one per root, rather than a per-object GetComponent walk: the cost then
        ///     scales with the number of roots (a handful) and not with the number of objects.
        /// </summary>
        private void FoldComponents(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            Renderers += renderers.Length;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;
                if (renderer is SkinnedMeshRenderer) SkinnedRenderers++;
                if (renderer.gameObject.activeInHierarchy) ActiveRenderers++;
            }

            MeshFilters += root.GetComponentsInChildren<MeshFilter>(true).Length;
            LodGroups += root.GetComponentsInChildren<LODGroup>(true).Length;
            Terrains += root.GetComponentsInChildren<Terrain>(true).Length;
            Lights += root.GetComponentsInChildren<Light>(true).Length;
            Behaviours += root.GetComponentsInChildren<MonoBehaviour>(true).Length;

            var colliders = root.GetComponentsInChildren<Collider>(true);
            Colliders += colliders.Length;
            for (var i = 0; i < colliders.Length; i++)
            {
                switch (colliders[i])
                {
                    case MeshCollider:
                        MeshColliders++;
                        break;
                    case BoxCollider:
                        BoxColliders++;
                        break;
                    case TerrainCollider:
                        TerrainColliders++;
                        break;
                }
            }
        }
    }
}
#endif
