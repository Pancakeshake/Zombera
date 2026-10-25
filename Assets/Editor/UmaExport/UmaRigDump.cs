using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UMA;

namespace Zombera.Editor.UmaExport
{
    /// <summary>
    ///     One-shot diagnostic: dumps UMA's *declared* skeleton (the <see cref="UmaTPose"/> assets)
    ///     and the skin-joint lists of the shipped source FBX bodies, to
    ///     <c>artifacts/uma-export/unity-rig-dump.txt</c>.
    ///
    ///     This answers "is the rig we author garments against the rig the game builds?" from the
    ///     Unity side, where the importer's opinion is the one that actually matters. It is a
    ///     bounded read of a handful of small assets -- it never touches a scene -- and it runs
    ///     through <see cref="EditorJobQueue"/> so no MCP call is blocked by it.
    /// </summary>
    public static class UmaRigDump
    {
        private const string JobName = "uma-rig-dump";
        private const string ReportRelativePath = "artifacts/uma-export/unity-rig-dump.txt";

        private const string MaleTpose = "Assets/UMA/Content/Core/HumanMale/TPoses/Male_Unified_TPose.asset";
        private const string FemaleTpose = "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose.asset";
        private const string MaleMecanim = "Assets/UMA/Content/Core/HumanMale/TPoses/Male_Unified_TPose_Mecanim.asset";
        private const string FemaleMecanim = "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose_Mecanim.asset";

        private const string MaleFbx = "Assets/UMA/Content/Core/HumanMale/FBX/Male_Unified.fbx";
        private const string FemaleFbx = "Assets/UMA/Content/Core/HumanFemale/FBX/Female_Unified.fbx";

        private const string MaleRace = "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset";
        private const string FemaleRace = "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset";

        /// <summary>Queue the dump. Returns an immediately-serializable status string.</summary>
        public static string Queue()
        {
            if (EditorJobQueue.IsRunning)
            {
                return "REFUSED: job '" + EditorJobQueue.RunningJobName + "' is already running.";
            }

            if (!EditorJobQueue.TryBegin(JobName, Work, out var error))
            {
                return "REFUSED: " + error;
            }

            return "queued '" + JobName + "'; read " + EditorJobQueue.StatusPath;
        }

        /// <summary>Return the text of the last dump, or a note that there is none.</summary>
        public static string LastReport()
        {
            var path = ReportPath();
            return File.Exists(path) ? File.ReadAllText(path) : "(no report yet at " + path + ")";
        }

        /// <summary>
        ///     The report path, resolved against the PROJECT root.
        ///     <see cref="EditorJobQueue.ArtifactDirectory"/> is <c>artifacts/jobs</c>, not the project
        ///     root, so combining it with a project-relative path nests the whole thing twice
        ///     (<c>artifacts/jobs/artifacts/...</c>) and writes a file nothing will look for.
        /// </summary>
        private static string ReportPath()
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(projectRoot, ReportRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static EditorJobResult Work()
        {
            var sb = new StringBuilder();
            sb.AppendLine("UMA RIG DUMP (Unity side)");
            sb.AppendLine("========================================================");
            sb.AppendLine("unity=" + Application.unityVersion);
            sb.AppendLine();

            DumpRace(sb, "HumanMale", MaleRace);
            DumpRace(sb, "HumanFemale", FemaleRace);

            DumpTPose(sb, MaleTpose);
            DumpTPose(sb, MaleMecanim);
            DumpTPose(sb, FemaleTpose);
            DumpTPose(sb, FemaleMecanim);

            DumpFbx(sb, MaleFbx);
            DumpFbx(sb, FemaleFbx);

            WriteReport(sb.ToString());
            return EditorJobResult.Success("wrote " + ReportRelativePath);
        }

        private static void DumpRace(StringBuilder sb, string label, string path)
        {
            sb.AppendLine("--- race " + label + " ---");
            var race = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
            if (race == null)
            {
                sb.AppendLine("  MISSING " + path);
                sb.AppendLine();
                return;
            }

            sb.AppendLine("  asset=" + path + "  type=" + race.GetType().FullName);

            // The TPose field name is not part of any stable public contract, so read it by
            // reflection and report what we found rather than assuming a member name.
            var fields = race.GetType().GetFields();
            foreach (var field in fields.Where(f => typeof(UmaTPose).IsAssignableFrom(f.FieldType)))
            {
                var value = field.GetValue(race) as UmaTPose;
                sb.AppendLine("  " + field.Name + " => " + (value == null
                    ? "(null)"
                    : AssetDatabase.GetAssetPath(value) + " bones=" + BoneCount(value)));
            }

            sb.AppendLine();
        }

        private static int BoneCount(UmaTPose pose)
        {
            pose.DeSerialize();
            return pose.boneInfo?.Length ?? 0;
        }

        private static void DumpTPose(StringBuilder sb, string path)
        {
            sb.AppendLine("--- tpose " + path + " ---");
            var pose = AssetDatabase.LoadAssetAtPath<UmaTPose>(path);
            if (pose == null)
            {
                sb.AppendLine("  MISSING");
                sb.AppendLine();
                return;
            }

            pose.DeSerialize();
            var bones = pose.boneInfo ?? Array.Empty<SkeletonBone>();
            var humans = pose.humanInfo ?? Array.Empty<HumanBone>();
            sb.AppendLine("  chunkBytes=" + (pose.serializedChunk?.Length ?? 0)
                          + " boneInfo=" + bones.Length
                          + " humanInfo=" + humans.Length
                          + " extendedInfo=" + pose.extendedInfo);
            sb.AppendLine("  boneInfo names (in chunk order):");
            foreach (var bone in bones)
            {
                sb.AppendLine("    " + bone.name);
            }

            if (humans.Length > 0)
            {
                sb.AppendLine("  humanInfo (humanName <= boneName):");
                foreach (var human in humans)
                {
                    sb.AppendLine("    " + human.humanName + " <= " + human.boneName);
                }
            }

            sb.AppendLine();
        }

        private static void DumpFbx(StringBuilder sb, string path)
        {
            sb.AppendLine("--- fbx " + path + " ---");
            var parts = AssetDatabase.LoadAllAssetsAtPath(path);
            var renderers = parts.OfType<SkinnedMeshRenderer>().ToArray();
            if (renderers.Length == 0)
            {
                sb.AppendLine("  no SkinnedMeshRenderer (parts=" + parts.Length + ")");
                sb.AppendLine();
                return;
            }

            foreach (var smr in renderers)
            {
                var bones = smr.bones.Where(b => b != null).ToArray();
                var names = bones.Select(b => b.name).ToArray();
                var unique = new HashSet<string>(names);
                var dupes = names.GroupBy(n => n).Where(g => g.Count() > 1)
                    .Select(g => g.Key + "x" + g.Count()).ToArray();

                sb.AppendLine("  renderer=" + smr.name
                              + " bones=" + names.Length
                              + " distinct=" + unique.Count
                              + " bindposes=" + smr.sharedMesh.bindposes.Length
                              + " verts=" + smr.sharedMesh.vertexCount
                              + " rootBone=" + (smr.rootBone == null ? "(null)" : smr.rootBone.name));
                sb.AppendLine("  duplicates=" + (dupes.Length == 0 ? "(none)" : string.Join(", ", dupes)));

                // Transform IDENTITY, not the parent's NAME: the duplicate census above is the proof that names are
                // not unique here, and the converter's CountArmatureRoots counts this way. Two counts of the same
                // metric must use the same key or they disagree on a duplicated name.
                var joints = new HashSet<Transform>(bones);
                var roots = bones.Count(b => b.parent == null || !joints.Contains(b.parent));
                sb.AppendLine("  roots=" + roots + " (bones whose parent is not itself one of these bones)");

                // Which of these are actually weighted? A joint list can carry entries no vertex uses.
                var weighted = WeightedBoneNames(smr);
                sb.AppendLine("  weightedDistinct=" + weighted.Count);
                sb.AppendLine("  bone names:");
                foreach (var name in names.OrderBy(n => n, StringComparer.Ordinal))
                {
                    sb.AppendLine("    " + name + (weighted.Contains(name) ? "" : "   [unweighted]"));
                }
            }

            sb.AppendLine();
        }

        private static HashSet<string> WeightedBoneNames(SkinnedMeshRenderer smr)
        {
            var result = new HashSet<string>();
            foreach (var weight in smr.sharedMesh.GetAllBoneWeights())
            {
                if (weight.weight <= 0f) continue;
                if (weight.boneIndex >= smr.bones.Length) continue;
                var bone = smr.bones[weight.boneIndex];
                if (bone != null) result.Add(bone.name);
            }

            return result;
        }

        private static void WriteReport(string text)
        {
            var path = ReportPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text);
        }
    }
}
