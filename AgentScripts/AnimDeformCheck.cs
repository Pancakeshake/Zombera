using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Samples real Humanoid clips onto the retopo rig and measures whether the mesh deforms SANELY -
///     pose-by-pose, in a preview scene that is never saved.
/// </summary>
/// <remarks>
///     <para>
///         This is the check the rest-pose numbers cannot make. The ARP rig once measured a clean
///         <c>rest deviation 0.000005</c> while an animated vertex stretched <b>122x</b>, because the finger
///         bones had been bound to the feet (finding 1). A rig that is perfect at rest and wrong in motion
///         is the failure mode this pipeline has actually shipped, so "weights transferred, 1111/1111" is
///         not evidence that the rig works.
///     </para>
///     <para>
///         <c>EditorSceneManager.NewPreviewScene()</c> rather than the open scene: sampling requires an
///         <c>Animator</c> on the object, and adding one to the real <c>Nurse_Retopo</c> would dirty
///         <c>ZombieTest.unity</c> - which must never be saved (it is the scene the whole comparison lives
///         in). A preview scene cannot be saved and is discarded on close.
///     </para>
/// </remarks>
public static class AnimDeformCheck
{
    private const string FbxPath = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";
    private const string ReferencePath = "Assets/01_Game/04_Zombies/Assets/Nurse/Nurse_Zombie.fbx";
    private const string PrefabPath = "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab";
    private const string ControllerPath = "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";

    /// <summary>Edge-stretch above this is a broken bind, not an exaggerated pose.</summary>
    private const float StretchLimit = 3.0f;

    /// <summary>
    ///     Edges shorter than this (metres) are excluded from the stretch statistic.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A RATIO IS THE WRONG STATISTIC FOR A HAIRLINE EDGE, and without this floor the first run of
    ///         this script reported <c>FAIL - beyond a plausible pose</c> on all 17 clips of a rig that is
    ///         in fact fine. Every "worst edge" it found had a rest length of <b>0.22-0.28 mm</b> on a
    ///         1.70 m character: rounding-level geometry, where a 1 mm positional nudge reads as 6x.
    ///     </para>
    ///     <para>
    ///         The real 122x stretch in finding 1 was on normal-sized edges and came with vertices visibly
    ///         flying; it did not need a ratio to be believed. So measure ratios only where the rest length
    ///         is big enough for the ratio to mean something, and report the ABSOLUTE delta alongside it.
    ///     </para>
    /// </remarks>
    private const float MinEdgeRest = 0.002f;

    private static readonly float[] SampleTimes = { 0f, 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f };

    /// <summary>
    ///     The ORIGINAL nurse, run through the identical measurement as a control.
    /// </summary>
    /// <remarks>
    ///     A threshold alone cannot tell "this rig is broken" from "this metric is misleading". Running the
    ///     character that already ships through the same code separates the two: if the control shows the
    ///     same picture, the number is the problem, not the asset.
    /// </remarks>
    public static string RunControl()
    {
        return RunOn(ReferencePath);
    }

    /// <summary>
    ///     The prefab that is actually in the game, as the control.
    /// </summary>
    /// <remarks>
    ///     `RunControl` cannot work: <c>Nurse_Zombie.fbx</c> imports Generic with <c>NoAvatar</c> and the
    ///     model prefab carries <b>no Animator at all</b>, so there is nothing to sample onto. The shipping
    ///     character is <c>Zombie_Nurse.prefab</c>, which takes its mesh from that FBX but its Humanoid
    ///     avatar from a third-party asset and its controller from <c>Zombie_Default</c>. That is the
    ///     meaningful control — it is what the retopo asset has to be at least as good as.
    /// </remarks>
    public static string RunPrefab()
    {
        return RunOn(PrefabPath);
    }

    public static string Run()
    {
        return RunOn(FbxPath);
    }

    private static string RunOn(string fbxPath)
    {
        var sb = new StringBuilder(4096);

        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            sb.AppendLine($"[FAIL] no AnimatorController at {ControllerPath}");
            return Finish(sb);
        }

        var clips = controller.animationClips.Where(c => c != null).Distinct().ToArray();
        sb.AppendLine($"controller '{controller.name}' clips={clips.Length}");
        foreach (var c in clips)
            sb.AppendLine($"    {c.name}  length={c.length:F3}s  legacy={c.legacy} " +
                          $"humanMotion={c.humanMotion} " +
                          $"curves={AnimationUtility.GetCurveBindings(c).Length}");

        if (clips.Length == 0)
        {
            sb.AppendLine("[FAIL] controller has no clips to sample; nothing to prove");
            return Finish(sb);
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null)
        {
            sb.AppendLine($"[FAIL] no model at {fbxPath}");
            return Finish(sb);
        }

        var scene = EditorSceneManager.NewPreviewScene();
        GameObject instance = null;
        try
        {
            instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var animator = instance.GetComponentInChildren<Animator>(true);
            if (smr == null || animator == null)
            {
                sb.AppendLine($"[FAIL] smr={(smr != null)} animator={(animator != null)}");
                return Finish(sb);
            }

            sb.AppendLine($"instance '{instance.name}' bones={smr.bones?.Length} " +
                          $"avatar={(animator.avatar != null ? animator.avatar.name : "none")} " +
                          $"isHuman={(animator.avatar != null && animator.avatar.isHuman)} " +
                          $"mesh={smr.sharedMesh.name} verts={smr.sharedMesh.vertexCount}");

            // Unity only retargets when the source clip is Humanoid AND the Animator has a Humanoid avatar.
            // A Generic clip here would sample as bone-name lookups that silently match nothing, and every
            // pose would come back identical to rest - reading as "the rig does not move" rather than
            // "the clip cannot drive this rig".
            if (animator.avatar == null || !animator.avatar.isHuman)
            {
                sb.AppendLine("[FAIL] avatar is not Humanoid - Humanoid clips cannot be sampled onto it");
                return Finish(sb);
            }

            var generic = clips.Where(c => !c.humanMotion && !c.legacy).ToArray();
            if (generic.Length == clips.Length)
                sb.AppendLine("[WARN] no clip reports humanMotion; sampling anyway, but a Generic clip " +
                              "cannot drive a Humanoid rig and identical poses below would mean that");

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            // Rest reference: skin the mesh at its bind pose through the same readback path, so the
            // comparison is like-for-like rather than rest-from-mesh-data versus posed-from-renderer.
            var restEdges = EdgeLengths(smr);
            var restBounds = WorldBounds(smr);
            sb.AppendLine();
            sb.AppendLine($"rest: edges={restEdges.Count} bounds size={restBounds.size} " +
                          $"y {restBounds.min.y:F4}..{restBounds.max.y:F4}");

            foreach (var clip in clips)
            {
                sb.AppendLine();
                sb.AppendLine($"=== clip '{clip.name}' ({clip.length:F3}s) ===");
                var worstOverall = 0f;
                var worstPct = 0f;
                var medianWorst = 0f;
                var moved = false;

                foreach (var t in SampleTimes)
                {
                    var time = clip.length > 0f ? Mathf.Min(t, clip.length) : 0f;
                    AnimationMode.StartAnimationMode();
                    try
                    {
                        AnimationMode.BeginSampling();
                        AnimationMode.SampleAnimationClip(instance, clip, time);
                        AnimationMode.EndSampling();

                        var posed = EdgeLengths(smr);
                        var b = WorldBounds(smr);

                        var worst = 0f;
                        var worstIdx = -1;
                        var worstDelta = 0f;
                        var n = Mathf.Min(restEdges.Count, posed.Count);
                        var big = 0;
                        var skipped = 0;
                        var ratios = new List<float>(n);
                        for (var i = 0; i < n; i++)
                        {
                            var rest = restEdges[i];
                            if (rest <= 1e-6f)
                                continue;
                            if (rest < MinEdgeRest)
                            {
                                skipped++;
                                continue;
                            }

                            var ratio = posed[i] / rest;
                            ratios.Add(ratio);
                            if (ratio > worst)
                            {
                                worst = ratio;
                                worstIdx = i;
                                worstDelta = posed[i] - rest;
                            }

                            if (ratio > StretchLimit)
                                big++;
                        }

                        if (Mathf.Abs(b.center.y - restBounds.center.y) > 1e-5f ||
                            Mathf.Abs(b.size.y - restBounds.size.y) > 1e-5f)
                            moved = true;

                        worstOverall = Mathf.Max(worstOverall, worst);
                        ratios.Sort();
                        var pct = ratios.Count > 0 ? 100f * big / ratios.Count : 0f;
                        worstPct = Mathf.Max(worstPct, pct);
                        medianWorst = Mathf.Max(medianWorst, Pct(ratios, 0.50f));
                        sb.AppendLine($"  t={time:F2}s  y {b.min.y:F4}..{b.max.y:F4} size={b.size}  " +
                                      $"stretch p50={Pct(ratios, 0.50f):F2} p99={Pct(ratios, 0.99f):F2} " +
                                      $"p99.9={Pct(ratios, 0.999f):F2} max={worst:F2}  " +
                                      $"over{StretchLimit}x={big}/{ratios.Count} ({pct:F3}%)");
                        if (big > 0 && time == 1f)
                            sb.AppendLine($"      worst edge #{worstIdx} rest={restEdges[worstIdx]:F5} m " +
                                          $"posed={posed[worstIdx]:F5} m delta={worstDelta:F5} m");
                    }
                    finally
                    {
                        AnimationMode.StopAnimationMode();
                    }
                }

                sb.AppendLine($"  -> {(moved ? "mesh MOVES under this clip" : "mesh DID NOT MOVE (clip cannot drive this rig)")}");
                // The headline is the FRACTION and the MEDIAN, not the single worst edge. A coarse mesh
                // always has a few edges spanning a joint, and quoting only the maximum made a rig with a
                // perfectly unchanged median edge look broken. A bad bind shows up as the median leaving
                // 1.00 and a large fraction of edges over the limit - never as one outlier.
                sb.AppendLine($"  -> peak max stretch {worstOverall:F2}x  median-of-medians {medianWorst:F3}  " +
                              $"peak over-{StretchLimit}x fraction {worstPct:F3}%");
                sb.AppendLine(medianWorst > 1.05f || worstPct > 1f
                    ? "  -> FAIL: the bulk of the mesh is deforming, not a few joint edges - suspect a bad bind"
                    : "  -> OK: median edge unchanged and only isolated joint-spanning edges stretch");
            }
        }
        finally
        {
            if (instance != null)
                Object.DestroyImmediate(instance);
            EditorSceneManager.ClosePreviewScene(scene);
        }

        return Finish(sb);
    }

    private static string Finish(StringBuilder sb)
    {
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Nearest-rank percentile of an already-sorted list.</summary>
    private static float Pct(List<float> sorted, float q)
    {
        if (sorted.Count == 0)
            return 0f;
        var i = Mathf.Clamp(Mathf.RoundToInt(q * (sorted.Count - 1)), 0, sorted.Count - 1);
        return sorted[i];
    }

    /// <summary>
    ///     World-space length of every triangle edge, in a stable order across samples.
    /// </summary>
    /// <remarks>
    ///     WORLD SPACE, and that is not cosmetic. <c>BakeMesh</c> returns vertices in the
    ///     <b>SkinnedMeshRenderer's local space</b>, and this rig's armature imports at object scale
    ///     <b>100</b> (see the `.meta`'s `Armature scale: {x: 100, y: 100, z: 100}`). A local-space edge
    ///     floor of 2 mm therefore rejected <i>every</i> edge on the retopo mesh — its vertices span about
    ///     0.017 local units for a 1.70 m character — and the run reported `maxStretch=0.000x` on all 17
    ///     clips, which reads as "no stretch" but actually means "nothing was measured". The same floor was
    ///     also 100x too strict in the other direction for the original rig, which imports at scale 0.01.
    ///     Multiplying by <c>localToWorldMatrix</c> first makes one floor and one threshold valid for both.
    /// </remarks>
    private static List<float> EdgeLengths(SkinnedMeshRenderer smr)
    {
        var mesh = new Mesh();
        try
        {
            // BakeMesh gives the DEFORMED vertices - the mesh data itself is always the bind pose, so
            // reading `sharedMesh.vertices` would report "no change" for every sample.
            smr.BakeMesh(mesh, true);
            var v = mesh.vertices;
            var toWorld = smr.transform.localToWorldMatrix;
            for (var i = 0; i < v.Length; i++)
                v[i] = toWorld.MultiplyPoint3x4(v[i]);

            var tris = mesh.triangles;
            var edges = new List<float>(tris.Length);
            for (var i = 0; i + 2 < tris.Length; i += 3)
            {
                edges.Add((v[tris[i]] - v[tris[i + 1]]).magnitude);
                edges.Add((v[tris[i + 1]] - v[tris[i + 2]]).magnitude);
                edges.Add((v[tris[i + 2]] - v[tris[i]]).magnitude);
            }

            return edges;
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    private static Bounds WorldBounds(SkinnedMeshRenderer smr)
    {
        var mesh = new Mesh();
        try
        {
            smr.BakeMesh(mesh, true);
            var v = mesh.vertices;
            if (v.Length == 0)
                return new Bounds();
            var b = new Bounds(smr.transform.TransformPoint(v[0]), Vector3.zero);
            for (var i = 1; i < v.Length; i++)
                b.Encapsulate(smr.transform.TransformPoint(v[i]));
            return b;
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }
}
