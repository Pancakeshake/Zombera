// DumpUmaRestSkeleton.cs - UMA's own rest skeleton, as data Blender can rebuild a rig from.
//
// WHAT AND WHY. A garment binds cleanly only if the rig it is skinned to has UMA's rest pose: the exported
// bindposes are then the race's own by construction, so UmaAlignBindPoses has nothing to correct. Measured on
// the current Blender rig, its bone rest positions differ from UMA's by 4-29 cm with the depth axis mirrored,
// which is exactly the non-identity transform that stretched the worn mesh 1.17x.
//
// WHERE EACH PIECE COMES FROM:
//   * rest MATRIX for a weighted bone: (bindpose)^-1. A bindpose maps mesh space -> bone space, so its inverse
//     maps bone -> mesh and is the bone's rest transform IN MESH SPACE - the space the garment's vertices are
//     already in (metres, +Z up, origin at the feet).
//   * PARENT for every bone: read from a generated avatar's skeleton, because hierarchy is pose-independent
//     while a bindpose carries no parent information.
//   * bones with no bindpose carry no weight. Their translation is taken from their parent so the hierarchy
//     stays valid; their rotation is identity. Nothing is skinned to them.
//
// Writes JSON to artifacts/uma-export/uma-rest-skeleton.json, row-major 4x4 in Unity's index order with the
// translation in m03/m13/m23, which is also where mathutils.Matrix keeps it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class DumpUmaRestSkeleton
{
    private const string ReportRelative = "artifacts/uma-export/uma-rest-skeleton.json";
    private const string SummaryRelative = "artifacts/uma-export/uma-rest-skeleton.txt";

    public static string Run()
    {
        if (!UmaRaceSkeleton.TryLoad("HumanMale", out var race, out var reason))
            return "race skeleton failed: " + reason;

        var parents = ReadParents(out var hierarchyReason);
        var summary = new StringBuilder();
        summary.AppendLine("race bindposes=" + race.BindPosesByBoneHash.Count
                           + "  hierarchy=" + (parents == null
                               ? "FAILED (" + hierarchyReason + ")"
                               : parents.Count + " transforms"));

        var entries = new List<string>();
        var names = new List<string>(parents != null ? parents.Keys : Array.Empty<string>());
        foreach (var pair in race.BindPosesByBoneHash)
        {
            // hash -> name is not stored on the race skeleton, so names come from the hierarchy and are matched
            // by hash instead: every hierarchy name is hashed and looked up.
            _ = pair;
        }

        var weighted = 0;
        var nonRigid = 0;
        var worstScale = 0f;
        var worstScaleName = "";

        if (parents != null)
        {
            foreach (var name in names)
            {
                var hash = UMAUtils.StringToHash(name);
                string parentName = parents[name];

                Matrix4x4 rest;
                var hasBind = race.BindPosesByBoneHash.TryGetValue(hash, out var bind);
                if (hasBind)
                {
                    rest = bind.inverse;
                    weighted++;

                    var sx = new Vector3(rest.m00, rest.m10, rest.m20).magnitude;
                    var sy = new Vector3(rest.m01, rest.m11, rest.m21).magnitude;
                    var sz = new Vector3(rest.m02, rest.m12, rest.m22).magnitude;
                    var dev = Mathf.Max(Mathf.Abs(sx - 1f), Mathf.Max(Mathf.Abs(sy - 1f), Mathf.Abs(sz - 1f)));
                    if (dev > 0.001f)
                    {
                        nonRigid++;
                        if (dev > worstScale)
                        {
                            worstScale = dev;
                            worstScaleName = name;
                        }
                    }
                }
                else
                {
                    // no bindpose: nothing is weighted to it, so it only needs to sit somewhere valid
                    rest = Matrix4x4.identity;
                    if (!string.IsNullOrEmpty(parentName) && parents.ContainsKey(parentName))
                    {
                        // keep it near its parent - purely so the armature is not a pile of bones at the origin
                        var parentHash = UMAUtils.StringToHash(parentName);
                        if (race.BindPosesByBoneHash.TryGetValue(parentHash, out var parentBind))
                        {
                            var p = parentBind.inverse;
                            rest.m03 = p.m03;
                            rest.m13 = p.m13;
                            rest.m23 = p.m23;
                        }
                    }
                }

                entries.Add(string.Format(CultureInfo.InvariantCulture,
                    "    {{\"name\":\"{0}\",\"parent\":\"{1}\",\"weighted\":{2},\"matrix\":[{3}]}}",
                    name, parentName ?? "", hasBind ? "true" : "false",
                    string.Join(",", new[]
                    {
                        F(rest.m00), F(rest.m01), F(rest.m02), F(rest.m03),
                        F(rest.m10), F(rest.m11), F(rest.m12), F(rest.m13),
                        F(rest.m20), F(rest.m21), F(rest.m22), F(rest.m23),
                        F(rest.m30), F(rest.m31), F(rest.m32), F(rest.m33)
                    })));
            }
        }

        summary.AppendLine("weighted bones with an exact rest matrix=" + weighted);
        summary.AppendLine("non-rigid bindposes (scale != 1)=" + nonRigid
                           + (nonRigid > 0 ? "  worst=" + worstScale.ToString("F4") + " on " + worstScaleName : ""));

        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"race\": \"HumanMale\",");
        json.AppendLine("  \"space\": \"mesh space: metres, +Z up, origin at the feet (UMA slot space)\",");
        json.AppendLine("  \"bones\": [");
        json.AppendLine(string.Join(",\n", entries));
        json.AppendLine("  ]");
        json.AppendLine("}");

        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        File.WriteAllText(Path.Combine(root, ReportRelative), json.ToString());
        File.WriteAllText(Path.Combine(root, SummaryRelative), summary.ToString());
        return summary.ToString();
    }

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>name -> parent name, from a generated avatar's skeleton (hierarchy is pose-independent).</summary>
    private static Dictionary<string, string> ReadParents(out string reason)
    {
        reason = null;
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null)
        {
            reason = "no UMAGeneratorBuiltin in the open scene";
            return null;
        }

        var root = new GameObject("~RestSkeletonDump");
        root.hideFlags = HideFlags.DontSave;
        try
        {
            var avatar = root.AddComponent<DynamicCharacterAvatar>();
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);
            avatar.ChangeRace("HumanMale");
            avatar.BuildCharacter();
            if (avatar.umaData == null)
            {
                reason = "avatar.umaData null";
                return null;
            }

            generator.GenerateSingleUMA(avatar.umaData, true);

            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform == root.transform) continue;
                map[transform.name] = transform.parent == null ? "" : transform.parent.name;
            }

            // the renderer's own transform is not a bone
            map.Remove("UMARenderer");
            return map;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
