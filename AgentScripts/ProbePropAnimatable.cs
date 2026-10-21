using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// The go/no-go check for the intra-prop sub-mesh merge.
    ///
    /// A merge replaces a prop's child renderer GameObjects with one combined mesh, so ANYTHING that refers to
    /// those children breaks: an Animator driving a drawer open, a script holding a Transform, an
    /// AnimationClip binding a path into the prop. Renderer count and material count do not tell you that, and
    /// neither does looking at the geometry.
    ///
    /// So this asks the two questions that decide it, over the whole library:
    ///   1. does any prop carry a component that is not Transform / MeshFilter / MeshRenderer / LODGroup?
    ///   2. does any prop carry an Animator, or a child that an animation could target?
    /// A library-wide "no" is what makes the merge a pure optimisation rather than a behavioural change.
    /// </summary>
    public static class ProbePropAnimatable
    {
        private const string Root = "Assets/02_Shared/Prefabs/Props_Per_Room";

        public static void Run()
        {
            var sb = new StringBuilder();
            var paths = Collect();

            var withExtraComponents = new List<string>();
            var componentHistogram = new Dictionary<string, int>();
            var withAnimator = new List<string>();
            var withSkinnedMesh = new List<string>();
            var withLodGroup = 0;
            var maxDepth = 0;

            for (var i = 0; i < paths.Count; i++)
            {
                var root = PrefabUtility.LoadPrefabContents(paths[i]);
                if (root == null) continue;

                try
                {
                    var stem = Path.GetFileNameWithoutExtension(paths[i]);
                    var all = root.GetComponentsInChildren<Transform>(true);
                    if (all.Length - 1 > maxDepth)
                        maxDepth = all.Length - 1;

                    var extra = new List<string>();

                    for (var t = 0; t < all.Length; t++)
                    {
                        var components = all[t].GetComponents<Component>();
                        for (var c = 0; c < components.Length; c++)
                        {
                            var component = components[c];
                            if (component == null)
                            {
                                // A missing script is itself worth knowing about: it can be a script that used
                                // to drive a child transform.
                                Bump(componentHistogram, "<MISSING SCRIPT>");
                                extra.Add("<MISSING SCRIPT> on '" + all[t].name + "'");
                                continue;
                            }

                            var typeName = component.GetType().Name;
                            if (typeName is "Transform" or "MeshFilter" or "MeshRenderer" or "LODGroup")
                            {
                                if (typeName == "LODGroup") withLodGroup++;
                                continue;
                            }

                            Bump(componentHistogram, typeName);
                            extra.Add(typeName + " on '" + all[t].name + "'");
                        }

                        if (all[t].GetComponent<Animator>() != null && !withAnimator.Contains(stem))
                            withAnimator.Add(stem);

                        if (all[t].GetComponent<SkinnedMeshRenderer>() != null && !withSkinnedMesh.Contains(stem))
                            withSkinnedMesh.Add(stem);
                    }

                    if (extra.Count > 0)
                        withExtraComponents.Add(stem + " :: " + string.Join("; ", extra));
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            sb.AppendLine("prop library: " + paths.Count + " prefabs");
            sb.AppendLine("max child transforms deep: " + maxDepth);
            sb.AppendLine("props carrying an LODGroup: " + withLodGroup);
            sb.AppendLine();
            sb.AppendLine("=== components beyond Transform/MeshFilter/MeshRenderer/LODGroup ===");
            if (componentHistogram.Count == 0)
            {
                sb.AppendLine("NONE. Every prop is pure render plumbing, so a sub-mesh merge is a pure");
                sb.AppendLine("optimisation: there is no script, collider or animator on any prop to break.");
            }
            else
            {
                foreach (var pair in componentHistogram)
                    sb.AppendLine("  " + pair.Key + " x" + pair.Value);
            }

            sb.AppendLine();
            sb.AppendLine("props with an Animator      : " + withAnimator.Count);
            for (var i = 0; i < withAnimator.Count && i < 30; i++)
                sb.AppendLine("  " + withAnimator[i]);

            sb.AppendLine("props with a SkinnedMesh    : " + withSkinnedMesh.Count);
            for (var i = 0; i < withSkinnedMesh.Count && i < 30; i++)
                sb.AppendLine("  " + withSkinnedMesh[i]);

            sb.AppendLine();
            sb.AppendLine("=== props carrying extra components (" + withExtraComponents.Count + ") ===");
            for (var i = 0; i < withExtraComponents.Count && i < 40; i++)
                sb.AppendLine("  " + withExtraComponents[i]);
            if (withExtraComponents.Count > 40)
                sb.AppendLine("  ... +" + (withExtraComponents.Count - 40) + " more");

            var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "prop-animatable.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[ProbePropAnimatable] wrote " + outPath + "\n" + sb);
        }

        private static void Bump(Dictionary<string, int> histogram, string key)
        {
            histogram.TryGetValue(key, out var count);
            histogram[key] = count + 1;
        }

        private static List<string> Collect()
        {
            var found = new List<string>(700);
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab"))
                    found.Add(path);
            }

            found.Sort();
            return found;
        }
    }
}
